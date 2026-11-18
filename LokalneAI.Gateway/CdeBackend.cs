using System.Net.Sockets;
using System.Text.Json;
using LokalneAI.Harness.Llm;
using LokalneAI.Harness.Postgres;
using LokalneAI.Harness.Tools;
using Npgsql;

namespace LokalneAI.Gateway;

/// <summary>
/// Prawdziwe zaplecze wejścia CDE: modele i liczenie przez bramę okna (kolejka, „Gdzie liczyć”), baza przez
/// <see cref="PostgresReadOnlyExecutor"/> na poświadczeniach z zapytania. Niczego nie zapamiętuje między zapytaniami.
/// </summary>
public sealed class CdeBackend : ICdeBackend, IDisposable
{
    private readonly Func<string> _ollamaUrl;
    private readonly HttpClient _http;

    /// <summary>
    /// Tworzy zaplecze. <paramref name="ollamaUrl"/> jest czytany przy każdym pytaniu: brama okna
    /// (<c>http://127.0.0.1:11435</c>) albo Ollama, gdy brama nie działa. <paramref name="handler"/> podmienia HTTP listy modeli w testach.
    /// </summary>
    public CdeBackend(Func<string> ollamaUrl, HttpMessageHandler? handler = null)
    {
        _ollamaUrl = ollamaUrl ?? throw new ArgumentNullException(nameof(ollamaUrl));
        _http = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
        _http.Timeout = TimeSpan.FromSeconds(15);
    }

