using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using LokalneAI.Harness.Llm;
using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Session;
using LokalneAI.Harness.Tools;
using LokalneAI.Harness.Validation;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LokalneAI.Gateway;

/// <summary>
/// Wejście „obsługa CDE” (kontrakt wersja 2): osobny serwer HTTP okna, przez który strona CDE na <b>tym samym komputerze</b>
/// zadaje pytanie, a odpowiada prawdziwy harness z profilem <c>cde</c> (SQL tylko do odczytu). Do bazy łączy się
/// poświadczeniami przysłanymi w pytaniu (użytkownik zalogowany do CDE) — w tym trybie program nie ma własnych uprawnień do bazy.
/// <list type="bullet">
/// <item>słucha tylko na <c>127.0.0.1</c> (gniazdo związane z pętlą zwrotną, nie filtr adresów), niezależnie od udostępniania bramy;</item>
/// <item>z wejścia korzysta tylko ten, kto zna klucz parowania: <c>GET /info?wyzwanie=nc</c> dowodzi stronie CDE, że po drugiej
/// stronie jest sparowany Amadeusz, a pytanie i odpowiedź są szyfrowane kluczem sesji (AES-256-GCM, <see cref="CdePairing"/>);</item>
/// <item>odrzuca zapytania z przeglądarek (nagłówek <c>Origin</c>), bez nagłówka <c>X-LokalneAI-Program</c> i z obcym nagłówkiem <c>Host</c>;</item>
/// <item>niczego nie zapamiętuje: rozmowa wraca w odpowiedzi (<c>historia</c>), połączenia z bazą przez źródło zbudowane na jedno
/// pytanie i zwalniane po nim;</item>
/// <item>nie zapisuje treści: w <see cref="Activity"/> jest tylko czas, etykieta pytającego, model, czas trwania, rodzaj wyniku
/// i przyczyna błędu modelu.</item>
/// </list>
/// Kontrakt HTTP: <c>docs/obsluga-cde.md</c>.
/// </summary>
public sealed class CdeServer : IAsyncDisposable
{
    /// <summary>Opis wejścia (GET).</summary>
    public const string InfoPath = "/lokalneai/cde/info";

    /// <summary>Pytanie (POST).</summary>
    public const string QuestionPath = "/lokalneai/cde/pytanie";

    /// <summary>Nagłówek z wyzwaniem serwera (<c>ns</c>) przy pytaniu.</summary>
    public const string ChallengeHeader = "X-LokalneAI-Wyzwanie";

    /// <summary>Wersja kontraktu w <c>/info</c>.</summary>
    public const int ContractVersion = 2;

    private static readonly JsonSerializerOptions Relaxed = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static readonly Regex RowCount = new(@"\((?:pokazano pierwsze )?(\d+) (?:wiersz|wierszy)\b", RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly ICdeBackend _backend;
    private CdeServiceOptions _options;
    private WebApplication? _app;
    private CancellationTokenSource _stopping = new();
    private int _inProgress;
    private int _handled;
    private long _lastHandledTicks;

    /// <summary>Tworzy wejście (jeszcze nie słucha — <see cref="StartAsync"/>). <paramref name="clock"/> podmienia zegar wyzwań w testach.</summary>
    public CdeServer(CdeServiceOptions options, ICdeBackend backend, Func<DateTimeOffset>? clock = null)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _backend = backend ?? throw new ArgumentNullException(nameof(backend));
        Challenges = new CdeChallenges(clock);
    }

    /// <summary>Wydane wyzwania serwera (60 s, jednorazowe, najwyżej 256).</summary>
    public CdeChallenges Challenges { get; }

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

    /// <summary>Ile pytań (sparowanych i odszyfrowanych) obsłużono od startu programu — każdy wynik, także błąd.</summary>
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
    /// <exception cref="GatewayException">Port zajęty, niedostępny albo nasłuch nie tylko na 127.0.0.1.</exception>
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
    /// <exception cref="GatewayException">Nowy port się nie otworzył (wejście jest wtedy zamknięte).</exception>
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

