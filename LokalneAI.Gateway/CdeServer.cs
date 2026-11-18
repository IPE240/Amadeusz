using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LokalneAI.Harness.Llm;
using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Session;
using LokalneAI.Harness.Tools;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LokalneAI.Gateway;

/// <summary>
/// Wejście „obsługa CDE”: osobny serwer HTTP okna, przez który strona CDE na <b>tym samym komputerze</b> zadaje pytanie,
/// a odpowiada prawdziwy harness z profilem <c>cde</c> (SQL tylko do odczytu). Do bazy łączy się poświadczeniami
/// przysłanymi w zapytaniu (użytkownik zalogowany do CDE) — w tym trybie program nie ma własnych uprawnień do bazy.
/// <list type="bullet">
/// <item>słucha tylko na <c>127.0.0.1</c> (gniazdo związane z pętlą zwrotną, nie filtr adresów), niezależnie od udostępniania bramy;</item>
/// <item>odrzuca zapytania z przeglądarek (nagłówek <c>Origin</c>), bez nagłówka <c>X-LokalneAI-Program</c> i z obcym nagłówkiem <c>Host</c>;</item>
/// <item>niczego nie zapamiętuje: rozmowa wraca w odpowiedzi (<c>historia</c>), hasło żyje tylko w czasie zapytania, połączenia z bazą bez puli;</item>
/// <item>nie zapisuje treści: w <see cref="Activity"/> jest tylko czas, etykieta pytającego, model, czas trwania i rodzaj wyniku.</item>
/// </list>
/// Kontrakt HTTP: <c>docs/obsluga-cde.md</c>.
/// </summary>
public sealed class CdeServer : IAsyncDisposable
{
    /// <summary>Opis wejścia (GET).</summary>
    public const string InfoPath = "/lokalneai/cde/info";

    /// <summary>Pytanie (POST).</summary>
    public const string QuestionPath = "/lokalneai/cde/pytanie";

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Regex RowCount = new(@"\((?:pokazano pierwsze )?(\d+) (?:wiersz|wierszy)\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly ICdeBackend _backend;
    private CdeServiceOptions _options;
    private WebApplication? _app;
    private int _inProgress;
    private int _handled;
    private long _lastHandledTicks;

    /// <summary>Tworzy wejście (jeszcze nie słucha — <see cref="StartAsync"/>).</summary>
    public CdeServer(CdeServiceOptions options, ICdeBackend backend)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
    }

    /// <summary>Bieżące ustawienia.</summary>
    public CdeServiceOptions Options => _options;

    /// <summary>Port, na którym wejście słucha (po <see cref="StartAsync"/>).</summary>
    public int Port { get; private set; }

    /// <summary>Wejście słucha.</summary>
    public bool IsRunning => _app is not null;

    /// <summary>Adres wejścia dla programu CDE na tym komputerze, np. <c>http://127.0.0.1:11437</c>.</summary>
    public string LocalUrl => "http://127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture);

    /// <summary>Adresy, na których słucha gniazdo (do testów i podglądu): zawsze tylko <c>127.0.0.1</c>.</summary>
    public IReadOnlyList<string> ListeningAddresses { get; private set; } = [];

    /// <summary>Ile pytań jest teraz w toku.</summary>
    public int InProgress => Volatile.Read(ref _inProgress);

    /// <summary>Ile pytań obsłużono od startu programu (każdy wynik, także błąd).</summary>
    public int Handled => Volatile.Read(ref _handled);

    /// <summary>Kiedy skończono ostatnie pytanie; null = jeszcze żadnego.</summary>
    public DateTimeOffset? LastHandled
    {
        get
        {
            var ticks = Interlocked.Read(ref _lastHandledTicks);
            return ticks == 0 ? null : new DateTimeOffset(ticks, TimeSpan.Zero);
        }
    }

    /// <summary>Koniec obsługi pytania (wątek w tle). Bez treści — patrz <see cref="CdeActivity"/>.</summary>
    public event EventHandler<CdeActivity>? Activity;

