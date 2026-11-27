using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Connections;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Server.Kestrel.Https;
using HttpProtocols = Microsoft.AspNetCore.Server.Kestrel.Core.HttpProtocols;
using ListenOptions = Microsoft.AspNetCore.Server.Kestrel.Core.ListenOptions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace LokalneAI.Gateway;

/// <summary>Brama nie wystartowała (np. port zajęty).</summary>
public sealed class GatewayException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>Wynik sprawdzenia bramy innego komputera.</summary>
/// <param name="Info">Opis bramy; null, gdy się nie udało.</param>
/// <param name="Error">Opis problemu po polsku; null, gdy się udało.</param>
public sealed record ProbeResult(PeerInfo? Info, string? Error)
{
    /// <summary>Odcisk certyfikatu, który pokazała brama (HTTPS); null = bez szyfrowania albo bez połączenia.</summary>
    public string? Fingerprint { get; init; }

    /// <summary>Pierwsze połączenie z tym adresem: odcisk certyfikatu został właśnie zapamiętany.</summary>
    public bool FirstContact { get; init; }

    /// <summary>Brama pokazała inny certyfikat niż zapamiętany — połączenie przerwane (zgoda: <see cref="GatewayTrust.Accept"/>).</summary>
    public bool CertificateChanged { get; init; }

    /// <summary>
    /// Adres nie ma jeszcze potwierdzonego odcisku, a <see cref="GatewayTrust"/> nie zapamiętuje go sam
    /// (<see cref="GatewayTrust.PinsOnFirstContact"/> = false) — połączenie przerwane przed wysłaniem czegokolwiek;
    /// <see cref="Fingerprint"/> to odcisk do pokazania użytkownikowi (zgoda: <see cref="GatewayTrust.Accept"/>).
    /// </summary>
    public bool Unconfirmed { get; init; }

    /// <summary>Brama odrzuciła hasło gościa (brak, złe albo przerwa po błędnych hasłach).</summary>
    public bool PasswordRejected { get; init; }
}

/// <summary>Zapytanie z tego PC zostało policzone (zdarzenie <see cref="GatewayServer.Computed"/>; do okna: „ostatnio liczył …”).</summary>
/// <param name="Program">Program z nagłówka <c>X-LokalneAI-Program</c> (np. „Czat”, „Code: tekla”).</param>
/// <param name="Computer">
/// Komputer, który policzył: nazwa tego PC albo innego komputera (z listy „Gdzie liczyć” — nazwa zapisana przy nim, inaczej ta, którą
/// podał jego opis). To samo idzie w nagłówku odpowiedzi <c>X-LokalneAI-Liczyl</c>.
/// </param>
/// <param name="Address">Adres bramy tamtego komputera (<c>host:port</c>); null = policzył ten komputer.</param>
/// <param name="At">Kiedy odpowiedź się skończyła.</param>
public sealed record ComputedRequest(string Program, string Computer, string? Address, DateTimeOffset At)
{
    /// <summary>Policzył ten komputer (jego Ollama).</summary>
    public bool ThisComputer => Address is null;
}

/// <summary>
/// Brama LokalneAI: serwer HTTP zgodny z częścią API Ollamy. Programy z tego PC wysyłają do niej zapytania jak do Ollamy
/// (<c>http://127.0.0.1:11435</c>), a brama:
/// <list type="bullet">
/// <item>ustawia je w kolejce (<see cref="Queue"/>) przed Ollamą tego PC albo przekazuje do bramy innego komputera
/// (<see cref="GatewayOptions.RemoteUrl"/>, HTTPS z przypiętym certyfikatem i hasłem gościa — <see cref="GatewayTrust"/>);</item>
/// <item>gdy <see cref="GatewayOptions.ShareOnLan"/> i jest <see cref="GatewayOptions.GuestPassword"/>, przyjmuje zapytania innych
/// komputerów: tylko szyfrowane (HTTPS na adresach sieci lokalnej, bez VPN — <see cref="LanAccess.SharingNetworks"/>), tylko
/// z tej samej podsieci i tylko z hasłem gościa (5 złych haseł = 10 minut przerwy); zmiana adresu sieciowego wyłącza
/// udostępnianie (<see cref="SharingStopped"/>);</item>
/// <item>przepuszcza tylko liczenie i odczyt (czat, generowanie, embeddingi, lista modeli); pobieranie, kasowanie
/// i tworzenie modeli są zablokowane;</item>
/// <item>gościom zostawia w <c>options</c> tylko sposób losowania i długość (<see cref="GuestModelOptions"/>), przycina długość
/// odpowiedzi (<see cref="GatewayOptions.MaxPredictForOthers"/>) i czas liczenia (<see cref="GatewayOptions.GuestRequestTimeout"/>),
/// a port dla nich ma limit połączeń (<see cref="GatewayOptions.MaxGuestConnections"/>) i tylko TLS 1.2/1.3;</item>
/// <item>nie udostępnia, gdy Ollama tego PC jest widoczna w sieci z pominięciem bramy (<see cref="OllamaExposure"/>);</item>
/// <item>odrzuca zapytania z przeglądarek (nagłówek <c>Origin</c>), żeby strona internetowa nie mogła użyć modelu.</item>
/// </list>
/// Treści zapytań brama nie zapisuje; w kolejce widać tylko komputer, program, model i czas.
/// </summary>
public sealed class GatewayServer : IAsyncDisposable
{
    private enum RouteKind
    {
        Meta,
        Compute,
    }

    private static readonly Dictionary<string, RouteKind> Routes = new(StringComparer.OrdinalIgnoreCase)
    {
        ["GET /api/version"] = RouteKind.Meta,
        ["GET /api/tags"] = RouteKind.Meta,
        ["GET /api/ps"] = RouteKind.Meta,
        ["POST /api/show"] = RouteKind.Meta,
        ["GET /v1/models"] = RouteKind.Meta,
        ["POST /api/chat"] = RouteKind.Compute,
        ["POST /api/generate"] = RouteKind.Compute,
        ["POST /api/embed"] = RouteKind.Compute,
        ["POST /api/embeddings"] = RouteKind.Compute,
        ["POST /v1/chat/completions"] = RouteKind.Compute,
        ["POST /v1/completions"] = RouteKind.Compute,
        ["POST /v1/embeddings"] = RouteKind.Compute,
    };

    /// <summary>Komunikaty z polskimi literami czytelne także w surowym JSON-ie (curl, dziennik).</summary>
    private static readonly JsonSerializerOptions ErrorJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    private readonly SemaphoreSlim _lifecycle = new(1, 1);
    private readonly HttpClient _http;
    private readonly HttpClient _remoteHttp;
    private readonly GatewayTrust _trust;
    private readonly GuestLockout _lockout = new();
    private readonly ComputeRouter _router;
    private readonly object _speedLock = new();
    // Pamięć podręczna stanu Ollamy tego PC czytana z wielu zapytań naraz: odwołania „volatile”, czasy jako takty przez Interlocked.
    private volatile IReadOnlyList<InstalledModel>? _localInstalled;
    private long _localInstalledTicks;
    private volatile IReadOnlyList<string>? _localLoaded;
    private long _localLoadedTicks;
    private double? _speed;
    private GatewayOptions _options;
    private WebApplication? _app;
    private PeerDiscovery? _responder;
    private IReadOnlyList<LocalNetwork> _lanNetworks = [];
    private X509Certificate2? _temporaryCertificate;
    private bool _watchingNetwork;
    private int _networkCheck;
    private int _guestConnections;