    /// <summary>Zamyka port; trwające pytania są przerywane od razu (bez czekania na model).</summary>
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
        // Zmienne środowiskowe (ASPNETCORE_URLS…) i appsettings.json nie mogą dołożyć punktów nasłuchu ani logów.
        builder.Configuration.Sources.Clear();
        builder.Configuration.AddInMemoryCollection(); // pusta konfiguracja (UseShutdownTimeout wymaga jakiegoś źródła)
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
        catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or InvalidOperationException or ArgumentException)
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw new GatewayException($"Obsługa CDE nie wystartowała na porcie {options.Port}: {e.Message}", e);
        }

        var addresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses.ToList() ?? [];
        if (addresses.Count == 0 || addresses.Any(a => !a.StartsWith("http://127.0.0.1:", StringComparison.Ordinal)))
        {
            await app.StopAsync().ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
            throw new GatewayException("Obsługa CDE zatrzymana: nasłuch nie tylko na 127.0.0.1 (" + string.Join(", ", addresses) + ").");
        }

        ListeningAddresses = addresses;
        Port = Uri.TryCreate(addresses[0], UriKind.Absolute, out var uri) ? uri.Port : options.Port;
        _stopping = new CancellationTokenSource();
        _app = app;
    }

    private async Task StopCoreAsync()
    {
        var app = _app;
        _app = null;
        if (app is not null)
        {
            // Najpierw przerwij trwające pytania (model, baza), potem zamknij port — zamknięcie okna nie czeka na model.
            await _stopping.CancelAsync().ConfigureAwait(false);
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
            await InfoAsync(context).ConfigureAwait(false);
            return;
        }

        if (path.Equals(QuestionPath, StringComparison.OrdinalIgnoreCase) && HttpMethods.IsPost(request.Method))
        {
            await AskAsync(context).ConfigureAwait(false);
            return;
        }

        await WriteErrorAsync(context, 404, "nie_ma", $"Obsługa CDE nie ma {request.Method} {path}. Są: GET {InfoPath} i POST {QuestionPath}.").ConfigureAwait(false);
    }

    private async Task InfoAsync(HttpContext context)
    {
        var options = _options;
        var query = context.Request.Query;
        string? client = null;
        if (query.ContainsKey("wyzwanie"))
        {
            var values = query["wyzwanie"];
            client = values.Count == 1 ? values[0] : null;
            if (!CdePairing.IsValidChallenge(client))
            {
                await WriteErrorAsync(context, 400, "zle_zapytanie", "Parametr „wyzwanie” musi mieć 32–64 znaki [0-9a-f].").ConfigureAwait(false);
                return;
            }
        }

        var info = new JsonObject
        {
            ["program"] = "LokalneAI",
            ["usluga"] = "cde",
            ["wersja"] = options.Version,
            ["kontrakt"] = ContractVersion,
            ["port"] = Port,
            ["model"] = await EffectiveModelAsync(options, context.RequestAborted).ConfigureAwait(false),
            ["umiejetnosci"] = new JsonArray("cde"),
            ["w_toku"] = InProgress,
            ["limit_rownoleglych"] = options.MaxParallel,
        };
        if (client is not null)
        {
            var key = PairingKey(options);
            if (key is null)
            {
                await WriteErrorAsync(context, 403, "zabronione", "Obsługa CDE nie ma klucza parowania. Włącz ją w Ustawieniach okna Amadeusza.").ConfigureAwait(false);
                return;
            }

            var server = Challenges.Issue(client);
            info["wyzwanie"] = server;
            info["podpis"] = CdePairing.Sign(key, client, server);
            CryptographicOperations.ZeroMemory(key);
        }

        await WriteJsonAsync(context, 200, info).ConfigureAwait(false);
    }

    /// <summary>Model, którym obsługa policzy pytanie bez pola <c>model</c> (do <c>/info</c>); null = nie ma czym liczyć.</summary>
    private async Task<string?> EffectiveModelAsync(CdeServiceOptions options, CancellationToken cancellationToken)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(TimeSpan.FromSeconds(5));
            var models = await _backend.ListModelsAsync(limit.Token).ConfigureAwait(false);
            return ResolveModel(null, models, options, "?").Model;
        }
        catch (Exception e) when (e is LlmException or OperationCanceledException)
        {
            return null; // komputer liczący nie odpowiada — nie wiadomo, czym obsługa policzy
        }
    }

    private static byte[]? PairingKey(CdeServiceOptions options)
    {
        try
        {
            var key = options.PairingKey?.Invoke();
            return key is { Length: CdePairing.KeyBytes } ? (byte[])key.Clone() : null;
        }
        catch (InvalidOperationException)
        {
            return null;
        }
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
        var options = _options;
        var aborted = context.RequestAborted;

        // 1. Przed odszyfrowaniem: błędy jawnym JSON-em, bez żadnej pracy.
        if (!IsJsonContent(context.Request.ContentType))
        {
            await WriteErrorAsync(context, 400, "zle_zapytanie", "Zapytanie musi mieć Content-Type: application/json.").ConfigureAwait(false);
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
            await WriteErrorAsync(context, 400, "zle_zapytanie", $"Zapytanie jest za duże (najwyżej {options.MaxRequestBytes / 1024} KB) albo uszkodzone.").ConfigureAwait(false);
            return;
        }
        catch (Exception e) when (e is OperationCanceledException or IOException)
        {
            return; // CDE się rozłączyło
        }

        var cipher = ReadCipher(body);
        if (cipher is null)
        {
            await WriteErrorAsync(context, 400, "zle_zapytanie", "Zapytanie musi być obiektem JSON z polem „szyfr” (kontrakt wersja 2).").ConfigureAwait(false);
            return;
        }

        var key = PairingKey(options);
        var client = Challenges.Take(context.Request.Headers[ChallengeHeader].ToString());
        if (key is null || client is null)
        {
            await WriteErrorAsync(context, 403, "zabronione", "Brak ważnego wyzwania (nagłówek " + ChallengeHeader + "): weź nowe z GET " + InfoPath + "?wyzwanie=….").ConfigureAwait(false);
            return;
        }

        var server = context.Request.Headers[ChallengeHeader].ToString();
        var sessionKey = CdePairing.SessionKey(key, client, server);
        CryptographicOperations.ZeroMemory(key);
        var plain = CdePairing.Decrypt(sessionKey, cipher, CdePairing.QuestionAad);
        if (plain is null)
        {
            CryptographicOperations.ZeroMemory(sessionKey);
            await WriteErrorAsync(context, 403, "zabronione", "Nie da się odszyfrować pytania — CDE ma inny klucz parowania niż ten Amadeusz.").ConfigureAwait(false);
            return;
        }

        try
        {
            await AnswerSealedAsync(context, plain, sessionKey, options).ConfigureAwait(false);
        }
        finally
        {
            // Najlepiej, jak się da: zerujemy własne bufory z hasłem i kluczem sesji. Kopie zrobione po drodze (napisy .NET,
            // bufory Kestrela i JSON-a) zostają w pamięci do odśmiecenia — tego z kodu zarządzanego nie da się wyczyścić.
            CryptographicOperations.ZeroMemory(plain);
            CryptographicOperations.ZeroMemory(sessionKey);
        }
    }

    private static string? ReadCipher(byte[] body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object
                   && document.RootElement.TryGetProperty("szyfr", out var value) && value.ValueKind == JsonValueKind.String
                ? value.GetString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>Po odszyfrowaniu: każda odpowiedź (200 i błędy) wraca zaszyfrowana kluczem sesji.</summary>
    private async Task AnswerSealedAsync(HttpContext context, byte[] plain, byte[] sessionKey, CdeServiceOptions options)
    {
        var clock = Stopwatch.StartNew();
        var aborted = context.RequestAborted;
        var asker = "?";
        string? model = null;
        string? error = null;
        var status = 500;
        var outcome = "blad_wewnetrzny";
        var counted = false;

        Task Sealed(int code, JsonObject json) => WriteSealedAsync(context, code, json, sessionKey);

        async Task Fail(int code, string kind, string message, bool reportReason = false)
        {
            (status, outcome) = (code, kind);
            error = reportReason ? message : null;
            await Sealed(code, ErrorJson(kind, message)).ConfigureAwait(false);
        }

        try
        {
            var problem = CdeQuestion.TryParse(plain, options.MaxTimeout, out var question);
            if (problem is not null)
            {
                await Fail(400, "zle_zapytanie", problem).ConfigureAwait(false);
                return;
            }

            asker = question!.Asker;
            if (Interlocked.Increment(ref _inProgress) > Math.Max(1, options.MaxParallel))
            {
                Interlocked.Decrement(ref _inProgress);
                await Fail(429, "zajete", $"Obsługa CDE liczy już {options.MaxParallel} pytania naraz. Spróbuj za chwilę.").ConfigureAwait(false);
                return;
            }

            counted = true;
            var timeout = question.Timeout ?? options.DefaultTimeout;
            var stopping = _stopping.Token;
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(aborted, stopping);
            limit.CancelAfter(timeout);
            try
            {
                var answer = await AnswerAsync(question, options, timeout, limit.Token).ConfigureAwait(false);
                model = answer.Model;
                (status, outcome) = (answer.Status, answer.Outcome);
                error = answer.Status >= 500 ? (string?)answer.Body["blad"] : null;
                await Sealed(answer.Status, answer.Body).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (aborted.IsCancellationRequested)
            {
                (status, outcome) = (499, "przerwane"); // CDE się rozłączyło — nie ma komu odpowiadać
            }
            catch (OperationCanceledException) when (stopping.IsCancellationRequested)
            {
                await Fail(503, "model_niedostepny", "Obsługa CDE została właśnie wyłączona w oknie Amadeusza.", reportReason: true).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (limit.IsCancellationRequested)
            {
                await Fail(504, "limit_czasu", $"Nie zdążyłem odpowiedzieć w ciągu {timeout.TotalSeconds:0} s (model liczy albo czeka w kolejce). Spróbuj prostszego pytania albo dłuższego limitu.", reportReason: true).ConfigureAwait(false);
            }
            catch (LlmUnavailableException e)
            {
                await Fail(503, "model_niedostepny", e.Message, reportReason: true).ConfigureAwait(false);
            }
            catch (LlmException e)
            {
                // Komunikat klienta modelu: kod HTTP i opis błędu serwera modelu albo bramy — bez treści rozmowy.
                await Fail(503, "model_niedostepny", "Model nie dał odpowiedzi: " + e.Message, reportReason: true).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException) when (aborted.IsCancellationRequested)
        {
            (status, outcome) = (499, "przerwane");
        }
        catch (Exception e)
        {
            // Bez e.Message: wyjątek mógłby nieść fragment pytania albo danych. Tylko typ — do diagnozy.
            await Fail(500, "blad_wewnetrzny", "Wewnętrzny błąd obsługi CDE (" + e.GetType().Name + ").", reportReason: true).ConfigureAwait(false);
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
                Activity?.Invoke(this, new CdeActivity(DateTimeOffset.Now, asker, model, clock.Elapsed, outcome, status) { Error = error });
            }
            catch (Exception e) when (e is InvalidOperationException or ObjectDisposedException)
            {
                // Okno się zamyka — zdarzenie nie ma gdzie trafić.
            }
        }
    }

    private sealed record Answer(int Status, string Outcome, JsonObject Body, string? Model);

    private sealed record ModelChoice(string? Model, int Status, string Code, string? Message);

    /// <summary>Model dla pytania: z pola <c>model</c> albo z ustawień; tylko lokalny, z listy komputera, który liczy.</summary>
    private static ModelChoice ResolveModel(string? requested, IReadOnlyList<string> models, CdeServiceOptions options, string computer)
    {
        if (requested is { } wanted)
        {
            var found = CloudProvider.IsOllamaCloudModel(wanted) ? null : FindModel(models, wanted);
            return found is null
                ? new ModelChoice(null, 400, "zle_zapytanie", $"Nieznany model „{wanted}”. Obsługa CDE liczy tylko modelami lokalnymi (Ollama), które ma komputer {computer}.")
                : new ModelChoice(found, 200, "", null);
        }

        var preferred = DefaultModel(options);
        var chosen = preferred is null || CloudProvider.IsOllamaCloudModel(preferred) ? null : FindModel(models, preferred);
        chosen ??= options.FallbackModel is { } fallback ? FindModel(models, fallback) : null;
        if (chosen is not null)
        {
            return new ModelChoice(chosen, 200, "", null);
        }

        return new ModelChoice(null, 503, "model_niedostepny", preferred is null
            ? "Nie wiem, którym modelem liczyć: w oknie Amadeusza wybrany jest model w chmurze, a obsługa CDE liczy tylko lokalnie. Wybierz model w Ustawieniach → Obsługa CDE."
            : $"Komputer {computer} nie ma modelu „{preferred}”. Wybierz inny model w Ustawieniach → Obsługa CDE.");
    }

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
        var computer = ComputerName(options);
        var choice = ResolveModel(question.Model, models, options, computer ?? "liczący");
        if (choice.Model is not { } model)
        {
            return Error(choice.Status, choice.Code, choice.Message!);
        }

        // 2. Klient modelu — zanim ruszy baza: model, który liczyłby poza siecią biura (np. adres Ollamy w internecie
        //    w ustawieniach okna), to 503, a nie połączenie z bazą na próżno.
        var inner = _backend.CreateLlm(new CdeLlmSettings(model, "CDE: " + question.Asker, Math.Max(16384, options.ContextLength),
            profile.Settings.Temperature ?? options.Temperature, timeout + TimeSpan.FromSeconds(60)));
        var llm = new CountingLlmClient(inner);
        IToolExecutor? database = null;
        try
        {
            if (llm.CloudProviderId is not null)
            {
                return Error(503, "model_niedostepny", $"Model „{model}” liczyłby poza siecią biura (ustawienia okna Amadeusza: adres Ollamy albo „Gdzie liczyć”), a obsługa CDE liczy tylko lokalnie.", model);
            }

            // 3. Baza: poświadczenia z pytania, zanim model ruszy.
            var check = await _backend.CheckDatabaseAsync(question.Connection, cancellationToken).ConfigureAwait(false);
            if (!check.Ok)
            {
                // Serwer, który nie odpowiada, to nie złe hasło: CDE mówi wtedy pytającemu „spróbuj za chwilę”, a nie „zmień hasło”.
                var reason = question.Connection.Scrub(check.Error ?? "Nie udało się połączyć z bazą.");
                return check.ServerUnreachable
                    ? Error(503, "baza_niedostepna", reason, model)
                    : Error(422, "baza_odmowa", reason, model);
            }

            // 4. Sesja harnessu: profil cde, SQL tylko do odczytu, bez internetu, bez zgód na zmiany.
            var sqlTools = new HashSet<string>(profile.Settings.SqlTools, StringComparer.Ordinal);
            database = _backend.CreateExecutor(question.Connection);
            var sessionOptions = new Harness.Session.SessionOptions
            {
                ConfirmMutation = static (_, _) => Task.FromResult(false),
                History = question.History.Select(ToSessionMessage).ToList(),
                // Historia z CDE (wyniki z bazy w odpowiedziach) tylko dla modeli lokalnych (HistoryCloudRule) — druga zapora
                // obok sprawdzenia CloudProviderId wyżej.
                HistoryCloudProviders = new List<string>(),
                Web = null,
                ContextNote = BuildNote(question.Person is not null, options.Today()),
            };
            var person = question.Person ?? CdeQuestion.NoPerson;
            sessionOptions.Variables["ja"] = person;

            TurnResult turn;
            using (var session = new HarnessSession(llm, profile, ReadOnlyGuard(database, sqlTools), sessionOptions))
            {
                turn = await session.SendAsync(question.Question, cancellationToken).ConfigureAwait(false);
            }

            var text = turn.Text ?? "";
            var kind = turn.Kind switch
            {
                TurnKind.Answer => "odpowiedz",
                TurnKind.Question => "pytanie",
                _ => "blad",
            };
            if (kind != "blad" && string.IsNullOrWhiteSpace(text))
            {
                kind = "blad";
                text = "Model zwrócił pustą odpowiedź. Spróbuj zadać pytanie inaczej.";
            }

            var body = new JsonObject
            {
                ["rodzaj"] = kind,
                ["tekst"] = text,
                ["liczby_sprawdzone"] = kind == "odpowiedz" ? VerifyNumbers(text, turn.Calls, question.Question, sqlTools) : null,
                ["ostrzezenia"] = new JsonArray(turn.Warnings.Select(w => (JsonNode?)JsonValue.Create(question.Connection.Scrub(w))).ToArray()),
                ["wywolania"] = new JsonArray(turn.Calls.Select(c => (JsonNode?)DescribeCall(c, sqlTools, person, question.Connection.Scrub)).ToArray()),
                ["historia"] = new JsonArray(ExtendHistory(question.History, question.Question, text)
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
            (database as IDisposable)?.Dispose(); // źródło połączeń z hasłem — tylko na to pytanie
            (inner as IDisposable)?.Dispose();
        }
    }

    private static JsonObject ErrorJson(string code, string message) => new() { ["blad"] = message, ["kod"] = code };

    private static Answer Error(int status, string code, string message, string? model = null)
        => new(status, code, ErrorJson(code, message), model);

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

    private static string? ComputerName(CdeServiceOptions options)
    {
        try
        {
            return options.ComputerName is null ? Environment.MachineName : options.ComputerName();
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>
    /// Profil cde i sprawdzenie, że niczego nie zmienia: brak poleceń „zmienia_model”, polecenia gospodarza tylko z
    /// <c>narzedzia_sql</c>, bez narzędzi internetu.
    /// </summary>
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
            error = "Nie wczytałem profilu cde z folderu programu (" + e.GetType().Name + "). Sprawdź instalację Amadeusza: profile\\cde obok programu.";
            return null;
        }

        var sql = new HashSet<string>(profile.Settings.SqlTools, StringComparer.Ordinal);
        var unsafeTools = profile.Tools.Where(t => t.Mutates || (!t.IsBuiltIn && !sql.Contains(t.Name)) || (t.IsBuiltIn && BuiltInTools.IsWeb(t.Name)))
            .Select(t => t.Name).ToList();
        if (unsafeTools.Count > 0 || profile.Settings.Internet)
        {
            error = "Profil cde ma polecenia, które nie są zapytaniami tylko do odczytu, albo internet (" + string.Join(", ", unsafeTools)
                    + "). Obsługa CDE odmawia pracy z takim profilem.";
            return null;
        }

        return profile;
    }

    /// <summary>Wykonawca, który puszcza do bazy tylko narzędzia SQL profilu bez zmian; reszta dostaje błąd.</summary>
    internal static IToolExecutor ReadOnlyGuard(IToolExecutor database, ISet<string> sqlTools)
        => new DelegateExecutor((call, ct) => sqlTools.Contains(call.Name) && !call.Definition.Mutates
            ? database.ExecuteAsync(call, ct)
            : Task.FromResult(ToolResult.Error("Obsługa CDE wykonuje tylko zapytania SQL tylko do odczytu.")));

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

    /// <summary>
    /// <c>liczby_sprawdzone</c> dla CDE, liczone tylko z tej tury (ostrzej niż strażnik sesji, który uznaje też historię):
    /// null — odpowiedź bez liczb; false — liczby bez ani jednego udanego zapytania SQL w tej turze albo liczba spoza wyników;
    /// true — było udane zapytanie SQL, a każda liczba odpowiedzi jest w wynikach wywołań tej tury albo w treści bieżącego
    /// pytania. Porównanie jak w <see cref="NumberGuard"/> (pomija liczby całkowite 0–31, zaokrąglenie do miejsc z odpowiedzi).
    /// </summary>
    internal static bool? VerifyNumbers(string answer, IReadOnlyList<ExecutedCall> calls, string question, ISet<string> sqlTools)
    {
        if (NumberGuard.Extract(answer).Count == 0)
        {
            return null;
        }

        if (!calls.Any(c => c.Success && sqlTools.Contains(c.Tool)))
        {
            return false;
        }

        var sources = calls.Where(c => c.Success && c.Result is not null).Select(c => c.Result).Append(question);
        return NumberGuard.FindUnsupported(answer, sources).Count == 0;
    }

    /// <summary>
    /// Wywołanie do odpowiedzi — bez danych z wyników: narzędzie, czy się udało, cel, SQL (zawsze z <c>{{ja}}</c> zamiast
    /// identyfikatora osoby, także zerowego), liczba wierszy i komunikat błędu (bez hasła).
    /// </summary>
    internal static JsonObject DescribeCall(ExecutedCall call, ISet<string> sqlTools, string person, Func<string?, string> scrub)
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

            sql = sql?.Replace(person, "{{ja}}", StringComparison.OrdinalIgnoreCase);
            if (call.Success && call.Result is not null && RowCount.Matches(call.Result) is { Count: > 0 } matches)
            {
                rows = int.Parse(matches[^1].Groups[1].Value, CultureInfo.InvariantCulture); // ostatnie dopasowanie: stopka wyniku
            }
        }

        var error = call.Success ? null : Shorten(scrub(call.Result), 500)?.Replace(person, "{{ja}}", StringComparison.OrdinalIgnoreCase);
        return new JsonObject
        {
            ["narzedzie"] = call.Tool,
            ["ok"] = call.Success,
            ["cel"] = goal,
            ["sql"] = sql is null ? null : scrub(sql),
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

    /// <summary>Odpowiedź po odszyfrowaniu pytania: <c>{"szyfr": …}</c> kluczem sesji, AAD „odpowiedz”, z właściwym kodem HTTP.</summary>
    private static Task WriteSealedAsync(HttpContext context, int status, JsonObject body, byte[] sessionKey)
    {
        var plain = Encoding.UTF8.GetBytes(body.ToJsonString(Relaxed));
        try
        {
            return WriteJsonAsync(context, status, new JsonObject { ["szyfr"] = CdePairing.Encrypt(sessionKey, plain, CdePairing.AnswerAad) });
        }
        finally
        {
            CryptographicOperations.ZeroMemory(plain);
        }
    }

    private static Task WriteErrorAsync(HttpContext context, int status, string code, string message)
        => WriteJsonAsync(context, status, ErrorJson(code, message));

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