    /// <summary>Limit czasu łączenia z bazą (sprawdzenie i każde zapytanie modelu).</summary>
    public TimeSpan ConnectTimeout { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Limit czasu jednego zapytania SQL modelu w bazie.</summary>
    public TimeSpan StatementTimeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <inheritdoc/>
    public async Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken)
    {
        var url = BaseUrl();
        using var request = new HttpRequestMessage(HttpMethod.Get, url + "/api/tags");
        request.Headers.TryAddWithoutValidation(LocalGateway.ProgramHeader, "CDE");
        try
        {
            using var response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
            var body = await response.Content.ReadAsStringAsync(cancellationToken).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                throw new LlmUnavailableException(url);
            }

            using var document = JsonDocument.Parse(body);
            var names = new List<string>();
            if (document.RootElement.TryGetProperty("models", out var models) && models.ValueKind == JsonValueKind.Array)
            {
                foreach (var model in models.EnumerateArray())
                {
                    if (model.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && name.GetString() is { Length: > 0 } text)
                    {
                        names.Add(text);
                    }
                }
            }

            return names;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException
                                  || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new LlmUnavailableException(url, e);
        }
    }

    /// <summary>
    /// Sprawdzenie bazy z jednym ponowieniem po 1 s, gdy serwer nie odpowiedział (zimny start bazy CDE, zerwane połączenie —
    /// zmierzone na żywo: pierwsze pytanie po długiej przerwie). Odmowa serwera (hasło, rola, prawa) nie jest ponawiana.
    /// </summary>
    public async Task<CdeDatabaseCheck> CheckDatabaseAsync(CdeConnection connection, CancellationToken cancellationToken)
    {
        var first = await CheckOnceAsync(connection, cancellationToken).ConfigureAwait(false);
        if (first.Ok || !first.ServerUnreachable)
        {
            return first;
        }

        await Task.Delay(1000, cancellationToken).ConfigureAwait(false);
        return await CheckOnceAsync(connection, cancellationToken).ConfigureAwait(false);
    }

    private async Task<CdeDatabaseCheck> CheckOnceAsync(CdeConnection connection, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var where = connection.Host + ":" + connection.Port;
        try
        {
            // Źródło połączeń na to jedno sprawdzenie (nie new NpgsqlConnection(tekst) — patrz CdeConnection.BuildConnectionString).
            await using var source = PostgresReadOnlyExecutor.CreateDataSource(connection.BuildConnectionString(ConnectTimeout), StatementTimeout);
            await using var db = await source.OpenConnectionAsync(cancellationToken).ConfigureAwait(false);
            await using var transaction = await db.BeginTransactionAsync(cancellationToken).ConfigureAwait(false);
            await using (var readOnly = new NpgsqlCommand("SET TRANSACTION READ ONLY", db, transaction))
            {
                await readOnly.ExecuteNonQueryAsync(cancellationToken).ConfigureAwait(false);
            }

            await using (var who = new NpgsqlCommand("SELECT current_user", db, transaction))
            {
                await who.ExecuteScalarAsync(cancellationToken).ConfigureAwait(false);
            }

            await transaction.RollbackAsync(cancellationToken).ConfigureAwait(false);
            return CdeDatabaseCheck.Success;
        }
        catch (PostgresException e)
        {
            var text = e.SqlState switch
            {
                PostgresErrorCodes.InvalidPassword =>
                    $"Baza na {where} odmówiła logowania użytkownikowi „{connection.User}”: złe hasło albo rola bez hasła.",
                PostgresErrorCodes.InvalidAuthorizationSpecification =>
                    $"Baza na {where} nie wpuszcza użytkownika „{connection.User}” (rola bez prawa logowania albo brak wpisu w pg_hba.conf dla tego komputera).",
                PostgresErrorCodes.InvalidCatalogName =>
                    $"Na serwerze {where} nie ma bazy „{connection.Database}”.",
                PostgresErrorCodes.InsufficientPrivilege =>
                    $"Użytkownik „{connection.User}” nie ma prawa łączyć się z bazą „{connection.Database}” na {where}.",
                PostgresErrorCodes.TooManyConnections =>
                    $"Serwer bazy {where} ma teraz za dużo połączeń. Spróbuj za chwilę.",
                _ => $"Baza na {where} odmówiła połączenia: {e.MessageText}",
            };
            return new CdeDatabaseCheck(false, connection.Scrub(text));
        }
        catch (Exception e) when (e is NpgsqlException or SocketException or TimeoutException or IOException
                                  || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            var reason = e.InnerException is SocketException socket ? socket.Message : e.Message;
            return new CdeDatabaseCheck(false, connection.Scrub(
                $"Serwer bazy {where} nie odpowiada ({reason}). Sprawdź adres i czy PostgreSQL działa."), ServerUnreachable: true);
        }
        catch (ArgumentException e)
        {
            return new CdeDatabaseCheck(false, connection.Scrub("Niepoprawne dane połączenia z bazą: " + e.Message));
        }
    }

    /// <summary>
    /// Wykonawca SQL tylko do odczytu na własnym źródle połączeń; zwrócony obiekt jest <see cref="IDisposable"/> —
    /// <see cref="CdeServer"/> zwalnia go po pytaniu i razem z nim źródło z hasłem.
    /// </summary>
    public IToolExecutor CreateExecutor(CdeConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        var source = PostgresReadOnlyExecutor.CreateDataSource(connection.BuildConnectionString(ConnectTimeout), StatementTimeout);
        return new OwnedSourceExecutor(new PostgresReadOnlyExecutor(new PostgresReadOnlyOptions
        {
            DataSource = source,
            StatementTimeout = StatementTimeout,
        }), source);
    }

    /// <inheritdoc/>
    public ILlmClient CreateLlm(CdeLlmSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new OllamaLlmClient(new OllamaOptions
        {
            Url = BaseUrl(),
            Model = settings.Model,
            ContextLength = settings.ContextLength,
            Temperature = settings.Temperature,
            KeepAlive = "10m",
            ClientName = settings.ClientName,
            RequestTimeout = settings.RequestTimeout,
        });
    }

    /// <summary>Zamyka klienta HTTP listy modeli.</summary>
    public void Dispose() => _http.Dispose();

    /// <summary>Wykonawca z własnym źródłem połączeń, zwalnianym razem z nim.</summary>
    private sealed class OwnedSourceExecutor(IToolExecutor inner, NpgsqlDataSource source) : IToolExecutor, IDisposable
    {
        public Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken cancellationToken) => inner.ExecuteAsync(call, cancellationToken);

        public void Dispose() => source.Dispose();
    }

    private string BaseUrl()
    {
        var url = (_ollamaUrl() ?? "").Trim().TrimEnd('/');
        return url.Length == 0 ? "http://127.0.0.1:11434" : url;
    }
}