    /// <summary>Tworzy bramę (jeszcze nie słucha — <see cref="StartAsync"/>).</summary>
    public GatewayServer(GatewayOptions options)
    {
        _options = options ?? throw new ArgumentNullException(nameof(options));
        _http = options.UpstreamHandler is null
            ? new HttpClient(new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5), PooledConnectionLifetime = TimeSpan.FromMinutes(2), AllowAutoRedirect = false })
            : new HttpClient(options.UpstreamHandler, disposeHandler: false);
        _http.Timeout = Timeout.InfiniteTimeSpan;
        _trust = options.Trust ?? new GatewayTrust();
        _remoteHttp = options.UpstreamHandler is null ? new HttpClient(_trust.CreateHandler()) : new HttpClient(options.UpstreamHandler, disposeHandler: false);
        _remoteHttp.Timeout = Timeout.InfiniteTimeSpan;
        _router = new ComputeRouter(_remoteHttp);
        Queue = new RequestQueue { Parallel = options.Parallel, OthersYieldSeconds = options.OthersYieldSeconds };
    }

    /// <summary>Kolejka zapytań (do okna: kto czeka, kto liczy, „Odrzuć”).</summary>
    public RequestQueue Queue { get; }

    /// <summary>Tokeny policzone na tym PC: dla każdego komputera, który pytał, i dla siebie (Ustawienia → Kolejka).</summary>
    public TokenTally Tokens { get; } = new();

    /// <summary>Bieżące ustawienia.</summary>
    public GatewayOptions Options => _options;

    /// <summary>Port, na którym brama słucha (po <see cref="StartAsync"/>).</summary>
    public int Port { get; private set; }

    /// <summary>Adres bramy dla programów z tego PC (HTTP tylko na 127.0.0.1, bez hasła).</summary>
    public string LocalUrl => "http://127.0.0.1:" + Port.ToString(CultureInfo.InvariantCulture);

    /// <summary>
    /// Port HTTPS dla innych komputerów; 0 = nie udostępnia. Zwykle ten sam co <see cref="Port"/> (inny adres: karta sieci lokalnej),
    /// w próbach z <see cref="GatewayOptions.LoopbackCountsAsLan"/> — osobny port na 127.0.0.1.
    /// </summary>
    public int LanPort { get; private set; }

    /// <summary>
    /// Adres, pod którym ten komputer przyjmuje inne komputery, np. <c>https://PC-ODS12:11435</c>; w próbach
    /// <c>https://127.0.0.1:port</c>. Null = nie udostępnia.
    /// </summary>
    public string? LanUrl => LanPort == 0 ? null
        : "https://" + (_options.LoopbackCountsAsLan ? "127.0.0.1" : _options.MachineName) + ":" + LanPort.ToString(CultureInfo.InvariantCulture);

    /// <summary>Odcisk SHA-256 certyfikatu, którym brama szyfruje połączenia z innymi komputerami (null = jeszcze nie udostępniała).</summary>
    public string? CertificateFingerprint { get; private set; }

    /// <summary>Brama słucha.</summary>
    public bool IsRunning => _app is not null;

    /// <summary>Brama przyjmuje połączenia z sieci (nie tylko z tego PC).</summary>
    public bool IsListeningOnLan { get; private set; }

    /// <summary>Dlaczego nie udało się otworzyć portu w sieci (null = bez problemu).</summary>
    public string? LanError { get; private set; }

    /// <summary>
    /// Wynik ostatniego sprawdzenia Ollamy przed udostępnianiem (<see cref="GatewayOptions.OllamaExposureCheck"/>): opis, gdy Ollama
    /// tego PC jest dostępna z sieci z pominięciem bramy — wtedy brama nie udostępnia. Null = w porządku albo nie sprawdzano.
    /// </summary>
    public string? OllamaExposureProblem { get; private set; }

    /// <summary>Ile połączeń jest teraz otwartych na porcie dla innych komputerów (do testów limitu <see cref="GatewayOptions.MaxGuestConnections"/>).</summary>
    internal int GuestConnections => Volatile.Read(ref _guestConnections);

    /// <summary>Krótkie zdarzenia do okna, np. „PC-B · Czat: policzone w 12,3 s” (wątek w tle).</summary>
    public event EventHandler<string>? Activity;

    /// <summary>
    /// Zapytanie z tego PC (okno, programy, podagent „Ten komputer”) zostało policzone — tu albo na innym komputerze z „Gdzie liczyć”
    /// (wątek w tle). Treści nie ma, tylko program, komputer i czas.
    /// </summary>
    public event EventHandler<ComputedRequest>? Computed;

    /// <summary>
    /// Brama sama wyłączyła udostępnianie, bo zmienił się adres sieciowy tego komputera (argument: opis po polsku; wątek w tle).
    /// Ponowne włączenie musi być świadome — program zapisuje wyłączenie w ustawieniach.
    /// </summary>
    public event EventHandler<string>? SharingStopped;

    /// <summary>Sieci lokalne, w których brama udostępnia (adresy, na których słucha HTTPS); pusta = nie udostępnia.</summary>
    public IReadOnlyList<LocalNetwork> Networks => _lanNetworks;

    /// <summary>
    /// Ujednolica adres bramy z pola w oknie: „PC-ODS12” → <c>https://pc-ods12:11435</c>, „10.0.0.5:12000” → <c>https://10.0.0.5:12000</c>.
    /// Inne komputery zawsze przez HTTPS (także dawne adresy <c>http://…</c> z ustawień); <c>http://</c> zostaje tylko dla 127.0.0.1 i localhost.
    /// </summary>
    /// <exception cref="ArgumentException">To nie jest adres komputera.</exception>
    public static string NormalizeUrl(string text)
    {
        var value = (text ?? "").Trim().TrimEnd('/');
        if (value.Length == 0)
        {
            throw new ArgumentException("Podaj nazwę albo adres IP komputera, np. PC-ODS12 albo 10.0.0.50.", nameof(text));
        }

        var hasScheme = value.Contains("://", StringComparison.Ordinal);
        if (!hasScheme)
        {
            value = "https://" + value;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.Host.Length == 0 || uri.AbsolutePath.Length > 1)
        {
            throw new ArgumentException($"Niepoprawny adres komputera: „{text}”. Przykład: PC-ODS12 albo 10.0.0.50 albo 10.0.0.50:{GatewayOptions.DefaultPort}.", nameof(text));
        }

        var scheme = uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback ? Uri.UriSchemeHttp : Uri.UriSchemeHttps;
        var explicitPort = !uri.IsDefaultPort || value.EndsWith(":" + uri.Port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        var port = explicitPort ? uri.Port : GatewayOptions.DefaultPort;
        return scheme + "://" + uri.Host + ":" + port.ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Sprawdza bramę (<c>GET /lokalneai/info</c>) zwykłym połączeniem — do bramy na tym komputerze (<c>http://127.0.0.1:…</c>).
    /// Inne komputery: przeciążenie z <see cref="GatewayTrust"/> (HTTPS z certyfikatem samopodpisanym).
    /// </summary>
    public static Task<ProbeResult> ProbeAsync(string url, TimeSpan timeout, HttpMessageHandler? handler = null, CancellationToken cancellationToken = default)
        => ProbeCoreAsync(url, timeout, handler, null, checkPassword: false, cancellationToken);

    /// <summary>
    /// Sprawdza bramę innego komputera przez <paramref name="trust"/> (przypięty certyfikat, hasło gościa). Z
    /// <paramref name="checkPassword"/> sprawdza też hasło gościa (<c>GET /api/version</c>) — wynik ze złym hasłem ma
    /// <see cref="ProbeResult.PasswordRejected"/>.
    /// </summary>
    public static Task<ProbeResult> ProbeAsync(string url, TimeSpan timeout, GatewayTrust trust, bool checkPassword, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(trust);
        return ProbeCoreAsync(url, timeout, null, trust, checkPassword, cancellationToken);
    }

    private static async Task<ProbeResult> ProbeCoreAsync(
        string url, TimeSpan timeout, HttpMessageHandler? handler, GatewayTrust? trust, bool checkPassword, CancellationToken cancellationToken)
    {
        string baseUrl;
        try
        {
            baseUrl = NormalizeUrl(url);
        }
        catch (ArgumentException e)
        {
            return new ProbeResult(null, e.Message);
        }

        var uri = new Uri(baseUrl);
        var key = GatewayTrust.Key(uri);
        using var http = trust is not null ? new HttpClient(trust.SharedHandler, disposeHandler: false)
            : handler is null ? new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false }) : new HttpClient(handler, disposeHandler: false);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(timeout);
        var where = uri.Authority;
        try
        {
            // Odpowiedź z limitem rozmiaru: pod adresem może stać cokolwiek, nie tylko brama.
            var (status, body) = await ComputeRouter.GetLimitedAsync(http, baseUrl + "/lokalneai/info", limit.Token).ConfigureAwait(false);
            if ((int)status is < 200 or >= 300)
            {
                return new ProbeResult(null, $"{where}: {(body is null ? null : ReadError(body)) ?? "HTTP " + (int)status}");
            }

            var info = body is null ? null : PeerInfo.Parse(body);
            if (info is null)
            {
                return new ProbeResult(null, $"Pod adresem {where} działa inny program, nie LokalneAI.");
            }

            info.Address = uri.Host;
            var result = new ProbeResult(info, null)
            {
                Fingerprint = trust?.SeenFingerprint(key),
                FirstContact = trust?.TakeFirstContact(key) == true,
            };
            if (!checkPassword || uri.Scheme != Uri.UriSchemeHttps || !info.Sharing)
            {
                return result;
            }

            var (versionStatus, text) = await ComputeRouter.GetLimitedAsync(http, baseUrl + "/api/version", limit.Token).ConfigureAwait(false);
            if (versionStatus is HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests)
            {
                return result with { Error = (text is null ? null : ReadError(text)) ?? $"{info.Computer} nie przyjął hasła gościa.", PasswordRejected = true };
            }

            return result;
        }
        catch (HttpRequestException e)
        {
            if (trust?.ProblemFor(key) is { } problem)
            {
                var pinned = trust.PinFor(key) is not null;
                return new ProbeResult(null, problem) { CertificateChanged = pinned, Unconfirmed = !pinned, Fingerprint = trust.SeenFingerprint(key) };
            }

            if (uri.Scheme == Uri.UriSchemeHttps && e.InnerException is System.Security.Authentication.AuthenticationException or IOException)
            {
                return new ProbeResult(null, $"Nie udało się nawiązać szyfrowanego połączenia z {where} ({e.InnerException.Message}). "
                    + "Czy tam działa Amadeusz 0.9 lub nowszy (starsze wersje nie szyfrują i trzeba je zaktualizować)?");
            }

            return new ProbeResult(null, $"Nie ma połączenia z {where} ({e.Message}). Czy LokalneAI tam działa, ma włączone udostępnianie i otwartą zaporę?");
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new ProbeResult(null, $"{where} nie odpowiedział w ciągu {timeout.TotalSeconds:0} s. Czy LokalneAI tam działa i ma otwartą zaporę?");
        }
        catch (IOException e)
        {
            return new ProbeResult(null, $"Połączenie z {where} zostało przerwane ({e.Message}).");
        }
    }

    /// <summary>Otwiera port. Gdy port w sieci się nie otworzy, brama działa dla tego PC, a powód jest w <see cref="LanError"/>.</summary>
    /// <exception cref="GatewayException">Nie da się otworzyć nawet portu dla tego PC (np. zajęty).</exception>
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

    /// <summary>Zmienia ustawienia. Zmiana portu albo udostępniania ponownie otwiera port (przerywa trwające odpowiedzi).</summary>
    public async Task ApplyAsync(GatewayOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            var previous = _options;
            _options = options with { UpstreamHandler = previous.UpstreamHandler, Trust = previous.Trust };
            Queue.Parallel = options.Parallel;
            Queue.OthersYieldSeconds = options.OthersYieldSeconds;
            _router.Forget();
            var portChanged = options.Port != previous.Port && !(options.Port == 0 && Port != 0);
            var passwordAppeared = string.IsNullOrEmpty(options.GuestPassword) != string.IsNullOrEmpty(previous.GuestPassword);
            if (_app is not null && (portChanged || options.ShareOnLan != previous.ShareOnLan || options.DiscoveryPort != previous.DiscoveryPort
                || (options.ShareOnLan && (passwordAppeared || !ReferenceEquals(options.Certificate, previous.Certificate)))))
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

    /// <summary>Zamyka port i połączenia.</summary>
    public async ValueTask DisposeAsync()
    {
        await StopAsync().ConfigureAwait(false);
        _http.Dispose();
        _remoteHttp.Dispose();
        _temporaryCertificate?.Dispose();
    }

    /// <summary>
    /// Gdy sieci lokalne tego PC (<paramref name="current"/>) nie są już tymi, na których brama udostępnia — wyłącza udostępnianie
    /// (brama zostaje dla tego PC), zgłasza <see cref="SharingStopped"/> i zwraca true. Woła to sama brama po zmianie adresu w Windows.
    /// </summary>
    internal async Task<bool> StopSharingIfNetworksChangedAsync(IReadOnlyList<LocalNetwork> current)
    {
        string reason;
        await _lifecycle.WaitAsync().ConfigureAwait(false);
        try
        {
            if (_app is null || !IsListeningOnLan || LanAccess.SameNetworks(current, _lanNetworks))
            {
                return false;
            }

            var before = _lanNetworks.Count == 0 ? "—" : string.Join(", ", LanAccess.Addresses(_lanNetworks));
            var after = current.Count == 0 ? "brak sieci lokalnej" : string.Join(", ", LanAccess.Addresses(current));
            reason = $"Zmienił się adres sieciowy tego komputera ({before} → {after}). Udostępnianie innym komputerom wyłączone — "
                + "włącz je ponownie świadomie w Ustawieniach → Udostępnianie.";
            _options = _options with { ShareOnLan = false };
            await StopCoreAsync().ConfigureAwait(false);
            await StartCoreAsync().ConfigureAwait(false);
            LanError = reason;
        }
        finally
        {
            _lifecycle.Release();
        }

        OnActivity(reason);
        SharingStopped?.Invoke(this, reason);
        return true;
    }

    /// <summary>Jak ta brama przedstawia się temu PC i komputerom z hasłem gościa: opis ze szczegółami (modele, szybkość).</summary>
    public PeerInfo DescribeSelf() => DescribeSelf(withDetails: true);

    /// <summary>
    /// Jak ta brama się przedstawia. Bez <paramref name="withDetails"/> — opis podstawowy, widoczny w podsieci bez hasła i w odpowiedzi
    /// na wyszukiwanie UDP: nazwa, wersja, port, udostępnianie, szyfrowanie i odcisk, karta z pamięcią, temperatura, gniazda, kolejka
    /// (liczy, czeka, od ilu sekund) i największy kontekst. Szczegóły (decyzja z 2026-11-26: tylko ten PC i komputery z hasłem
    /// gościa): model domyślny, modele dozwolone, modele wczytane do karty i szybkość pisania.
    /// </summary>
    public PeerInfo DescribeSelf(bool withDetails)
    {
        var options = _options;
        var snapshot = Queue.Snapshot();
        var sharing = IsListeningOnLan;
        double? speed;
        lock (_speedLock)
        {
            speed = _speed;
        }

        return new PeerInfo
        {
            Computer = options.MachineName,
            Version = options.Version,
            Port = sharing && LanPort > 0 ? LanPort : Port,
            Sharing = sharing,
            Secure = sharing,
            Fingerprint = sharing ? CertificateFingerprint : null,
            PasswordRequired = true,
            Gpu = options.GpuDescription,
            Temperature = ReadTemperatureSafe(options),
            Running = snapshot.Count(i => i.State == QueueState.Running),
            Waiting = snapshot.Count(i => i.State == QueueState.Waiting),
            MaxContext = options.MaxContextForOthers,
            VramGb = ComputeRouter.ParseGpuGb(options.GpuDescription),
            Slots = Math.Max(1, options.Parallel),
            BusySeconds = BusySeconds(snapshot),
            Speed = withDetails && speed is double value ? Math.Round(value, 1) : null,
            DefaultModel = !withDetails || string.IsNullOrWhiteSpace(options.PreferredModel) ? null : options.PreferredModel.Trim(),
            Models = withDetails && options.AllowedModels is { Count: > 0 } allowed ? allowed.Take(PeerInfo.MaxModels).ToList() : null,
            Loaded = withDetails ? _localLoaded?.Take(PeerInfo.MaxLoaded).ToList() : null,
        };
    }

    /// <summary>
    /// Zapomina stan innych komputerów z listy „Gdzie liczyć” (także to, że któryś odrzucił hasło gościa) — następne zapytanie
    /// sprawdza je od nowa. Wołać po zapisaniu hasła gościa innego komputera; zmiana ustawień (<see cref="ApplyAsync"/>) robi to sama.
    /// </summary>
    public void RecheckTargets() => _router.Forget();

    private static int BusySeconds(IReadOnlyList<QueueItem> snapshot)
    {
        var started = snapshot.Where(i => i.State == QueueState.Running && i.Started is not null).Select(i => i.Started!.Value).ToList();
        return started.Count == 0 ? 0 : Math.Max(0, (int)(DateTimeOffset.Now - started.Min()).TotalSeconds);
    }

    /// <summary>Odświeża listę modeli w pamięci karty tego PC (<c>GET /api/ps</c>), gdy jest starsza niż 3 s.</summary>
    private async Task RefreshLoadedAsync(GatewayOptions options, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow.Ticks;
        if (now - Interlocked.Read(ref _localLoadedTicks) < TimeSpan.FromSeconds(3).Ticks)
        {
            return;
        }

        Interlocked.Exchange(ref _localLoadedTicks, now);
        _localLoaded = await ComputeRouter.ReadLoadedAsync(_http, options.OllamaUrl, TimeSpan.FromMilliseconds(700), cancellationToken).ConfigureAwait(false) ?? _localLoaded;
    }

    /// <summary>Modele Ollamy tego PC (lista ważna 30 s, <paramref name="fresh"/> = czytaj teraz); null = nie udało się sprawdzić.</summary>
    private async Task<IReadOnlyList<InstalledModel>?> LocalInstalledAsync(GatewayOptions options, bool fresh, CancellationToken cancellationToken)
    {
        var now = DateTime.UtcNow.Ticks;
        if (fresh || _localInstalled is null || now - Interlocked.Read(ref _localInstalledTicks) > TimeSpan.FromSeconds(30).Ticks)
        {
            _localInstalled = await ComputeRouter.ReadTagsAsync(_http, options.OllamaUrl, TimeSpan.FromSeconds(3), cancellationToken).ConfigureAwait(false) ?? _localInstalled;
            Interlocked.Exchange(ref _localInstalledTicks, now);
        }

        return _localInstalled;
    }

    /// <summary>
    /// Nazwa z Ollamy modelu domyślnego tego PC (<c>qwen3.5:9b</c> → <c>qwen3.5:9b-q4_K_M</c>) — goście mogą go wpisać wprost
    /// tylko pod tą nazwą albo nazwą z ustawień. Null = nie ustawiony albo nie zainstalowany.
    /// </summary>
    private async Task<string?> DefaultModelNameAsync(GatewayOptions options, CancellationToken cancellationToken)
    {
        if (string.IsNullOrWhiteSpace(options.PreferredModel))
        {
            return null;
        }

        var installed = await LocalInstalledAsync(options, fresh: false, cancellationToken).ConfigureAwait(false);
        return installed?.Select(m => m.Name).FirstOrDefault(n => GatewayModels.Same(n, options.PreferredModel) && !IsOllamaCloudModel(n));
    }

    /// <summary>
    /// Czy gość może liczyć modelem o tej nazwie (dokładnej — <see cref="GatewayModels.Exact"/>): lista dozwolonych pusta, model z listy
    /// albo model domyślny tego PC (nazwa z ustawień albo <paramref name="defaultName"/> z Ollamy).
    /// </summary>
    internal static bool IsAllowedForOthers(string? model, GatewayOptions options, string? defaultName)
        => options.AllowedModels is not { Count: > 0 } allowed || allowed.Any(a => GatewayModels.Exact(model, a))
            || GatewayModels.Exact(model, options.PreferredModel) || GatewayModels.Exact(model, defaultName);

    /// <summary>
    /// Stan tego komputera do wyboru i do modelu domyślnego: kolejka, modele Ollamy (lista ważna 30 s, <paramref name="fresh"/> = czytaj
    /// teraz) i to, co w pamięci karty. Z <paramref name="forGuest"/> tylko modele dozwolone dla innych komputerów.
    /// </summary>
    private async Task<MachineState> LocalStateAsync(GatewayOptions options, bool forGuest, bool fresh, CancellationToken cancellationToken)
    {
        var installed = await LocalInstalledAsync(options, fresh, cancellationToken).ConfigureAwait(false);
        await RefreshLoadedAsync(options, cancellationToken).ConfigureAwait(false);
        var snapshot = Queue.Snapshot();
        if (forGuest && installed is not null && options.AllowedModels is { Count: > 0 })
        {
            var defaultName = installed.Select(m => m.Name).FirstOrDefault(n => GatewayModels.Same(n, options.PreferredModel) && !IsOllamaCloudModel(n));
            installed = installed.Where(m => IsAllowedForOthers(m.Name, options, defaultName)).ToList();
        }

        return new MachineState
        {
            Name = options.MachineName,
            Url = null,
            Available = true,
            Running = snapshot.Count(i => i.State == QueueState.Running),
            Waiting = snapshot.Count(i => i.State == QueueState.Waiting),
            Slots = Math.Max(1, options.Parallel),
            BusySeconds = BusySeconds(snapshot),
            VramGb = ComputeRouter.ParseGpuGb(options.GpuDescription),
            MaxContext = options.MaxContextForOthers,
            DefaultModel = string.IsNullOrWhiteSpace(options.PreferredModel) ? null : options.PreferredModel.Trim(),
            Installed = installed,
            Loaded = _localLoaded ?? [],
        };
    }

    /// <summary>
    /// Komputery do wyboru dla zapytania z tego PC: pierwszy główny, potem ten PC (gdy główny jest inny; null) i pozostałe zaznaczone.
    /// Wpis z listy z niepoprawnym adresem (bez <c>https://</c>, bez hosta; <c>http://</c> tylko dla 127.0.0.1) jest pomijany —
    /// inne komputery dostają zapytania wyłącznie szyfrowanym połączeniem, a zły wpis nie może zatrzymać liczenia.
    /// </summary>
    internal static IReadOnlyList<ComputeTarget?> Candidates(GatewayOptions options)
    {
        var list = new List<ComputeTarget?>();
        var main = options.IsRemote ? options.RemoteUrl!.Trim().TrimEnd('/') : null;
        list.Add(main is null ? null : new ComputeTarget(main, options.RemoteName));
        if (main is not null && options.UseThisComputer)
        {
            list.Add(null);
        }

        foreach (var target in options.Targets ?? [])
        {
            var url = (target?.Url ?? "").Trim().TrimEnd('/');
            if (ComputeRouter.TryTargetUri(url, out _) && !string.Equals(url, main, StringComparison.OrdinalIgnoreCase)
                && !list.Any(t => t is not null && string.Equals(t.Url, url, StringComparison.OrdinalIgnoreCase)))
            {
                list.Add(new ComputeTarget(url, target!.Name));
            }
        }

        return list;
    }

    private static int? ReadTemperatureSafe(GatewayOptions options)
    {
        try
        {
            return options.ReadTemperature?.Invoke();
        }
        catch (Exception e) when (e is InvalidOperationException or System.ComponentModel.Win32Exception or DllNotFoundException)
        {
            return null;
        }
    }

    /// <summary>Model Ollamy liczony na serwerach ollama.com (tag <c>cloud</c> albo <c>…-cloud</c>), np. <c>deepseek-v3.1:671b-cloud</c>.</summary>
    internal static bool IsOllamaCloudModel(string? model)
    {
        var name = (model ?? "").Trim().ToLowerInvariant();
        var colon = name.LastIndexOf(':');
        var tag = colon >= 0 ? name[(colon + 1)..] : "";
        return tag == "cloud" || tag.EndsWith("-cloud", StringComparison.Ordinal) || name.EndsWith("-cloud", StringComparison.Ordinal);
    }

    /// <summary>
    /// Opcje modelu (<c>options</c>), które gość może ustawić: tylko sposób losowania i długość. Pozostałe (np. <c>num_gpu</c>,
    /// <c>num_thread</c>, <c>num_batch</c>, <c>main_gpu</c>, <c>use_mmap</c>, <c>use_mlock</c>, <c>numa</c>, <c>low_vram</c>) zmieniają
    /// sposób wczytania modelu — Ollama przeładowałaby model właściciela albo zepchnęła go na procesor — więc brama je usuwa.
    /// </summary>
    internal static readonly IReadOnlySet<string> GuestModelOptions = new HashSet<string>(StringComparer.Ordinal)
    {
        "temperature", "top_p", "top_k", "min_p", "repeat_penalty", "repeat_last_n", "presence_penalty", "frequency_penalty",
        "seed", "stop", "num_ctx", "num_predict",
    };

    /// <summary>
    /// Sprawdza zapytanie innego komputera i dopasowuje je do zasad tego PC: model z listy dozwolonych (nazwa dokładna —
    /// <see cref="GatewayModels.Exact"/>; model domyślny tego PC zawsze, także pod nazwą z Ollamy <paramref name="defaultName"/>),
    /// w <c>options</c> tylko <see cref="GuestModelOptions"/>, kontekst nie większy niż <see cref="GatewayOptions.MaxContextForOthers"/>
    /// (większy = błąd, nie ciche obcięcie; brak <c>num_ctx</c> = ten kontekst, żeby ustawienie z pliku modelu nie obeszło limitu),
    /// długość odpowiedzi najwyżej <see cref="GatewayOptions.MaxPredictForOthers"/> (<c>num_predict</c>; w API zgodnym z OpenAI
    /// <c>max_tokens</c>) i <c>keep_alive</c> tego PC. Zwraca opis błędu albo null. Nazwy pól sprawdza wcześniej <see cref="ParseBody"/>.
    /// </summary>
    internal static string? ApplyLimitsForOthers(JsonObject body, string path, GatewayOptions options, string? defaultName = null)
    {
        if (options.AllowedModels is { Count: > 0 } allowed && body["model"] is JsonValue asked && asked.TryGetValue<string>(out var wanted)
            && !GatewayModels.IsDefault(wanted) && !IsAllowedForOthers(wanted, options, defaultName))
        {
            return $"{options.MachineName} liczy innym komputerom tylko modele: {string.Join(", ", allowed)} (albo model „{GatewayModels.DefaultAlias}”). "
                + $"Modelu {PeerInfo.Clean(wanted, 120)} nie ma na tej liście (nazwa musi być dokładnie taka jak na liście).";
        }

        var generates = path.Equals("/api/chat", StringComparison.OrdinalIgnoreCase) || path.Equals("/api/generate", StringComparison.OrdinalIgnoreCase)
            || path.Equals("/v1/chat/completions", StringComparison.OrdinalIgnoreCase) || path.Equals("/v1/completions", StringComparison.OrdinalIgnoreCase);

        // API zgodne z OpenAI (/v1/…) nie ma pola na kontekst ani keep_alive — Ollama liczy je z własnym kontekstem domyślnym.
        // Długość odpowiedzi ogranicza max_tokens; „options”, gdyby przyszło, przechodzi te same ograniczenia co w API Ollamy.
        if (!path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase))
        {
            if (generates)
            {
                LimitOpenAiTokens(body, options.MaxPredictForOthers);
            }

            return body["options"] is JsonObject openAiOptions ? LimitModelOptions(openAiOptions, options, generates, addMissing: false) : null;
        }

        if (body["options"] is not JsonObject modelOptions)
        {
            body["options"] = modelOptions = new JsonObject();
        }

        var error = LimitModelOptions(modelOptions, options, generates, addMissing: true);
        if (error is not null)
        {
            return error;
        }

        body["keep_alive"] = options.KeepAliveForOthers;
        return null;
    }

    /// <summary>
    /// <c>options</c> gościa: usuwa pola spoza <see cref="GuestModelOptions"/>, sprawdza <c>num_ctx</c> i przycina <c>num_predict</c>
    /// (przy liczeniu tekstu). Z <paramref name="addMissing"/> brakujący <c>num_ctx</c> i <c>num_predict</c> dostają limit tego PC.
    /// </summary>
    private static string? LimitModelOptions(JsonObject modelOptions, GatewayOptions options, bool generates, bool addMissing)
    {
        foreach (var name in modelOptions.Select(p => p.Key).Where(k => !GuestModelOptions.Contains(k)).ToList())
        {
            modelOptions.Remove(name);
        }

        if (modelOptions["num_ctx"] is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<double>(out var context) && context >= 1)
        {
            if (context > options.MaxContextForOthers)
            {
                return $"{options.MachineName} przyjmuje od innych komputerów kontekst do {options.MaxContextForOthers} tokenów, "
                    + $"a to zapytanie chce {context:0}. Zmniejsz kontekst albo licz na swoim komputerze.";
            }
        }
        else if (addMissing || modelOptions.ContainsKey("num_ctx"))
        {
            modelOptions["num_ctx"] = options.MaxContextForOthers;
        }

        var limit = options.MaxPredictForOthers;
        if (generates && limit > 0 && !IsCount(modelOptions["num_predict"], limit) && (addMissing || modelOptions.ContainsKey("num_predict")))
        {
            // Brak, 0 i wartości ujemne znaczą w Ollamie „pisz do końca” — gość dostaje limit tego PC.
            modelOptions["num_predict"] = limit;
        }

        return null;
    }

    /// <summary>API zgodne z OpenAI: <c>max_tokens</c> zawsze najwyżej <paramref name="limit"/>, <c>max_completion_tokens</c> — gdy jest.</summary>
    private static void LimitOpenAiTokens(JsonObject body, int limit)
    {
        if (limit <= 0)
        {
            return;
        }

        if (!IsCount(body["max_tokens"], limit))
        {
            body["max_tokens"] = limit;
        }

        if (body.ContainsKey("max_completion_tokens") && !IsCount(body["max_completion_tokens"], limit))
        {
            body["max_completion_tokens"] = limit;
        }
    }

    /// <summary>Liczba od 1 do <paramref name="limit"/>.</summary>
    private static bool IsCount(JsonNode? node, int limit)
        => node is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<double>(out var number) && number >= 1 && number <= limit;

    /// <summary>
    /// Czyta treść zapytania jako obiekt JSON i sprawdza nazwy pól. Ollama dopasowuje pola bez względu na wielkość liter
    /// („Model”, „OPTIONS”, a nawet „optionſ”), a przy powtórzeniu bierze ostatnie — brama czytałaby wtedy co innego niż Ollama
    /// i limity dla gości oraz blokada modeli z chmury dałyby się obejść. Dlatego każde pole najwyższego poziomu musi być
    /// zapisane małymi literami ASCII i wystąpić raz (także pola w <c>options</c>). Zwraca opis błędu (HTTP 400) albo null.
    /// </summary>
    internal static string? ParseBody(byte[] body, out JsonObject? json)
    {
        json = null;
        try
        {
            using var document = JsonDocument.Parse(body);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return "Zapytanie nie jest poprawnym obiektem JSON.";
            }

            var seen = new HashSet<string>(StringComparer.Ordinal);
            foreach (var property in root.EnumerateObject())
            {
                if (property.Name.Any(c => c >= 128 || c is >= 'A' and <= 'Z'))
                {
                    return $"Pole „{PeerInfo.Clean(property.Name, 40)}” w zapytaniu: nazwy pól pisz małymi literami bez polskich znaków "
                        + "(np. model, messages, options, keep_alive) — brama nie przyjmuje innej pisowni.";
                }

                if (!seen.Add(property.Name))
                {
                    return $"Pole „{PeerInfo.Clean(property.Name, 40)}” występuje w zapytaniu dwa razy.";
                }

                if (property.NameEquals("options") && property.Value.ValueKind == JsonValueKind.Object)
                {
                    var inner = new HashSet<string>(StringComparer.Ordinal);
                    foreach (var option in property.Value.EnumerateObject())
                    {
                        if (!inner.Add(option.Name))
                        {
                            return $"Pole „{PeerInfo.Clean(option.Name, 40)}” występuje w „options” dwa razy.";
                        }
                    }
                }
            }

            json = JsonNode.Parse(body) as JsonObject;
            return json is null ? "Zapytanie nie jest poprawnym obiektem JSON." : null;
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            json = null;
            return "Zapytanie nie jest poprawnym obiektem JSON.";
        }
    }

    /// <summary>
    /// Zostawia w liście modeli Ollamy (<c>/api/tags</c>, <c>/api/ps</c>: tablica <c>models</c>; <c>/v1/models</c>: tablica <c>data</c>)
    /// tylko modele, które przepuszcza <paramref name="keep"/> — goście z listą modeli dozwolonych nie widzą pozostałych.
    /// Null = to nie jest lista modeli do odczytania (brama wtedy nic nie pokazuje).
    /// </summary>
    internal static string? FilterModelList(string json, Func<string, bool> keep)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject root)
            {
                return null;
            }

            foreach (var key in new[] { "models", "data" })
            {
                if (root[key] is not JsonArray list)
                {
                    continue;
                }

                for (var i = list.Count - 1; i >= 0; i--)
                {
                    var name = list[i] is JsonObject item ? TextOf(item["name"]) ?? TextOf(item["model"]) ?? TextOf(item["id"]) : null;
                    if (name is null || !keep(name))
                    {
                        list.RemoveAt(i);
                    }
                }
            }

            return root.ToJsonString();
        }
        catch (Exception e) when (e is JsonException or ArgumentException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string? TextOf(JsonNode? node) => node is JsonValue value && value.TryGetValue<string>(out var text) ? text : null;

    /// <summary>
    /// Hasło gościa przy pytaniu o opis bramy (<c>GET /lokalneai/info</c>) z innego komputera: dobre = opis ze szczegółami. Bez hasła —
    /// opis podstawowy i nic więcej. Złe hasło liczy się do przerwy po 5 błędach (inaczej opis byłby sposobem na zgadywanie hasła
    /// bez limitu); w czasie przerwy hasła się nie sprawdza. Odpowiedź niesie nagłówek <see cref="GatewayHeaders.GuestAccepted"/>.
    /// </summary>
    private bool CheckInfoPassword(HttpContext context, IPAddress remote, GatewayOptions options)
    {
        if (string.IsNullOrEmpty(options.GuestPassword))
        {
            return false;
        }

        var candidates = GuestPassword.Candidates(context.Request.Headers[GatewayHeaders.Password].ToString(), context.Request.Headers.Authorization.ToString());
        if (candidates.Count == 0)
        {
            return false;
        }

        var who = remote.ToString();
        var accepted = false;
        if (!_lockout.IsLocked(who, out _))
        {
            accepted = GuestPassword.Matches(candidates, options.GuestPassword);
            if (accepted)
            {
                _lockout.Succeed(who);
            }
            else
            {
                var locked = _lockout.Fail(who);
                OnActivity($"Odrzucono {who}: złe hasło gościa" + (locked ? $" — {GuestLockout.MaxFailures}. raz, przerwa {GuestLockout.Window.TotalMinutes:0} min." : "."));
            }
        }

        context.Response.Headers[GatewayHeaders.GuestAccepted] = accepted ? "1" : "0";
        return accepted;
    }

    private async Task StartCoreAsync()
    {
        if (_app is not null)
        {
            return;
        }

        var options = _options;
        LanError = null;
        OllamaExposureProblem = null;
        LanPort = 0;
        _lanNetworks = [];
        if (options.ShareOnLan)
        {
            // Próba na jednym komputerze (LoopbackCountsAsLan): „sieć” to drugi port na 127.0.0.1 — bez okna zapory Windows.
            var networks = options.LoopbackCountsAsLan ? [] : LanAccess.SharingNetworks();
            if (string.IsNullOrEmpty(options.GuestPassword))
            {
                LanError = "Nie udostępniam: ustaw hasło dla gości (Ustawienia → Udostępnianie). Bez hasła brama nie wpuszcza innych komputerów.";
            }
            else if (!options.LoopbackCountsAsLan && networks.Count == 0)
            {
                LanError = "Nie udostępniam: ten komputer nie ma sieci lokalnej z prywatnym adresem IPv4 (10.x, 172.16–31.x, 192.168.x). "
                    + "Przez VPN i poza siecią lokalną brama nie udostępnia.";
            }
            else if ((OllamaExposureProblem = await CheckOllamaExposureAsync(options).ConfigureAwait(false)) is { } exposed)
            {
                // Ollama widoczna w sieci = liczenie z pominięciem hasła i szyfrowania; brama nie udostępnia, dopóki to zostaje.
                LanError = "Nie udostępniam: " + exposed;
                OnActivity(exposed);
            }
            else
            {
                try
                {
                    _app = await LaunchAsync(options, networks, onLan: true).ConfigureAwait(false);
                    IsListeningOnLan = true;
                    _lanNetworks = networks;
                }
                catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or InvalidOperationException
                    or System.Security.Cryptography.CryptographicException or System.Security.Authentication.AuthenticationException)
                {
                    LanError = $"Nie otworzyłem portu {options.Port} w sieci: {e.Message}";
                }
            }
        }

        if (_app is null)
        {
            try
            {
                _app = await LaunchAsync(options, [], onLan: false).ConfigureAwait(false);
                IsListeningOnLan = false;
            }
            catch (Exception e) when (e is IOException or System.Net.Sockets.SocketException or InvalidOperationException)
            {
                throw new GatewayException($"Brama nie wystartowała na porcie {options.Port}: {e.Message}", e);
            }
        }

        if (IsListeningOnLan && options.DiscoveryPort > 0)
        {
            // Odpowiedź UDP idzie bez szyfrowania i bez hasła: tylko opis podstawowy.
            _responder = PeerDiscovery.TryStartResponder(options.DiscoveryPort, () => DescribeSelf(withDetails: false), IsAllowedPeer,
                options.LoopbackCountsAsLan ? IPAddress.Loopback : null);
        }

        if (IsListeningOnLan && !options.LoopbackCountsAsLan && !_watchingNetwork)
        {
            NetworkChange.NetworkAddressChanged += OnNetworkAddressChanged;
            _watchingNetwork = true;
        }
    }

    private async Task StopCoreAsync()
    {
        if (_watchingNetwork)
        {
            NetworkChange.NetworkAddressChanged -= OnNetworkAddressChanged;
            _watchingNetwork = false;
        }

        _responder?.Dispose();
        _responder = null;
        var app = _app;
        _app = null;
        IsListeningOnLan = false;
        LanPort = 0;
        _lanNetworks = [];
        if (app is not null)
        {
            await app.StopAsync().ConfigureAwait(false);
            await app.DisposeAsync().ConfigureAwait(false);
        }
    }

    /// <summary>Windows zgłasza zmianę adresu (także chwilową przy odnawianiu DHCP) — sprawdzamy po chwili, raz na serię zgłoszeń.</summary>
    private void OnNetworkAddressChanged(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _networkCheck, 1) == 1)
        {
            return;
        }

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
                Interlocked.Exchange(ref _networkCheck, 0);
                await StopSharingIfNetworksChangedAsync(LanAccess.SharingNetworks()).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is GatewayException or IOException or InvalidOperationException or ObjectDisposedException)
            {
                OnActivity("Po zmianie adresu sieciowego brama nie wystartowała ponownie: " + ex.Message);
            }
            finally
            {
                Interlocked.Exchange(ref _networkCheck, 0);
            }
        });
    }

    private X509Certificate2 CertificateFor(GatewayOptions options)
        => options.Certificate ?? (_temporaryCertificate ??= GatewayCertificate.CreateTemporary(options.MachineName));

    /// <summary>
    /// Czy Ollama tego PC jest dostępna z sieci z pominięciem bramy (<see cref="GatewayOptions.OllamaExposureCheck"/>; domyślnie
    /// <see cref="OllamaExposure.CheckAsync(string?, CancellationToken)"/>, a z podstawioną Ollamą — bez sprawdzania). Najwyżej 5 s.
    /// </summary>
    private static async Task<string?> CheckOllamaExposureAsync(GatewayOptions options)
    {
        var check = options.OllamaExposureCheck
            ?? (options.UpstreamHandler is null ? token => OllamaExposure.CheckAsync(options.OllamaUrl, token) : null);
        if (check is null)
        {
            return null;
        }

        using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        try
        {
            return await check(limit.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return null; // sprawdzenie nie skończyło się w czasie — połączenia z tym samym komputerem nie trwają tak długo
        }
    }

    /// <summary>
    /// Limit połączeń na porcie dla innych komputerów (<see cref="GatewayOptions.MaxGuestConnections"/>), zanim zacznie się
    /// szyfrowanie: nadmiarowe połączenie jest od razu zamykane. Licznik jest wspólny dla wszystkich adresów sieci lokalnej.
    /// </summary>
    private Func<ConnectionDelegate, ConnectionDelegate> LimitGuestConnections(int max) => next => async connection =>
    {
        if (max > 0 && Interlocked.Increment(ref _guestConnections) > max)
        {
            Interlocked.Decrement(ref _guestConnections);
            await connection.Transport.Output.CompleteAsync().ConfigureAwait(false);
            return;
        }

        try
        {
            await next(connection).ConfigureAwait(false);
        }
        finally
        {
            if (max > 0)
            {
                Interlocked.Decrement(ref _guestConnections);
            }
        }
    };

    /// <summary>Port HTTPS dla innych komputerów: tylko HTTP/1.1, tylko TLS 1.2/1.3, limit połączeń przed szyfrowaniem.</summary>
    private void ConfigureGuestListener(ListenOptions listen, GatewayOptions options, X509Certificate2 certificate)
    {
        listen.Protocols = HttpProtocols.Http1; // bez HTTP/2: jedno połączenie = jedno zapytanie naraz, więc limit połączeń działa
        listen.Use(LimitGuestConnections(options.MaxGuestConnections));
        listen.UseHttps(new HttpsConnectionAdapterOptions { ServerCertificate = certificate, SslProtocols = GatewayTrust.TlsProtocols });
    }

    private async Task<WebApplication> LaunchAsync(GatewayOptions options, IReadOnlyList<LocalNetwork> networks, bool onLan)
    {
        var certificate = onLan ? CertificateFor(options) : null;
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        builder.WebHost.UseShutdownTimeout(TimeSpan.FromSeconds(2));
        builder.WebHost.ConfigureKestrel(kestrel =>
        {
            kestrel.AddServerHeader = false;
            kestrel.Limits.MaxRequestBodySize = options.MaxRequestBytes;
            // Bezczynne połączenie i wolne nagłówki nie trzymają miejsca długo (domyślnie 130 s i 30 s).
            kestrel.Limits.KeepAliveTimeout = TimeSpan.FromSeconds(30);
            kestrel.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(10);

            // Programy z tego PC: zwykłe HTTP, tylko 127.0.0.1, bez hasła (jak Ollama).
            kestrel.Listen(IPAddress.Loopback, options.Port);
            if (certificate is null)
            {
                return;
            }

            // Inne komputery: tylko HTTPS i tylko na adresach sieci lokalnej (nie na VPN, nie na wszystkich kartach).
            if (options.LoopbackCountsAsLan)
            {
                // Próba: port o jeden wyżej (--port 11445 → https://127.0.0.1:11446), przy porcie 0 — dowolny wolny.
                kestrel.Listen(IPAddress.Loopback, options.Port == 0 ? 0 : options.Port + 1, listen => ConfigureGuestListener(listen, options, certificate));
            }
            else
            {
                foreach (var network in networks.DistinctBy(n => n.Address))
                {
                    kestrel.Listen(network.Address, options.Port, listen => ConfigureGuestListener(listen, options, certificate));
                }
            }
        });
        var app = builder.Build();
        app.Run(HandleAsync);
        try
        {
            await app.StartAsync().ConfigureAwait(false);
        }
        catch
        {
            await app.DisposeAsync().ConfigureAwait(false);
            throw;
        }

        int? httpPort = null;
        int? httpsPort = null;
        foreach (var address in app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses ?? [])
        {
            if (Uri.TryCreate(address.Replace("://+:", "://localhost:", StringComparison.Ordinal), UriKind.Absolute, out var uri))
            {
                if (uri.Scheme == Uri.UriSchemeHttps)
                {
                    httpsPort ??= uri.Port;
                }
                else
                {
                    httpPort ??= uri.Port;
                }
            }
        }

        Port = httpPort ?? options.Port;
        LanPort = certificate is null ? 0 : httpsPort ?? options.Port;
        if (certificate is not null)
        {
            CertificateFingerprint = GatewayCertificate.Fingerprint(certificate);
        }

        return app;
    }

    private bool IsAllowedPeer(IPAddress remote)
        => (LanAccess.IsLoopback(remote) && _options.ShareOnLan) || LanAccess.IsInLocalSubnet(remote, _lanNetworks);

    /// <summary>Czy połączenie przez port dla innych komputerów przyszło z podsieci, w której brama udostępnia (tylko IPv4).</summary>
    private bool IsAllowedGuest(IPAddress remote, GatewayOptions options)
    {
        var address = LanAccess.Normalize(remote);
        return (options.LoopbackCountsAsLan && IPAddress.IsLoopback(address))
            || (address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork && LanAccess.IsInLocalSubnet(address, _lanNetworks));
    }

    /// <summary>Sprawdza hasło gościa; zwraca false (po wysłaniu odpowiedzi 401/403/429), gdy nie wpuszcza.</summary>
    private async Task<bool> CheckGuestAsync(HttpContext context, IPAddress remote, GatewayOptions options)
    {
        var who = remote.ToString();
        if (_lockout.IsLocked(who, out var left))
        {
            await WriteErrorAsync(context, 429, $"Za dużo błędnych haseł gościa z tego komputera. {options.MachineName} nie przyjmuje go jeszcze przez "
                + $"{Math.Max(1, (int)Math.Ceiling(left.TotalMinutes))} min.").ConfigureAwait(false);
            return false;
        }

        if (string.IsNullOrEmpty(options.GuestPassword))
        {
            await WriteErrorAsync(context, 403, $"{options.MachineName} nie ma ustawionego hasła dla gości, więc nikogo nie wpuszcza.").ConfigureAwait(false);
            return false;
        }

        var candidates = GuestPassword.Candidates(context.Request.Headers[GatewayHeaders.Password].ToString(), context.Request.Headers.Authorization.ToString());
        if (GuestPassword.Matches(candidates, options.GuestPassword))
        {
            _lockout.Succeed(who);
            return true;
        }

        context.Response.Headers.WWWAuthenticate = "Bearer realm=\"Amadeusz\"";
        if (candidates.Count == 0)
        {
            await WriteErrorAsync(context, 401, $"{options.MachineName} wpuszcza inne komputery tylko z hasłem gościa. Wpisz je na swoim komputerze "
                + "w Ustawieniach → Menedżer poświadczeń (typ „Amadeusz”, adres = ten komputer).").ConfigureAwait(false);
            return false;
        }

        var locked = _lockout.Fail(who);
        OnActivity($"Odrzucono {who}: złe hasło gościa" + (locked ? $" — {GuestLockout.MaxFailures}. raz, przerwa {GuestLockout.Window.TotalMinutes:0} min." : "."));
        await WriteErrorAsync(context, 401, $"Złe hasło gościa dla {options.MachineName}. Popraw je w Ustawieniach → Menedżer poświadczeń (typ „Amadeusz”)."
            + (locked ? $" Po {GuestLockout.MaxFailures} błędach {options.MachineName} nie przyjmuje tego komputera przez {GuestLockout.Window.TotalMinutes:0} min." : "")).ConfigureAwait(false);
        return false;
    }

    private async Task HandleAsync(HttpContext context)
    {
        var options = _options;
        var request = context.Request;
        var remote = LanAccess.Normalize(context.Connection.RemoteIpAddress ?? IPAddress.None);

        // Inne komputery przychodzą tylko przez port HTTPS (adresy sieci lokalnej); HTTP słucha tylko na 127.0.0.1.
        var viaLan = request.IsHttps;
        var fromThisPc = !viaLan;
        var aborted = context.RequestAborted;

        if (request.Headers.ContainsKey("Origin"))
        {
            await WriteErrorAsync(context, 403, "Brama LokalneAI nie przyjmuje zapytań ze stron internetowych.").ConfigureAwait(false);
            return;
        }

        if (fromThisPc && !LanAccess.IsLoopback(remote))
        {
            await WriteErrorAsync(context, 403, "Inne komputery łączą się z bramą tylko szyfrowanym połączeniem (HTTPS).").ConfigureAwait(false);
            return;
        }

        if (viaLan)
        {
            if (!options.ShareOnLan || !IsListeningOnLan)
            {
                await WriteErrorAsync(context, 403, $"{options.MachineName} nie udostępnia teraz modelu innym komputerom.").ConfigureAwait(false);
                return;
            }

            if (!IsAllowedGuest(remote, options))
            {
                OnActivity($"Odrzucono {remote}: adres spoza podsieci {LanAccess.Describe(_lanNetworks)}.");
                await WriteErrorAsync(context, 403, $"{options.MachineName} przyjmuje zapytania tylko z podsieci {LanAccess.Describe(_lanNetworks)}.").ConfigureAwait(false);
                return;
            }
        }

        var path = request.Path.Value ?? "/";
        if (path == "/" && (HttpMethods.IsGet(request.Method) || HttpMethods.IsHead(request.Method)))
        {
            context.Response.ContentType = "text/plain; charset=utf-8";
            await context.Response.WriteAsync("LokalneAI: brama działa", aborted).ConfigureAwait(false);
            return;
        }

        if (path.Equals("/lokalneai/info", StringComparison.OrdinalIgnoreCase) && HttpMethods.IsGet(request.Method))
        {
            var withDetails = fromThisPc || CheckInfoPassword(context, remote, options);
            if (withDetails)
            {
                await RefreshLoadedAsync(options, aborted).ConfigureAwait(false);
            }

            context.Response.ContentType = "application/json; charset=utf-8";
            await context.Response.WriteAsync(DescribeSelf(withDetails).ToJson(), aborted).ConfigureAwait(false);
            return;
        }

        // Nazwę komputera, kartę i stan kolejki (wyżej) widać w podsieci bez hasła; szczegóły i wszystko inne — tylko z hasłem gościa.
        if (viaLan && !await CheckGuestAsync(context, remote, options).ConfigureAwait(false))
        {
            return;
        }

        if (!Routes.TryGetValue(request.Method + " " + path, out var kind))
        {
            await WriteErrorAsync(context, 404, $"Brama LokalneAI nie przepuszcza {request.Method} {path}. Model pobiera i usuwa się w Ollamie na danym komputerze.").ConfigureAwait(false);
            return;
        }

        // Pełna kolejka gości: odmowa, zanim brama przeczyta (do 16 MB) i rozbierze treść zapytania. Właściwe sprawdzenie — niżej.
        if (viaLan && kind == RouteKind.Compute && Queue.WaitingFromOthers >= options.MaxWaitingFromOthers)
        {
            await WriteQueueFullAsync(context, options).ConfigureAwait(false);
            return;
        }

        byte[]? body = null;
        JsonObject? json = null;
        var limitsModels = !fromThisPc && options.AllowedModels is { Count: > 0 };
        if (HttpMethods.IsPost(request.Method))
        {
            try
            {
                body = await ReadBodyAsync(request, aborted).ConfigureAwait(false);
            }
            catch (BadHttpRequestException e)
            {
                await WriteErrorAsync(context, e.StatusCode, "Zapytanie jest za duże albo uszkodzone: " + e.Message).ConfigureAwait(false);
                return;
            }
            catch (Exception e) when (e is OperationCanceledException or IOException)
            {
                return;
            }

            // Liczenie zawsze, a opis modelu (POST /api/show) — gdy trzeba sprawdzić, czy gość pyta o model dozwolony.
            if (kind == RouteKind.Compute || limitsModels)
            {
                var bodyError = ParseBody(body, out json);
                if (bodyError is not null || json is null)
                {
                    await WriteErrorAsync(context, 400, bodyError ?? "Zapytanie nie jest poprawnym obiektem JSON.").ConfigureAwait(false);
                    return;
                }
            }
        }

        // Goście z listą modeli dozwolonych: model domyślny tego PC wolno im wpisać także pod nazwą z Ollamy.
        var guestDefault = limitsModels ? await DefaultModelNameAsync(options, aborted).ConfigureAwait(false) : null;
        if (!fromThisPc && json is not null)
        {
            if (kind == RouteKind.Compute)
            {
                var limitError = ApplyLimitsForOthers(json, path, options, guestDefault);
                if (limitError is not null)
                {
                    await WriteErrorAsync(context, 400, limitError).ConfigureAwait(false);
                    return;
                }

                body = Encoding.UTF8.GetBytes(json.ToJsonString());
            }
            else
            {
                // POST /api/show: Ollama bierze „model”, a bez niego „name” — oba, jeśli są, muszą być dozwolone.
                var shown = new[] { TextOf(json["model"]), TextOf(json["name"]) }.Where(n => n is not null).ToList();
                if (shown.Count == 0 || shown.Any(n => !IsAllowedForOthers(n, options, guestDefault)))
                {
                    await WriteErrorAsync(context, 403, $"{options.MachineName} pokazuje innym komputerom tylko modele: {string.Join(", ", options.AllowedModels)}.").ConfigureAwait(false);
                    return;
                }
            }
        }

        var forwarded = request.Headers[GatewayHeaders.Forwarded].ToString() == "1";
        var program = GatewayHeaders.Decode(request.Headers[GatewayHeaders.Program].ToString()) ?? ShortUserAgent(request) ?? "?";
        var computer = GatewayHeaders.Decode(request.Headers[GatewayHeaders.Computer].ToString())
            ?? (fromThisPc ? options.MachineName : remote.ToString());
        var preferred = GatewayModels.DecodeList(request.Headers[GatewayModels.PreferredHeader].ToString());
        var pathAndQuery = path + request.QueryString.Value;

        // Nagłówki do celu. Authorization programu z tego PC idzie tylko do Ollamy tego PC. Do innego komputera hasło gościa dokłada
        // GatewayTrust (hasło tamtego komputera), a hasło gościa, które przyszło do tego PC, nie idzie nigdzie dalej. Lista modeli
        // pytającego idzie dalej odczytana i zakodowana od nowa (najwyżej 8 nazw), nie przepisana z nagłówka.
        Dictionary<string, string> HeadersFor(bool remoteTarget)
        {
            var result = new Dictionary<string, string> { [GatewayHeaders.Program] = GatewayHeaders.Encode(program) };
            if (remoteTarget)
            {
                result[GatewayHeaders.Computer] = GatewayHeaders.Encode(options.MachineName);
                result[GatewayHeaders.Forwarded] = "1";
                if (preferred.Count > 0)
                {
                    result[GatewayModels.PreferredHeader] = GatewayModels.EncodeList(preferred);
                }
            }
            else if (fromThisPc && request.Headers.Authorization.ToString() is { Length: > 0 } authorization)
            {
                result["Authorization"] = authorization;
            }

            return result;
        }

        // Komputer główny: inny komputer („Gdzie liczyć”) albo Ollama tego PC. Listy modeli i stan pamięci (Meta) zawsze od głównego.
        var toRemote = fromThisPc && !forwarded && options.IsRemote;
        var target = toRemote ? options.RemoteUrl!.Trim().TrimEnd('/') : options.OllamaUrl.TrimEnd('/');
        var targetName = toRemote ? options.RemoteName ?? (Uri.TryCreate(target, UriKind.Absolute, out var mainUri) ? mainUri.Host : target) : options.MachineName;
        if (kind == RouteKind.Meta)
        {
            if (toRemote && !ComputeRouter.TryTargetUri(target, out _))
            {
                await WriteBadTargetAsync(context, targetName, target).ConfigureAwait(false);
                return;
            }

            // Goście z listą modeli dozwolonych widzą na listach tylko te modele (i model domyślny).
            Func<string, bool>? keep = limitsModels && path.ToLowerInvariant() is "/api/tags" or "/api/ps" or "/v1/models"
                ? name => IsAllowedForOthers(name, options, guestDefault)
                : null;
            await ForwardAsync(context, toRemote ? _remoteHttp : _http, target, targetName, toRemote, pathAndQuery, body, HeadersFor(toRemote), aborted, keepModel: keep).ConfigureAwait(false);
            return;
        }

        var model = TextOf(json?["model"]);
        if (IsOllamaCloudModel(model))
        {
            await WriteCloudModelAsync(context, model!).ConfigureAwait(false);
            return;
        }

        var isApi = path.StartsWith("/api/", StringComparison.OrdinalIgnoreCase);
        int? wantedContext = isApi && json?["options"] is JsonObject askedOptions && askedOptions["num_ctx"] is JsonValue ctxValue
            && ctxValue.GetValueKind() == JsonValueKind.Number && ctxValue.TryGetValue<double>(out var ctxNumber)
            ? (int)Math.Clamp(ctxNumber, 0, int.MaxValue) : null;

        // Kilka komputerów na liście: zajęty główny nie zatrzymuje zapytania — liczy wolny, który je obsłuży. Wybór nie może
        // zepsuć zapytania: gdy się nie uda (zły wpis, sieć), liczy komputer główny jak bez listy.
        if (fromThisPc && !forwarded && Candidates(options) is { Count: > 1 } candidates)
        {
            try
            {
                var pick = await PickMachineAsync(candidates, new RouteRequest(model, wantedContext, preferred), options, program, aborted).ConfigureAwait(false);
                toRemote = !pick.IsLocal;
                target = toRemote ? pick.Url! : options.OllamaUrl.TrimEnd('/');
                targetName = toRemote ? pick.Name : options.MachineName;
            }
            catch (OperationCanceledException) when (aborted.IsCancellationRequested)
            {
                return;
            }
            catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException
                or UriFormatException or ArgumentException or JsonException or NotSupportedException)
            {
                OnActivity($"{program}: wybór komputera się nie udał ({PeerInfo.Clean(e.Message, 200)}) — liczy komputer główny.");
            }
        }

        if (toRemote && !ComputeRouter.TryTargetUri(target, out _))
        {
            await WriteBadTargetAsync(context, targetName, target).ConfigureAwait(false);
            return;
        }

        // Model „domyślny” zamienia komputer, który liczy: na swój model i swój stały kontekst (bez przeładowań modelu).
        if (!toRemote && GatewayModels.IsDefault(model) && json is not null)
        {
            if (IsOllamaCloudModel(options.PreferredModel))
            {
                await WriteCloudModelAsync(context, options.PreferredModel!.Trim()).ConfigureAwait(false);
                return;
            }

            var local = await LocalStateAsync(options, forGuest: !fromThisPc, fresh: false, aborted).ConfigureAwait(false);
            var resolved = ComputeRouter.ResolveDefault(local, preferred)
                ?? ComputeRouter.ResolveDefault(await LocalStateAsync(options, forGuest: !fromThisPc, fresh: true, aborted).ConfigureAwait(false), preferred);
            if (resolved is null)
            {
                await WriteErrorAsync(context, 400, string.IsNullOrWhiteSpace(options.PreferredModel)
                    ? $"{options.MachineName} nie ma ustawionego modelu domyślnego ani żadnego z modeli z listy pytającego ({(preferred.Count == 0 ? "pusta" : string.Join(", ", preferred))}). "
                        + "Ustaw go w Ustawieniach → Udostępnianie („Model domyślny”) albo wybierz model wprost."
                    : $"Model domyślny komputera {options.MachineName} ({options.PreferredModel}) nie jest zainstalowany w jego Ollamie. Popraw go w Ustawieniach → Udostępnianie.").ConfigureAwait(false);
                return;
            }

            // Model podstawiony przez bramę przechodzi tę samą blokadę chmury Ollamy co model wpisany wprost.
            if (IsOllamaCloudModel(resolved))
            {
                await WriteCloudModelAsync(context, resolved).ConfigureAwait(false);
                return;
            }

            // Kontekst da się ustawić tylko w API Ollamy; w API zgodnym z OpenAI (/v1/…) model domyślny liczy z kontekstem Ollamy.
            if (isApi)
            {
                if (wantedContext is int tooBig && tooBig > options.MaxContextForOthers)
                {
                    await WriteErrorAsync(context, 400, $"Model domyślny na {options.MachineName} liczy ze stałym kontekstem {options.MaxContextForOthers} tokenów, "
                        + $"a to zapytanie chce {tooBig}. Zmniejsz kontekst albo wybierz model wprost.").ConfigureAwait(false);
                    return;
                }

                if (json["options"] is not JsonObject modelOptions)
                {
                    json["options"] = modelOptions = new JsonObject();
                }

                modelOptions["num_ctx"] = options.MaxContextForOthers;
            }

            json["model"] = resolved;
            model = resolved;
            body = Encoding.UTF8.GetBytes(json.ToJsonString());
        }

        var http = toRemote ? _remoteHttp : _http;
        var headers = HeadersFor(toRemote);
        var origin = fromThisPc ? RequestOrigin.ThisComputer : RequestOrigin.OtherComputer;
        var item = new QueueItem(origin, computer, remote.ToString(), program, model, DateTimeOffset.Now);
        if (origin == RequestOrigin.OtherComputer && Queue.WaitingFromOthers >= options.MaxWaitingFromOthers)
        {
            await WriteQueueFullAsync(context, options).ConfigureAwait(false);
            return;
        }

        if (toRemote)
        {
            _router.Enter(target);
            bool forwardedOk;
            try
            {
                using (Queue.TrackRemote(item, targetName))
                {
                    forwardedOk = await ForwardAsync(context, http, target, targetName, remote: true, pathAndQuery, body, headers, aborted).ConfigureAwait(false);
                }
            }
            finally
            {
                _router.Leave(target);
            }

            if (forwardedOk)
            {
                OnComputed(new ComputedRequest(program, targetName, Uri.TryCreate(target, UriKind.Absolute, out var computedOn) ? computedOn.Authority : target, DateTimeOffset.Now));
            }

            return;
        }

        IDisposable lease;
        try
        {
            lease = await Queue.EnterAsync(item, aborted).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            if (item.Rejected && !aborted.IsCancellationRequested)
            {
                OnActivity($"{computer} · {program}: odrzucone przez właściciela.");
                await WriteErrorAsync(context, 503, $"Właściciel komputera {options.MachineName} odrzucił to zapytanie.").ConfigureAwait(false);
            }

            return;
        }

        // Zapytanie innego komputera liczy się najwyżej GuestRequestTimeout (od wyjścia z kolejki) — potem przerwane jak „Odrzuć”.
        var guestTimeout = origin == RequestOrigin.OtherComputer && options.GuestRequestTimeout > TimeSpan.Zero ? options.GuestRequestTimeout : (TimeSpan?)null;
        using (lease)
        using (var timeLimit = guestTimeout is { } limitTime ? new CancellationTokenSource(limitTime) : new CancellationTokenSource())
        using (var linked = CancellationTokenSource.CreateLinkedTokenSource(aborted, item.Cancellation.Token, timeLimit.Token))
        {
            Interlocked.Exchange(ref _localLoadedTicks, 0); // po tym zapytaniu w pamięci karty może być inny model
            var clock = System.Diagnostics.Stopwatch.StartNew();
            var tail = new ResponseTail();
            var ok = await ForwardAsync(context, http, target, targetName, remote: false, pathAndQuery, body, headers, linked.Token, tail).ConfigureAwait(false);
            if (ok && !item.Rejected)
            {
                var (promptTokens, outputTokens) = tail.Read();
                NoteSpeed(tail.ReadSpeed());
                Tokens.Add(computer, fromThisPc ? null : remote.ToString(), fromThisPc, promptTokens, outputTokens, DateTimeOffset.Now);
                if (fromThisPc)
                {
                    OnComputed(new ComputedRequest(program, options.MachineName, null, DateTimeOffset.Now));
                }
            }

            if (!ok && guestTimeout is { } spent && timeLimit.IsCancellationRequested && !item.Rejected && !aborted.IsCancellationRequested)
            {
                var minutes = spent.TotalMinutes >= 1 ? $"{spent.TotalMinutes:0} min" : $"{spent.TotalSeconds:0} s";
                OnActivity($"{computer} · {program}: przerwane po {minutes} liczenia (limit czasu dla innych komputerów).");
                if (!context.Response.HasStarted)
                {
                    await WriteErrorAsync(context, 503, $"Zapytanie liczyło się dłużej niż {minutes} — {options.MachineName} przerywa wtedy zapytania innych komputerów. "
                        + "Skróć zadanie (krótsza odpowiedź, mniejszy kontekst) albo licz na swoim komputerze.").ConfigureAwait(false);
                }
                else
                {
                    context.Abort();
                }
            }
            else if (item.Rejected)
            {
                OnActivity($"{computer} · {program}: przerwane przez właściciela.");
                if (!context.Response.HasStarted)
                {
                    await WriteErrorAsync(context, 503, $"Właściciel komputera {options.MachineName} przerwał to zapytanie.").ConfigureAwait(false);
                }
                else
                {
                    context.Abort();
                }
            }
            else if (origin == RequestOrigin.OtherComputer && ok)
            {
                OnActivity(string.Format(CultureInfo.GetCultureInfo("pl-PL"), "{0} · {1}: policzone w {2:0.0} s.", computer, program, clock.Elapsed.TotalSeconds));
            }
        }
    }

    /// <summary>
    /// Wybiera komputer dla zapytania z tego PC. Najpierw sam komputer główny: gdy obsłuży zapytanie i jest wolny, liczy on, a pozostałych
    /// się nie sprawdza (wyłączony komputer z listy nie spowalnia wtedy zapytań). Dopiero zajęty albo niedostępny główny uruchamia
    /// sprawdzenie reszty (<see cref="ComputeRouter.Pick"/>).
    /// </summary>
    private async Task<MachineState> PickMachineAsync(
        IReadOnlyList<ComputeTarget?> candidates, RouteRequest wanted, GatewayOptions options, string program, CancellationToken cancellationToken)
    {
        Task<MachineState> StateOf(ComputeTarget? candidate) => candidate is null
            ? LocalStateAsync(options, forGuest: false, fresh: false, cancellationToken)
            : _router.RemoteAsync(candidate, cancellationToken);

        var main = await StateOf(candidates[0]).ConfigureAwait(false);
        var mainCan = ComputeRouter.CanServe(main, wanted, checkMemory: false, main: true);
        if (mainCan && main.IsFree)
        {
            return main;
        }

        var states = new List<MachineState> { main };
        states.AddRange(await Task.WhenAll(candidates.Skip(1).Select(StateOf)).ConfigureAwait(false));
        var pick = ComputeRouter.Pick(states, wanted, options.BusyAfterSeconds);
        if (!ReferenceEquals(pick, main))
        {
            var why = !main.Available ? "— " + (main.Problem ?? "nie odpowiada")
                : !mainCan ? "nie obsłuży tego zapytania (model albo kontekst)"
                : $"zajęty (liczy {main.Running}, czeka {main.Waiting})";
            OnActivity($"{program}: {main.Name} {why} — liczy {pick.Name}.");
        }

        return pick;
    }

    private static Task WriteQueueFullAsync(HttpContext context, GatewayOptions options)
        => WriteErrorAsync(context, 503, $"Kolejka na {options.MachineName} jest pełna ({options.MaxWaitingFromOthers} zapytań z innych komputerów). Spróbuj za chwilę.");

    private static Task WriteCloudModelAsync(HttpContext context, string model)
        => WriteErrorAsync(context, 403, $"Model {PeerInfo.Clean(model, 120)} liczy chmura Ollamy (ollama.com), a nie komputer w biurze. W LokalneAI jest wyłączony: "
            + "z chmury wolno tylko Claude, GPT i Gemini, dodane w Ustawieniach → Modele w chmurze.");

    private static Task WriteBadTargetAsync(HttpContext context, string name, string url)
        => WriteErrorAsync(context, 502, $"Adres komputera {name} („{PeerInfo.Clean(url, 120)}”) jest niepoprawny: inne komputery liczą tylko przez szyfrowane połączenie "
            + $"(https://nazwa:{GatewayOptions.DefaultPort}). Popraw go w Ustawieniach → Gdzie liczyć.");

    /// <summary>
    /// Przekazuje zapytanie dalej i strumieniuje odpowiedź. Zwraca true, gdy odpowiedź przeszła w całości. <paramref name="remote"/>:
    /// cel to brama innego komputera (false = Ollama tego PC). Z <paramref name="keepModel"/> odpowiedź jest listą modeli, z której
    /// zostają tylko przepuszczone (czytana w całości, do 8 MB).
    /// </summary>
    private async Task<bool> ForwardAsync(
        HttpContext context, HttpClient http, string target, string targetName, bool remote, string pathAndQuery, byte[]? body, Dictionary<string, string> headers,
        CancellationToken cancellationToken, ResponseTail? tail = null, Func<string, bool>? keepModel = null)
    {
        var label = remote ? targetName : "Ollama";
        if (!Uri.TryCreate(target + pathAndQuery, UriKind.Absolute, out var address))
        {
            await WriteErrorAsync(context, 502, $"Niepoprawny adres {label}: „{PeerInfo.Clean(target, 120)}”.").ConfigureAwait(false);
            return false;
        }

        using var message = new HttpRequestMessage(new HttpMethod(context.Request.Method), address);
        if (body is not null)
        {
            message.Content = new ByteArrayContent(body);
            message.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue("application/json");
        }

        foreach (var header in headers)
        {
            message.Headers.TryAddWithoutValidation(header.Key, header.Value);
        }

        HttpResponseMessage response;
        try
        {
            response = await http.SendAsync(message, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception e) when (e is HttpRequestException or InvalidOperationException or NotSupportedException)
        {
            var hint = !remote ? "Czy Ollama działa na tym komputerze?"
                : _trust.ProblemFor(GatewayTrust.Key(address)) is { } problem ? problem
                : address.Scheme == Uri.UriSchemeHttps && e.InnerException is System.Security.Authentication.AuthenticationException or IOException
                    ? "Szyfrowane połączenie się nie udało — czy tam działa Amadeusz 0.9 lub nowszy?"
                : "Czy LokalneAI tam działa, ma włączone udostępnianie i otwartą zaporę?";
            await WriteErrorAsync(context, 502, $"Nie ma połączenia z {label} ({address.Authority}): {e.Message} {hint}").ConfigureAwait(false);
            return false;
        }
        catch (OperationCanceledException)
        {
            return false;
        }

        using (response)
        {
            if (keepModel is not null && response.IsSuccessStatusCode)
            {
                string? filtered;
                try
                {
                    var text = await ComputeRouter.ReadLimitedAsync(response, 8 * 1024 * 1024, cancellationToken).ConfigureAwait(false);
                    filtered = text is null ? null : FilterModelList(text, keepModel);
                }
                catch (Exception e) when (e is OperationCanceledException or IOException or HttpRequestException)
                {
                    return false;
                }

                if (filtered is null)
                {
                    await WriteErrorAsync(context, 502, $"{_options.MachineName} nie odczytał listy modeli ze swojej Ollamy, więc jej nie pokazuje.").ConfigureAwait(false);
                    return false;
                }

                context.Response.StatusCode = (int)response.StatusCode;
                context.Response.Headers[GatewayHeaders.ComputedBy] = GatewayHeaders.Encode(targetName);
                context.Response.ContentType = "application/json; charset=utf-8";
                try
                {
                    await context.Response.WriteAsync(filtered, cancellationToken).ConfigureAwait(false);
                    return true;
                }
                catch (Exception e) when (e is OperationCanceledException or IOException)
                {
                    return false;
                }
            }

            context.Response.StatusCode = (int)response.StatusCode;
            context.Response.Headers[GatewayHeaders.ComputedBy] = GatewayHeaders.Encode(targetName);
            var contentType = response.Content.Headers.ContentType?.ToString();
            if (contentType is not null)
            {
                context.Response.ContentType = contentType;
            }

            try
            {
                await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
                var buffer = new byte[16 * 1024];
                int read;
                while ((read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    tail?.Append(buffer.AsSpan(0, read));
                    await context.Response.Body.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    await context.Response.Body.FlushAsync(cancellationToken).ConfigureAwait(false);
                }

                return response.IsSuccessStatusCode;
            }
            catch (Exception e) when (e is OperationCanceledException or IOException or HttpRequestException)
            {
                // Klient się rozłączył albo serwer przerwał odpowiedź: kończymy bez dalszego pisania.
                return false;
            }
        }
    }

    private static async Task<byte[]> ReadBodyAsync(HttpRequest request, CancellationToken cancellationToken)
    {
        using var buffer = new MemoryStream();
        await request.Body.CopyToAsync(buffer, cancellationToken).ConfigureAwait(false);
        return buffer.ToArray();
    }

    private static async Task WriteErrorAsync(HttpContext context, int status, string message)
    {
        if (context.Response.HasStarted)
        {
            return;
        }

        context.Response.StatusCode = status;
        context.Response.ContentType = "application/json; charset=utf-8";
        try
        {
            await context.Response.WriteAsync(JsonSerializer.Serialize(new { error = message }, ErrorJson), context.RequestAborted).ConfigureAwait(false);
        }
        catch (Exception e) when (e is OperationCanceledException or IOException)
        {
            // Klient już się rozłączył.
        }
    }

    private static string? ReadError(string body)
    {
        try
        {
            using var document = JsonDocument.Parse(body);
            return document.RootElement.ValueKind == JsonValueKind.Object && document.RootElement.TryGetProperty("error", out var error)
                ? error.ToString()
                : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static string? ShortUserAgent(HttpRequest request)
    {
        var agent = request.Headers.UserAgent.ToString();
        if (agent.Length == 0)
        {
            return null;
        }

        var first = agent.Split(' ', 2)[0];
        return first.Length > 40 ? first[..40] : first;
    }

    /// <summary>Średnia krocząca szybkości pisania (tokeny na sekundę) z odpowiedzi policzonych na tym PC.</summary>
    private void NoteSpeed(double? tokensPerSecond)
    {
        if (tokensPerSecond is not double value || value <= 0)
        {
            return;
        }

        lock (_speedLock)
        {
            _speed = _speed is double old ? old * 0.7 + value * 0.3 : value;
        }
    }

    private void OnActivity(string text) => Activity?.Invoke(this, text);

    private void OnComputed(ComputedRequest request) => Computed?.Invoke(this, request);
}