    /// <summary>Otwiera port na 127.0.0.1.</summary>
    /// <exception cref="GatewayException">Port zajęty albo niedostępny.</exception>
    public async Task StartAsync()
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            await StartCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Zmienia ustawienia; zmiana portu ponownie otwiera port (przerywa trwające pytania).</summary>
    public async Task ApplyAsync(CdeServiceOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            var previous = _options;
            _options = options;
            if (_app is not null && options.Port != previous.Port && !(options.Port == 0 && Port != 0))
            {
                await StopCoreAsync().ConfigureAwait(false);
                await StartCoreAsync().ConfigureAwait(false);
            }
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Zamyka port.</summary>
    public async Task StopAsync()
    {
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycle.Release();
        }
    }

    /// <summary>Zamyka port.</summary>
    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);

    private async Task StartCoreAsync()
    {
        if (_app is not null)
        {
            return;
        }

        var options = _options;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders(); // nic nie trafia do konsoli ani dziennika
        builder.WebHost.UseShutdownTimeout(TimeSpan.FromSeconds(2));
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = options.MaxRequestBytes;
            // Tylko pętla zwrotna, na poziomie gniazda: z sieci tego portu nie widać (i nie ma okna zapory Windows).
            kestrel.Listen(IPAddress.Loopback, options.Port);
        });
        var app = builder.Build();
        app.Run(HandleAsync);
        try
        {
            await app.StartAsync().ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or InvalidOperationException)
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw new GatewayException($"Obsługa CDE nie wystartowała na porcie {options.Port}: {e.Message}", e);
        }

        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.ToList() ?? [];
        ListeningAddresses = addresses;
        var first = addresses.FirstOrDefault();
        Port = first is not null && Uri.TryCreate(first, UriKind.Absolute, out var uri) ? uri.Port : options.Port;
        _app = app;
    }

    private async Task StopCoreAsync()
    {
        var app = _app;
        _app = null;
        if (app is not null)
        {
            await app.StopAsync().ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    private async Task HandleAsync(HttpContext context)
    {
        var request = context.Request;
        if (request.Headers.ContainsKey("Origin"))
        {
            await WriteErrorAsync(context, 403, "zabronione", "Obsługa CDE nie przyjmuje zapytań ze stron internetowych (nagłówek Origin).").ConfigureAwait(false);
            return;
        }

        var remote = context.Connection.RemoteIpAddress;
        if (remote is null || !IPAddress.IsLoopback(remote.IsIPv4MappedToIPv6 ? remote.MapToIPv4() : remote) || !IsLoopbackHost(request.Host))
        {
            await WriteErrorAsync(context, 403, "zabronione", "Obsługa CDE przyjmuje zapytania tylko z tego komputera, pod adresem 127.0.0.1.").ConfigureAwait(false);
            return;
        }

        if (string.IsNullOrWhiteSpace(request.Headers[LocalGateway.ProgramHeader].ToString()))
        {
            await WriteErrorAsync(context, 403, "zabronione", $"Brak nagłówka {LocalGateway.ProgramHeader} z nazwą programu (np. CDE).").ConfigureAwait(false);
            return;
        }

        var path = request.Path.Value ?? "/";
        if (path.Equals(InfoPath, StringComparison.OrdinalIgnoreCase) && HttpMethods.IsGet(request.Method))
        {
            await WriteJsonAsync(context, 200, DescribeSelf()).ConfigureAwait(false);
            return;
        }

        if (path.Equals(QuestionPath, StringComparison.OrdinalIgnoreCase) && HttpMethods.IsPost(request.Method))
        {
            await AskAsync(context).ConfigureAwait(false);
            return;
        }

        await WriteErrorAsync(context, 404, "nie_ma", $"Obsługa CDE nie ma {request.Method} {path}. Są: GET {InfoPath} i POST {QuestionPath}.").ConfigureAwait(false);
    }

    /// <summary>Opis wejścia (<c>GET /lokalneai/cde/info</c>).</summary>
    public JsonObject DescribeSelf()
    {
        var options = _options;
        return new JsonObject
        {
            ["program"] = "LokalneAI",
            ["usluga"] = "cde",
            ["wersja"] = options.Version,
            ["port"] = Port,
            ["model"] = DefaultModel(options) ?? options.FallbackModel,
            ["umiejetnosci"] = new JsonArray("cde"),
            ["w_toku"] = InProgress,
            ["limit_rownoleglych"] = options.MaxParallel,
        };
    }

    private static bool IsLoopbackHost(HostString host)
    {
        if (!host.HasValue)
        {
            return true; // HTTP/1.0 bez nagłówka Host — przeglądarka zawsze go wysyła
        }

        var name = host.Host.Trim('[', ']');
        return name.Equals("127.0.0.1", StringComparison.Ordinal) || name.Equals("::1", StringComparison.Ordinal)
               || name.Equals("localhost", StringComparison.OrdinalIgnoreCase);
    }

    private async Task AskAsync(HttpContext context)
    {
        var clock = Stopwatch.StartNew();
        var options = _options;
        var aborted = context.RequestAborted;
        var asker = "?";
        string? model = null;
        var status = 500;
        var outcome = "blad_wewnetrzny";
        var counted = false;
        try
        {
            if (!IsJsonContent(context.Request.ContentType))
            {
                (status, outcome) = (400, "zle_zapytanie");
                await WriteErrorAsync(context, status, outcome, "Zapytanie musi mieć Content-Type: application/json.").ConfigureAwait(false);
                return;
            }

            byte[] body;
            try
            {
                using var buffer = new MemoryStream();
                await context.Request.Body.CopyToAsync(buffer, aborted).ConfigureAwait(false);
                body = buffer.ToArray();
            }
            catch (BadHttpRequestException)
            {
                (status, outcome) = (400, "zle_zapytanie");
                await WriteErrorAsync(context, status, outcome, $"Zapytanie jest za duże (najwyżej {options.MaxRequestBytes / 1024} KB) albo uszkodzone.").ConfigureAwait(false);
                return;
            }

            var problem = CdeQuestion.TryParse(body, options.MaxTimeout, out var question);
            Array.Clear(body); // ciało z hasłem nie czeka w pamięci na odśmiecanie dłużej, niż trzeba
            if (problem is not null)
            {
                (status, outcome) = (400, "zle_zapytanie");
                await WriteErrorAsync(context, status, outcome, problem).ConfigureAwait(false);
                return;
            }

            asker = question!.Asker;
            if (Interlocked.Increment(ref _inProgress) > Math.Max(1, options.MaxParallel))
            {
                Interlocked.Decrement(ref _inProgress);
                (status, outcome) = (429, "zajete");
                await WriteErrorAsync(context, status, outcome, $"Obsługa CDE liczy już {options.MaxParallel} pytania naraz. Spróbuj za chwilę.").ConfigureAwait(false);
                return;
            }

            counted = true;
            var timeout = question.Timeout ?? options.DefaultTimeout;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(aborted);
            limit.CancelAfter(timeout);
            try
            {
                var answer = await AnswerAsync(question, options, timeout, limit.Token).ConfigureAwait(false);
                model = answer.Model;
                (status, outcome) = (answer.Status, answer.Outcome);
                await WriteJsonAsync(context, answer.Status, answer.Body).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (aborted.IsCancellationRequested)
            {
                (status, outcome) = (499, "przerwane"); // CDE się rozłączyło — nie ma komu odpowiadać
            }
            catch (OperationCanceledException) when (limit.IsCancellationRequested)
            {
                (status, outcome) = (504, "limit_czasu");
                await WriteErrorAsync(context, status, outcome, $"Nie zdążyłem odpowiedzieć w ciągu {timeout.TotalSeconds:0} s (model liczy albo czeka w kolejce). Spróbuj prostszego pytania albo dłuższego limitu.").ConfigureAwait(false);
            }
            catch (LlmUnavailableException e)
            {
                (status, outcome) = (503, "model_niedostepny");
                await WriteErrorAsync(context, status, outcome, e.Message).ConfigureAwait(false);
            }
            catch (LlmException e)
            {
                // Komunikat klienta modelu: kod HTTP i opis błędu serwera modelu — bez treści rozmowy.
                (status, outcome) = (503, "model_niedostepny");
                await WriteErrorAsync(context, status, outcome, "Model nie dał odpowiedzi: " + e.Message).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            (status, outcome) = (499, "przerwane");
        }
        catch (Exception e)
        {
            // Bez e.Message: wyjątek mógłby nieść fragment pytania albo danych. Tylko typ — do diagnozy.
            (status, outcome) = (500, "blad_wewnetrzny");
            await WriteErrorAsync(context, status, outcome, "Wewnętrzny błąd obsługi CDE (" + e.GetType().Name + ").").ConfigureAwait(false);
        }
        finally
        {
            if (counted)
            {
                Interlocked.Decrement(ref _inProgress);
            }

            Interlocked.Increment(ref _handled);
            Interlocked.Exchange(ref _lastHandledTicks, DateTimeOffset.UtcNow.UtcTicks);
            try
            {
                Activity?.Invoke(this, new CdeActivity(DateTimeOffset.Now, asker, model, clock.Elapsed, outcome, status));
            }
            catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException)
            {
                // Okno się zamyka — zdarzenie nie ma gdzie trafić.
            }
        }
    }

    private sealed record Answer(int Status, string Outcome, JsonObject Body, string? Model);

    private async Task<Answer> AnswerAsync(CdeQuestion question, CdeServiceOptions options, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var clock = Stopwatch.StartNew();
        var profile = LoadReadOnlyProfile(options.ProfileFolder, out var profileError);
        if (profile is null)
        {
            return Error(500, "blad_wewnetrzny", profileError!);
        }

        // 1. Model: tylko lokalny, z listy modeli komputera, który liczy.
        var models = await _backend.ListModelsAsync(cancellationToken).ConfigureAwait(false);
        var computer = options.ComputerName?.Invoke() ?? Environment.MachineName;
        string model;
        if (question.Model is { } wanted)
        {
            var found = FindModel(models, wanted);
            if (found is null || CloudProvider.IsOllamaCloudModel(wanted))
            {
                return Error(400, "zle_zapytanie", $"Nieznany model „{wanted}”. Obsługa CDE liczy tylko modelami lokalnymi (Ollama), które ma komputer {computer}.");
            }

            model = found;
        }
        else
        {
            var preferred = DefaultModel(options);
            var found = preferred is null || CloudProvider.IsOllamaCloudModel(preferred) ? null : FindModel(models, preferred);
            found ??= options.FallbackModel is { } fallback ? FindModel(models, fallback) : null;
            if (found is null)
            {
                return Error(503, "model_niedostepny", preferred is null
                    ? $"Nie wiem, którym modelem liczyć: w oknie Amadeusza wybrany jest model w chmurze, a obsługa CDE liczy tylko lokalnie. Wybierz model w Ustawieniach → Obsługa CDE."
                    : $"Komputer {computer} nie ma modelu „{preferred}”. Wybierz inny model w Ustawieniach → Obsługa CDE.");
            }

            model = found;
        }

        // 2. Baza: poświadczenia z zapytania, zanim model ruszy.
        var check = await _backend.CheckDatabaseAsync(question.Connection, cancellationToken).ConfigureAwait(false);
        if (!check.Ok)
        {
            return Error(422, "baza_odmowa", question.Connection.Scrub(check.Error ?? "Nie udało się połączyć z bazą."), model);
        }

        // 3. Sesja harnessu: profil cde, SQL tylko do odczytu, bez internetu, bez zgód na zmiany.
        var inner = _backend.CreateLlm(new CdeLlmSettings(model, "CDE: " + question.Asker, Math.Max(16384, options.ContextLength),
            profile.Settings.Temperature ?? options.Temperature, timeout + TimeSpan.FromSeconds(60)));
        var llm = new CountingLlmClient(inner);
        try
        {
            if (llm.CloudProviderId is not null)
            {
                return Error(400, "zle_zapytanie", $"Model „{model}” liczy chmura, a obsługa CDE liczy tylko modelami lokalnymi.", model);
            }

            var sqlTools = new HashSet<string>(profile.Settings.SqlTools, StringComparer.Ordinal);
            var database = _backend.CreateExecutor(question.Connection);
            var executor = new DelegateExecutor((call, ct) => sqlTools.Contains(call.Name) && !call.Definition.Mutates
                ? database.ExecuteAsync(call, ct)
                : Task.FromResult(ToolResult.Error("Obsługa CDE wykonuje tylko zapytania SQL tylko do odczytu.")));
            var sessionOptions = new Harness.Session.SessionOptions
            {
                ConfirmMutation = static (_, _) => Task.FromResult(false),
                History = question.History.Select(ToSessionMessage).ToList(),
                Web = null,
                ContextNote = BuildNote(question.Person is not null, options.Today()),
            };
            sessionOptions.Variables["ja"] = question.Person ?? CdeQuestion.NoPerson;

            TurnResult turn;
            using (var session = new HarnessSession(llm, profile, executor, sessionOptions))
            {
                turn = await session.SendAsync(question.Question, cancellationToken).ConfigureAwait(false);
            }

            var kind = turn.Kind switch
            {
                TurnKind.Answer => "odpowiedz",
                TurnKind.Question => "pytanie",
                _ => "blad",
            };
            var body = new JsonObject
            {
                ["rodzaj"] = kind,
                ["tekst"] = turn.Text ?? "",
                ["liczby_sprawdzone"] = NumbersVerified(turn, profile),
                ["ostrzezenia"] = new JsonArray(turn.Warnings.Select(w => (JsonNode?)JsonValue.Create(question.Connection.Scrub(w))).ToArray()),
                ["wywolania"] = new JsonArray(turn.Calls.Select(c => (JsonNode?)DescribeCall(c, sqlTools, question.Person)).ToArray()),
                ["historia"] = new JsonArray(ExtendHistory(question.History, question.Question, turn.Text ?? "")
                    .Select(m => (JsonNode?)new JsonObject { ["rola"] = m.Role, ["tresc"] = m.Content }).ToArray()),
                ["model"] = model,
                ["liczyl"] = computer,
                ["czas_s"] = Math.Round(clock.Elapsed.TotalSeconds, 1),
                ["tokeny_wejscie"] = llm.PromptTokens,
                ["tokeny_wyjscie"] = llm.OutputTokens,
            };
            return new Answer(200, kind, body, model);
        }
        finally
        {
            (inner as IDisposable)?.Dispose();
        }
    }

    private static Answer Error(int status, string code, string message, string? model = null)
        => new(status, code, new JsonObject { ["blad"] = message, ["kod"] = code }, model);

    private static string? DefaultModel(CdeServiceOptions options)
    {
        try
        {
            var model = options.DefaultModel?.Invoke();
            return string.IsNullOrWhiteSpace(model) ? null : model.Trim();
        }
        catch (InvalidOperationException)
        {
            return null; // okno się zamyka
        }
    }

    /// <summary>Profil cde i sprawdzenie, że niczego nie zmienia: brak poleceń „zmienia_model”, polecenia gospodarza tylko SQL.</summary>
    internal static HarnessProfile? LoadReadOnlyProfile(string folder, out string? error)
    {
        error = null;
        HarnessProfile profile;
        try
        {
            profile = HarnessProfile.Load(folder);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException or JsonException or ArgumentException)
        {
            error = "Nie wczytałem profilu cde z folderu profili programu (" + e.GetType().Name + "). Sprawdź instalację Amadeusza.";
            return null;
        }

        var sql = new HashSet<string>(profile.Settings.SqlTools, StringComparer.Ordinal);
        var unsafeTools = profile.Tools.Where(t => t.Mutates || (!t.IsBuiltIn && !sql.Contains(t.Name)) || (t.IsBuiltIn && BuiltInTools.IsWeb(t.Name)))
            .Select(t => t.Name).ToList();
        if (unsafeTools.Count > 0)
        {
            error = "Profil cde ma polecenia, które nie są zapytaniami tylko do odczytu (" + string.Join(", ", unsafeTools)
                    + "). Obsługa CDE odmawia pracy z takim profilem.";
            return null;
        }

        return profile;
    }

    private static string? FindModel(IReadOnlyList<string> models, string wanted)
    {
        var name = wanted.Trim();
        return models.FirstOrDefault(m => m.Equals(name, StringComparison.OrdinalIgnoreCase))
               ?? models.FirstOrDefault(m => m.Equals(name + ":latest", StringComparison.OrdinalIgnoreCase))
               ?? (name.EndsWith(":latest", StringComparison.OrdinalIgnoreCase)
                   ? models.FirstOrDefault(m => m.Equals(name[..^":latest".Length], StringComparison.OrdinalIgnoreCase))
                   : null);
    }

    private static string BuildNote(bool hasPerson, DateTime today)
    {
        var who = hasPerson
            ? "Pytający ma w bazie identyfikator osoby {{ja}} — w SQL wpisuj dosłownie '{{ja}}', program podstawi wartość."
            : "Pytający nie ma osoby w bazie: identyfikator {{ja}} to same zera. Na pytania o jego własne dane (moje godziny, moje projekty) "
              + "odpowiedz, że w bazie nie ma danych o pytającym; nie zgaduj, kim jest.";
        return who + " Pytanie przyszło ze strony CDE. Dziś jest " + today.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".";
    }

    /// <summary>
    /// Wiadomość z <c>historia</c> do sesji. Odpowiedzi asystenta przychodzą jako sam tekst — model widzi je w kształcie swojego
    /// kroku JSON (<c>odpowiedz</c>, a gdy mają znak zapytania — <c>pytanie</c>), żeby mały model nie zaczął pisać prozą.
    /// </summary>
    internal static LlmMessage ToSessionMessage(LlmMessage message)
    {
        if (message.Role != "assistant" || message.Content.TrimStart().StartsWith("{\"krok\"", StringComparison.Ordinal))
        {
            return message;
        }

        var step = message.Content.Contains('?', StringComparison.Ordinal) ? "pytanie" : "odpowiedz";
        return new LlmMessage("assistant", "{\"krok\":\"" + step + "\",\"tekst\":" + JsonSerializer.Serialize(message.Content, Relaxed) + "}");
    }

    /// <summary>
    /// Historia do odpowiedzi: wejściowa + pytanie i odpowiedź tej tury (sam tekst, bez wyników narzędzi), przycięta od początku
    /// do limitów zapytania (20 wiadomości, 20 000 znaków), żeby CDE mogło ją odesłać bez błędu 400.
    /// </summary>
    internal static List<LlmMessage> ExtendHistory(IReadOnlyList<LlmMessage> history, string question, string answer)
    {
        var result = history.ToList();
        result.Add(new LlmMessage("user", question));
        result.Add(new LlmMessage("assistant", answer));
        while (result.Count > 2 && (result.Count > CdeQuestion.MaxHistoryMessages || result.Sum(m => m.Content.Length) > CdeQuestion.MaxHistoryCharacters))
        {
            result.RemoveAt(0);
        }

        while (result.Count > 2 && result[0].Role != "user")
        {
            result.RemoveAt(0);
        }

        var overflow = result.Sum(m => m.Content.Length) - CdeQuestion.MaxHistoryCharacters;
        if (overflow > 0)
        {
            var last = result[^1];
            var keep = Math.Max(0, last.Content.Length - overflow - 1);
            result[^1] = new LlmMessage(last.Role, last.Content[..keep] + "…");
        }

        return result;
    }

    private static JsonNode? NumbersVerified(TurnResult turn, HarnessProfile profile)
    {
        if (turn.Kind != TurnKind.Answer || !profile.Settings.CheckNumbers)
        {
            return null;
        }

        // Odpowiedź bez liczb do sprawdzenia (np. „nie ma danych”) — „nie dotyczy”.
        var checkable = Harness.Validation.NumberGuard.FindUnsupported(turn.Text ?? "", []);
        return checkable.Count == 0 ? null : JsonValue.Create(turn.NumbersVerified);
    }

    /// <summary>
    /// Wywołanie do odpowiedzi — bez danych z wyników: narzędzie, czy się udało, cel, SQL (z <c>{{ja}}</c> zamiast identyfikatora
    /// osoby), liczba wierszy i komunikat błędu.
    /// </summary>
    internal static JsonObject DescribeCall(ExecutedCall call, ISet<string> sqlTools, string? person)
    {
        string? goal = null, sql = null;
        int? rows = null;
        if (sqlTools.Contains(call.Tool))
        {
            try
            {
                using var arguments = JsonDocument.Parse(string.IsNullOrEmpty(call.ArgumentsJson) ? "{}" : call.ArgumentsJson);
                if (arguments.RootElement.ValueKind == JsonValueKind.Object)
                {
                    goal = arguments.RootElement.TryGetProperty("cel", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null;
                    sql = arguments.RootElement.TryGetProperty("sql", out var s) && s.ValueKind == JsonValueKind.String ? s.GetString() : null;
                }
            }
            catch (JsonException)
            {
                // Argumenty nie do odczytania — zostają puste pola.
            }

            if (sql is not null && person is not null)
            {
                sql = sql.Replace(person, "{{ja}}", StringComparison.OrdinalIgnoreCase);
            }

            if (call.Success && call.Result is not null && RowCount.Match(call.Result) is { Success: true } match)
            {
                rows = int.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            }
        }

        var error = call.Success ? null : Shorten(call.Result, 500);
        if (error is not null && person is not null)
        {
            error = error.Replace(person, "{{ja}}", StringComparison.OrdinalIgnoreCase);
        }

        return new JsonObject
        {
            ["narzedzie"] = call.Tool,
            ["ok"] = call.Success,
            ["cel"] = goal,
            ["sql"] = sql,
            ["wiersze"] = rows,
            ["blad"] = error,
        };
    }

    private static string? Shorten(string? text, int length)
        => text is null ? null : text.Length <= length ? text : text[..length] + "…";

    private static bool IsJsonContent(string? contentType)
    {
        var media = (contentType ?? "").Split(';', 2)[0].Trim();
        return media.Equals("application/json", StringComparison.OrdinalIgnoreCase);
    }

    private static async Task WriteJsonAsync(HttpContext context, int status, JsonObject body)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.Headers.CacheControl = "no-store";
        try
        {
            await context.Response.WriteAsync(body.ToJsonString(Relaxed), context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException)
        {
            // Klient już się rozłączył.
        }
    }

    private static Task WriteErrorAsync(HttpContext context, int status, string code, string message)
        => WriteJsonAsync(context, status, new JsonObject { ["blad"] = message, ["kod"] = code });

    /// <summary>Liczy tokeny wszystkich wołań modelu w turze; przekazuje, kto liczy (sprawdzenie chmury w sesji).</summary>
    private sealed class CountingLlmClient(ILlmClient inner) : ILlmClient, ICloudAwareLlmClient
    {
        private int _prompt;
        private int _output;

        public string ModelName => inner.ModelName;

        public int ContextLength => inner.ContextLength;

        public string? CloudProviderId => (inner as ICloudAwareLlmClient)?.CloudProviderId;

        public int PromptTokens => Volatile.Read(ref _prompt);

        public int OutputTokens => Volatile.Read(ref _output);

        public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
        {
            var response = await inner.CompleteAsync(request, cancellationToken).ConfigureAwait(false);
            Interlocked.Add(ref _prompt, response.PromptTokens);
            Interlocked.Add(ref _output, response.OutputTokens);
            return response;
        }
    }
}
