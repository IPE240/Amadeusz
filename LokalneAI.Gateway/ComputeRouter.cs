using System.Collections.Concurrent;
using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace LokalneAI.Gateway;

/// <summary>
/// Inny komputer, na którym brama może liczyć zapytania z tego PC (wiersz z zaznaczonym polem na liście „Gdzie liczyć”).
/// </summary>
/// <param name="Url">Adres bramy tamtego komputera, np. <c>https://PC-ODS12:11435</c>.</param>
/// <param name="Name">Nazwa komputera do komunikatów; null = host z adresu.</param>
public sealed record ComputeTarget(string Url, string? Name = null);

/// <summary>
/// Nazwy modeli w zapytaniach do bramy: model „domyślny” (<see cref="DefaultAlias"/>) i porównywanie nazw z Ollamy.
/// Zapytanie z modelem domyślnym liczy model ustawiony na komputerze, który liczy (jego Ustawienia → Udostępnianie →
/// „Model domyślny”), ze stałym kontekstem tego komputera — bez przeładowywania modelu przy każdej zmianie pytającego.
/// </summary>
public static class GatewayModels
{
    /// <summary>Nazwa modelu w zapytaniu, którą brama zamienia na model domyślny komputera, który liczy (przyjmuje też „domyślny”).</summary>
    public const string DefaultAlias = "domyslny";

    /// <summary>
    /// Nagłówek z modelami, które pytający woli, od najlepszego (lista z umiejętności, rozdzielona przecinkami, zakodowana jak
    /// w adresie). Brama używa jej tylko dla modelu domyślnego, gdy komputer nie ma ustawionego własnego.
    /// </summary>
    public const string PreferredHeader = "X-LokalneAI-Modele";

    /// <summary>Czy to nazwa modelu domyślnego.</summary>
    public static bool IsDefault(string? model)
    {
        var name = (model ?? "").Trim();
        return name.Equals(DefaultAlias, StringComparison.OrdinalIgnoreCase) || name.Equals("domyślny", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Luźne dopasowanie nazwy z Ollamy do klucza — tylko tam, gdzie brama sama podstawia nazwę modelu (model domyślny z ustawień
    /// i z listy pytającego): równa; klucz bez tagu równy nazwie bez tagu (<c>bielik</c> = <c>bielik:latest</c>, <c>bielik:11b</c>);
    /// albo tag nazwy zaczyna się od tagu klucza i myślnika (<c>qwen3.5:9b</c> = <c>qwen3.5:9b-q4_K_M</c>). Nazwę wpisaną wprost
    /// w zapytaniu porównuje <see cref="Exact"/>.
    /// </summary>
    public static bool Same(string? name, string? key)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        name = name.Trim();
        key = key.Trim();
        if (Exact(name, key))
        {
            return true;
        }

        if (!key.Contains(':'))
        {
            return string.Equals(name.Split(':')[0], key, StringComparison.OrdinalIgnoreCase);
        }

        return name.StartsWith(key + "-", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Ścisłe dopasowanie nazw modeli — dla nazwy wpisanej wprost w zapytaniu (Ollama dostaje ją bez zmian): równe bez względu
    /// na wielkość liter albo różne tylko o tag <c>:latest</c> (<c>bielik</c> = <c>bielik:latest</c>). <c>qwen3.5:9b</c> to nie
    /// <c>qwen3.5:9b-q4_K_M</c>.
    /// </summary>
    public static bool Exact(string? name, string? other)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(other))
        {
            return false;
        }

        name = name.Trim();
        other = other.Trim();
        return string.Equals(name, other, StringComparison.OrdinalIgnoreCase)
            || string.Equals(name, other + ":latest", StringComparison.OrdinalIgnoreCase)
            || string.Equals(name + ":latest", other, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Koduje listę modeli do nagłówka <see cref="PreferredHeader"/>.</summary>
    public static string EncodeList(IEnumerable<string> models)
        => Uri.EscapeDataString(string.Join(",", (models ?? []).Where(m => !string.IsNullOrWhiteSpace(m)).Select(m => m.Trim()).Take(8)));

    /// <summary>Czyta listę modeli z nagłówka <see cref="PreferredHeader"/> (najwyżej 8 nazw).</summary>
    public static IReadOnlyList<string> DecodeList(string? header)
    {
        if (string.IsNullOrWhiteSpace(header) || header.Length > 2000)
        {
            return [];
        }

        string text;
        try
        {
            text = Uri.UnescapeDataString(header.Trim());
        }
        catch (UriFormatException)
        {
            return [];
        }

        return text.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(m => m.Length <= 120 && !m.Any(char.IsControl)).Take(8).ToList();
    }
}

/// <summary>Model zainstalowany w Ollamie komputera (nazwa i rozmiar pliku).</summary>
internal sealed record InstalledModel(string Name, long Size);

/// <summary>Zapytanie do rozdzielenia: model (albo domyślny), kontekst i modele, które pytający woli.</summary>
internal sealed record RouteRequest(string? Model, int? Context, IReadOnlyList<string> Preferred)
{
    public bool IsDefault => GatewayModels.IsDefault(Model);
}

/// <summary>Stan komputera, na którym można liczyć, w chwili wyboru.</summary>
internal sealed class MachineState
{
    public string Name { get; init; } = "";

    /// <summary>Adres bramy; null = ten komputer.</summary>
    public string? Url { get; init; }

    public bool IsLocal => Url is null;

    /// <summary>Odpowiada i przyjmuje zapytania (inny komputer: udostępnia i przyjął hasło gościa).</summary>
    public bool Available { get; init; }

    public string? Problem { get; init; }

    public int Running { get; init; }

    public int Waiting { get; init; }

    public int Slots { get; init; } = 1;

    /// <summary>Od ilu sekund liczy najstarsze z liczonych zapytań (0 = nic nie liczy).</summary>
    public int BusySeconds { get; init; }

    public double? VramGb { get; init; }

    /// <summary>Kontekst tego komputera: największy dla innych i stały dla modelu domyślnego (0 = nieznany).</summary>
    public int MaxContext { get; init; }

    public string? DefaultModel { get; init; }

    /// <summary>Modele dozwolone dla innych komputerów; null = wszystkie zainstalowane.</summary>
    public IReadOnlyList<string>? Allowed { get; init; }

    /// <summary>Modele zainstalowane; null = nie udało się sprawdzić.</summary>
    public IReadOnlyList<InstalledModel>? Installed { get; init; }

    /// <summary>Modele w pamięci karty.</summary>
    public IReadOnlyList<string> Loaded { get; init; } = [];

    /// <summary>Ile zapytań ta brama właśnie tam wysłała (stan z sieci bywa sprzed 2 s).</summary>
    public int InFlight { get; init; }

    public int Load => Math.Max(Running + Waiting, InFlight);

    public bool IsFree => Load < Math.Max(1, Slots);
}

/// <summary>
/// Wybór komputera dla zapytania z tego PC (zasada użytkownika z 2026-11-26): nie przerywać tego, co liczy, i nie czekać na
/// zajęty komputer, tylko poszukać wolnego, który zapytanie obsłuży (ma model, mieści go w karcie, przyjmuje taki kontekst).
/// Komputer główny ma pierwszeństwo; krótkie zajęcie (poniżej <see cref="GatewayOptions.BusyAfterSeconds"/>) przeczekuje się,
/// gdy wolny komputer musiałby dopiero wczytać model.
/// </summary>
internal sealed class ComputeRouter
{
    /// <summary>Największa odpowiedź innego komputera przy sprawdzaniu stanu (opis bramy, lista modeli): 1 MB, większa = brak odpowiedzi.</summary>
    internal const int MaxProbeBytes = 1024 * 1024;

    /// <summary>Kontekst do szacunku pamięci, gdy zapytanie z modelem wprost nie podaje <c>num_ctx</c> (domyślny kontekst Ollamy).</summary>
    internal const int AssumedContext = 4096;

    private static readonly TimeSpan InfoLifetime = TimeSpan.FromSeconds(2);
    private static readonly TimeSpan FailureLifetime = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TagsLifetime = TimeSpan.FromSeconds(120);
    private static readonly TimeSpan TagsRetry = TimeSpan.FromSeconds(10);

    /// <summary>
    /// Jak długo komputer, który odrzucił hasło gościa, jest pomijany bez pytania go ponownie. 5 minut: jedno sprawdzenie to jedno
    /// złe hasło, a tamta brama po 5 złych w 10 minut robi przerwę — rzadsze próby nigdy jej nie wywołają.
    /// </summary>
    internal static readonly TimeSpan RejectedLifetime = TimeSpan.FromMinutes(5);

    private static readonly Regex GpuGb = new(@"(\d{1,6}(?:[.,]\d{1,3})?)\s*GB", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));

    private readonly HttpClient _http;
    private readonly Func<DateTime> _now;
    private readonly ConcurrentDictionary<string, Entry> _remote = new(StringComparer.OrdinalIgnoreCase);

    public ComputeRouter(HttpClient remoteHttp, Func<DateTime>? clock = null)
    {
        _http = remoteHttp;
        _now = clock ?? (() => DateTime.UtcNow);
    }

    /// <summary>Zapytanie poszło do komputera (do <see cref="Leave"/> liczy się do jego obciążenia).</summary>
    public void Enter(string url) => Interlocked.Increment(ref _remote.GetOrAdd(url, _ => new Entry()).InFlight);

    /// <summary>Zapytanie do komputera się skończyło; następny wybór sprawdza jego stan od nowa.</summary>
    public void Leave(string url)
    {
        var entry = _remote.GetOrAdd(url, _ => new Entry());
        Interlocked.Decrement(ref entry.InFlight);
        lock (entry)
        {
            if (!entry.Rejected)
            {
                entry.ValidUntil = DateTime.MinValue;
            }
        }
    }

    /// <summary>Zapomina stan innych komputerów (także odrzucone hasło) — po zmianie ustawień albo hasła następny wybór pyta od nowa.</summary>
    public void Forget()
    {
        foreach (var entry in _remote.Values)
        {
            lock (entry)
            {
                entry.ValidUntil = DateTime.MinValue;
                entry.Rejected = false;
                entry.TagsAt = DateTime.MinValue;
            }
        }
    }

    /// <summary>
    /// Stan innego komputera: <c>/lokalneai/info</c> (ważny 2 s) i lista modeli <c>/api/tags</c> (ważna 2 min). Jedno sprawdzanie
    /// komputera naraz — kolejne zapytania czekają na jego wynik. Nie rzuca przy złym adresie ani braku odpowiedzi (komputer
    /// niedostępny z opisem w <see cref="MachineState.Problem"/>); rzuca tylko <see cref="OperationCanceledException"/> pytającego.
    /// </summary>
    public Task<MachineState> RemoteAsync(ComputeTarget target, CancellationToken cancellationToken)
    {
        var url = (target.Url ?? "").Trim().TrimEnd('/');
        var entry = _remote.GetOrAdd(url, _ => new Entry());
        Task<MachineState> probe;
        lock (entry)
        {
            if (entry.State is { } state && _now() < entry.ValidUntil)
            {
                return Task.FromResult(WithInFlight(entry, state));
            }

            if (entry.Probe is null)
            {
                // Wynik bywa gotowy od razu (wtedy ProbeAsync już wyzerował pole) — pamiętamy tylko trwające sprawdzanie.
                var started = ProbeAsync(entry, target, url);
                entry.Probe = started.IsCompleted ? null : started;
                probe = started;
            }
            else
            {
                probe = entry.Probe;
            }
        }

        return probe.IsCompleted ? probe : probe.WaitAsync(cancellationToken);
    }

    /// <summary>Jedno sprawdzenie komputera; wynik zapisuje we wpisie. Nie zależy od zapytania, które je zaczęło (własne limity czasu).</summary>
    private async Task<MachineState> ProbeAsync(Entry entry, ComputeTarget target, string url)
    {
        MachineState state;
        var lifetime = FailureLifetime;
        var rejected = false;
        try
        {
            if (!TryTargetUri(url, out var uri))
            {
                state = Unavailable(target.Name ?? url, url, "niepoprawny adres (inne komputery tylko przez https://)", entry.Installed);
            }
            else
            {
                (state, rejected) = await ReadStateAsync(entry, target.Name ?? uri.Host, url).ConfigureAwait(false);
                lifetime = rejected ? RejectedLifetime : state.Available ? InfoLifetime : FailureLifetime;
            }
        }
        catch (Exception e) when (e is HttpRequestException or IOException or OperationCanceledException or InvalidOperationException
            or UriFormatException or ArgumentException or JsonException or NotSupportedException)
        {
            state = Unavailable(target.Name ?? url, url, e is OperationCanceledException ? "nie odpowiada" : e.Message, entry.Installed);
        }

        lock (entry)
        {
            entry.State = state;
            entry.Rejected = rejected;
            entry.ValidUntil = _now() + lifetime;
            entry.Probe = null;
            return WithInFlight(entry, state);
        }
    }

    private async Task<(MachineState State, bool Rejected)> ReadStateAsync(Entry entry, string name, string url)
    {
        PeerInfo? info;
        using (var limit = new CancellationTokenSource(TimeSpan.FromMilliseconds(900)))
        {
            var (status, body) = await GetLimitedAsync(_http, url + "/lokalneai/info", limit.Token).ConfigureAwait(false);
            info = (int)status is >= 200 and < 300 && body is not null ? PeerInfo.Parse(body) : null;
        }

        if (info is null)
        {
            return (Unavailable(name, url, "nie odpowiada jak brama LokalneAI", entry.Installed), false);
        }

        name = info.Computer;
        if (!info.Sharing)
        {
            return (Unavailable(name, url, "nie udostępnia modelu", entry.Installed), false);
        }

        var now = _now();
        if (now - entry.TagsAt > (entry.Installed is null ? TagsRetry : TagsLifetime))
        {
            var (models, rejected) = await ReadTagsCoreAsync(_http, url, TimeSpan.FromSeconds(3), CancellationToken.None).ConfigureAwait(false);
            entry.TagsAt = now;
            if (rejected)
            {
                // Bez hasła gościa tamten komputer nic nie policzy — nie wysyłamy mu zapytań i przez chwilę nie pytamy ponownie.
                entry.Installed = null;
                return (Unavailable(name, url, "hasło gościa odrzucone (Ustawienia → Menedżer poświadczeń, typ „Amadeusz”)", null), true);
            }

            entry.Installed = models ?? entry.Installed;
        }

        return (new MachineState
        {
            Name = name,
            Url = url,
            Available = true,
            Running = info.Running,
            Waiting = info.Waiting,
            Slots = Math.Max(1, info.Slots),
            BusySeconds = info.BusySeconds,
            VramGb = info.VramGb ?? ParseGpuGb(info.Gpu),
            MaxContext = info.MaxContext,
            DefaultModel = string.IsNullOrWhiteSpace(info.DefaultModel) ? null : info.DefaultModel,
            Allowed = info.Models is { Count: > 0 } allowed ? allowed : null,
            Installed = entry.Installed,
            Loaded = info.Loaded ?? [],
        }, false);
    }

    private static MachineState Unavailable(string name, string url, string problem, IReadOnlyList<InstalledModel>? installed)
        => new() { Name = name, Url = url, Available = false, Problem = problem, Installed = installed };

    private static MachineState WithInFlight(Entry entry, MachineState s)
    {
        var inFlight = Math.Max(0, Volatile.Read(ref entry.InFlight));
        return inFlight == s.InFlight ? s : new MachineState
        {
            Name = s.Name, Url = s.Url, Available = s.Available, Problem = s.Problem, Running = s.Running, Waiting = s.Waiting, Slots = s.Slots,
            BusySeconds = s.BusySeconds, VramGb = s.VramGb, MaxContext = s.MaxContext, DefaultModel = s.DefaultModel, Allowed = s.Allowed,
            Installed = s.Installed, Loaded = s.Loaded, InFlight = inFlight,
        };
    }

    /// <summary>
    /// Czy pod ten adres brama może wysłać zapytanie z tego PC: pełny adres z hostem, <c>https://</c>, a <c>http://</c> tylko dla
    /// 127.0.0.1 i localhost (inne komputery wyłącznie szyfrowanym połączeniem).
    /// </summary>
    internal static bool TryTargetUri(string? url, out Uri uri)
    {
        if (Uri.TryCreate((url ?? "").Trim(), UriKind.Absolute, out var parsed) && parsed.Host.Length > 0
            && (parsed.Scheme == Uri.UriSchemeHttps || (parsed.Scheme == Uri.UriSchemeHttp && parsed.IsLoopback)))
        {
            uri = parsed;
            return true;
        }

        uri = null!;
        return false;
    }

    /// <summary>
    /// <c>GET</c> z ograniczeniem rozmiaru odpowiedzi do <see cref="MaxProbeBytes"/>: większa odpowiedź (zepsuty albo wrogi komputer)
    /// daje treść null, zamiast zająć pamięć tego PC.
    /// </summary>
    internal static async Task<(HttpStatusCode Status, string? Body)> GetLimitedAsync(HttpClient http, string url, CancellationToken cancellationToken)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, url);
        using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
        return (response.StatusCode, await ReadLimitedAsync(response, MaxProbeBytes, cancellationToken).ConfigureAwait(false));
    }

    /// <summary>Treść odpowiedzi jako tekst UTF-8; null, gdy dłuższa niż <paramref name="maxBytes"/>.</summary>
    internal static async Task<string?> ReadLimitedAsync(HttpResponseMessage response, int maxBytes, CancellationToken cancellationToken)
    {
        if (response.Content.Headers.ContentLength > maxBytes)
        {
            return null;
        }

        await using var stream = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
        using var buffer = new MemoryStream();
        var chunk = new byte[16 * 1024];
        int read;
        while ((read = await stream.ReadAsync(chunk, cancellationToken).ConfigureAwait(false)) > 0)
        {
            if (buffer.Length + read > maxBytes)
            {
                return null;
            }

            buffer.Write(chunk, 0, read);
        }

        return Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }

    /// <summary>Lista modeli Ollamy (<c>GET /api/tags</c>): nazwy i rozmiary; null, gdy się nie udało.</summary>
    internal static async Task<IReadOnlyList<InstalledModel>?> ReadTagsAsync(HttpClient http, string baseUrl, TimeSpan timeout, CancellationToken cancellationToken)
        => (await ReadTagsCoreAsync(http, baseUrl, timeout, cancellationToken).ConfigureAwait(false)).Models;

    /// <summary>Jak <see cref="ReadTagsAsync"/>, a <c>Rejected</c> mówi, że komputer odrzucił hasło gościa (401) albo ma przerwę po złych hasłach (429).</summary>
    internal static async Task<(IReadOnlyList<InstalledModel>? Models, bool Rejected)> ReadTagsCoreAsync(
        HttpClient http, string baseUrl, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout);
            var (status, body) = await GetLimitedAsync(http, baseUrl.TrimEnd('/') + "/api/tags", limit.Token).ConfigureAwait(false);
            if (status is HttpStatusCode.Unauthorized or HttpStatusCode.TooManyRequests)
            {
                return (null, true);
            }

            if ((int)status is < 200 or >= 300 || body is null)
            {
                return (null, false);
            }

            using var document = JsonDocument.Parse(body);
            return (ReadModels(document.RootElement, withSize: true).Select(m => new InstalledModel(m.Name, m.Size)).ToList(), false);
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or InvalidOperationException or UriFormatException
            || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return (null, false);
        }
    }

    /// <summary>Modele w pamięci karty (<c>GET /api/ps</c>); null, gdy się nie udało.</summary>
    internal static async Task<IReadOnlyList<string>?> ReadLoadedAsync(HttpClient http, string baseUrl, TimeSpan timeout, CancellationToken cancellationToken)
    {
        try
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            limit.CancelAfter(timeout);
            var (status, body) = await GetLimitedAsync(http, baseUrl.TrimEnd('/') + "/api/ps", limit.Token).ConfigureAwait(false);
            if ((int)status is < 200 or >= 300 || body is null)
            {
                return null;
            }

            using var document = JsonDocument.Parse(body);
            return ReadModels(document.RootElement, withSize: false).Select(m => m.Name).ToList();
        }
        catch (Exception e) when (e is HttpRequestException or IOException or JsonException or InvalidOperationException or UriFormatException
            || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
        {
            return null;
        }
    }

    private static IEnumerable<(string Name, long Size)> ReadModels(JsonElement root, bool withSize)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("models", out var models) || models.ValueKind != JsonValueKind.Array)
        {
            yield break;
        }

        var count = 0;
        foreach (var model in models.EnumerateArray())
        {
            if (model.ValueKind == JsonValueKind.Object && model.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String
                && name.GetString() is { Length: > 0 and <= 200 } text)
            {
                if (++count > 2000)
                {
                    yield break;
                }

                var size = withSize && model.TryGetProperty("size", out var s) && s.ValueKind == JsonValueKind.Number && s.TryGetInt64(out var bytes) ? Math.Max(0, bytes) : 0;
                yield return (text, size);
            }
        }
    }

    /// <summary>Pamięć karty w GB z opisu „NVIDIA GeForce RTX 4060 (8 GB)”; null, gdy opis jej nie podaje.</summary>
    internal static double? ParseGpuGb(string? gpu)
    {
        // Opis bywa od innego komputera: czytamy najwyżej 200 znaków, a wzorzec ma limit czasu.
        var text = gpu is { Length: > 200 } ? gpu[..200] : gpu ?? "";
        try
        {
            var match = GpuGb.Match(text);
            return match.Success && double.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var gb) && gb > 0 ? gb : null;
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }
    }

    /// <summary>Szacunek pamięci karty dla modelu z kontekstem (jak <c>ModelChooser.EstimateGb</c> w oknie): plik +10%, 0,08 GB na 1000 tokenów, 0,4 GB stałe.</summary>
    internal static double EstimateGb(long size, int context)
        => size / (1024.0 * 1024 * 1024) * 1.1 + Math.Max(0, context) / 1024.0 * 0.08 + 0.4;

    /// <summary>Model do wstawiania tekstu w wektory (nie odpowiada na pytania) — po nazwie, np. <c>nomic-embed-text</c>, <c>bge-m3</c> nie.</summary>
    internal static bool IsEmbedding(string? name) => (name ?? "").Contains("embed", StringComparison.OrdinalIgnoreCase);

    /// <summary>Nazwa z Ollamy modelu domyślnego komputera (<c>qwen3.5:9b</c> → <c>qwen3.5:9b-q4_K_M</c>); null, gdy nie ustawiony, nie zainstalowany albo lista nieznana.</summary>
    internal static string? DefaultName(MachineState machine)
        => string.IsNullOrWhiteSpace(machine.DefaultModel) ? null
            : machine.Installed?.Select(m => m.Name).FirstOrDefault(n => GatewayModels.Same(n, machine.DefaultModel) && !GatewayServer.IsOllamaCloudModel(n));

    /// <summary>
    /// Nazwy modeli, które komputer policzy pytającemu: zainstalowane (bez modeli liczonych w chmurze Ollamy), a dla innego
    /// komputera tylko dozwolone i jego model domyślny. Null = nie wiadomo.
    /// </summary>
    internal static IReadOnlyList<string>? Offered(MachineState machine)
    {
        if (machine.Installed is { } installed)
        {
            var defaultName = DefaultName(machine);
            return installed.Select(m => m.Name)
                .Where(n => !GatewayServer.IsOllamaCloudModel(n))
                .Where(n => machine.IsLocal || machine.Allowed is null || machine.Allowed.Any(a => GatewayModels.Exact(n, a)) || string.Equals(n, defaultName, StringComparison.OrdinalIgnoreCase))
                .ToList();
        }

        return machine.IsLocal ? null : machine.Allowed?.Where(n => !GatewayServer.IsOllamaCloudModel(n)).ToList();
    }

    /// <summary>
    /// Model, który komputer policzy jako „domyślny”: ustawiony na nim model domyślny; bez niego pierwszy z modeli, które woli
    /// pytający (lista z umiejętności), jaki tam jest; bez nich model już wczytany do karty (nie model do wektorów). Tu nazwy
    /// dopasowuje się luźno (<see cref="GatewayModels.Same"/>), bo brama wstawia do zapytania nazwę z Ollamy. Modelu liczonego
    /// w chmurze Ollamy nie wybiera nigdy. Null = nie ma czym liczyć.
    /// </summary>
    internal static string? ResolveDefault(MachineState machine, IReadOnlyList<string> preferred)
    {
        var offered = Offered(machine);
        if (!string.IsNullOrWhiteSpace(machine.DefaultModel))
        {
            if (GatewayServer.IsOllamaCloudModel(machine.DefaultModel))
            {
                return null;
            }

            // Nazwa z Ollamy, gdy lista modeli jest znana („qwen3.5:9b” → „qwen3.5:9b-q4_K_M”); nieznana lista = nazwa z ustawień.
            return offered?.FirstOrDefault(n => GatewayModels.Same(n, machine.DefaultModel)) ?? (machine.Installed is null ? machine.DefaultModel : null);
        }

        if (offered is null)
        {
            return null;
        }

        foreach (var key in preferred ?? [])
        {
            if (offered.FirstOrDefault(n => GatewayModels.Same(n, key)) is { } found)
            {
                return found;
            }
        }

        foreach (var loaded in machine.Loaded)
        {
            if (!IsEmbedding(loaded) && offered.FirstOrDefault(n => GatewayModels.Exact(n, loaded)) is { } found)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>
    /// Czy komputer obsłuży zapytanie: odpowiada, przyjmuje taki kontekst i ma model. Model wpisany wprost musi mieć tam dokładnie
    /// tę nazwę (<see cref="GatewayModels.Exact"/>) — Ollama dostaje ją bez zmian. Z <paramref name="checkMemory"/> (komputery inne
    /// niż główny) także: model z kontekstem mieści się w karcie z zapasem 40% (część może liczyć procesor); zapytanie bez
    /// <c>num_ctx</c> liczy się z <see cref="AssumedContext"/>. Z <paramref name="main"/> (komputer główny) nieznana lista modeli nie
    /// jest odmową dla modelu wpisanego wprost — główny dostaje zapytanie i sam odpowie błędem, jeśli modelu nie ma.
    /// </summary>
    internal static bool CanServe(MachineState machine, RouteRequest request, bool checkMemory, bool main = false)
    {
        if (!machine.Available)
        {
            return false;
        }

        if (request.Context is int context && machine.MaxContext > 0 && context > machine.MaxContext && (!machine.IsLocal || request.IsDefault))
        {
            return false;
        }

        var offered = Offered(machine);
        if (offered is null && main && !request.IsDefault)
        {
            return true;
        }

        var model = request.IsDefault ? ResolveDefault(machine, request.Preferred) : offered?.FirstOrDefault(n => GatewayModels.Exact(n, request.Model));
        if (model is null)
        {
            return false;
        }

        if (checkMemory && machine.VramGb is double vram && machine.Installed?.FirstOrDefault(m => GatewayModels.Exact(m.Name, model)) is { Size: > 0 } installed)
        {
            var wanted = request.IsDefault && machine.MaxContext > 0 ? machine.MaxContext : request.Context ?? AssumedContext;
            return EstimateGb(installed.Size, wanted) <= vram * 1.4;
        }

        return true;
    }

    /// <summary>Czy komputer ma już w pamięci karty model, którym policzy to zapytanie (dokładnie ta nazwa).</summary>
    internal static bool HasLoaded(MachineState machine, RouteRequest request)
    {
        var model = request.IsDefault ? ResolveDefault(machine, request.Preferred) : request.Model;
        return model is not null && machine.Loaded.Any(l => GatewayModels.Exact(l, model));
    }

    /// <summary>
    /// Wybiera komputer. <paramref name="candidates"/>: pierwszy to komputer główny, dalej pozostałe zaznaczone, w kolejności listy.
    /// 1) główny, gdy wolny; 2) inny wolny z wczytanym modelem; 3) główny, gdy zajęty krótko (poniżej <paramref name="busyAfterSeconds"/>
    /// i nikt nie czeka) — krócej niż wczytanie modelu gdzie indziej; 4) inny wolny; 5) najkrótsza kolejka; 6) nikt nie obsłuży — główny
    /// (odpowie własnym błędem).
    /// </summary>
    internal static MachineState Pick(IReadOnlyList<MachineState> candidates, RouteRequest request, int busyAfterSeconds)
    {
        var main = candidates[0];
        var mainCan = CanServe(main, request, checkMemory: false, main: true);
        if (mainCan && main.IsFree)
        {
            return main;
        }

        var others = candidates.Skip(1).Where(m => CanServe(m, request, checkMemory: true)).ToList();
        var free = others.Where(m => m.IsFree).ToList();
        if (free.FirstOrDefault(m => HasLoaded(m, request)) is { } warm)
        {
            return warm;
        }

        if (mainCan && main.Waiting == 0 && main.BusySeconds < busyAfterSeconds && main.Load <= Math.Max(1, main.Slots))
        {
            return main;
        }

        if (free.Count > 0)
        {
            return free[0];
        }

        var able = (mainCan ? new[] { main } : []).Concat(others).ToList();
        return able.Count == 0 ? main : able.OrderBy(m => m.Load - Math.Max(1, m.Slots)).First();
    }

    private sealed class Entry
    {
        public MachineState? State;
        public DateTime ValidUntil = DateTime.MinValue;
        public bool Rejected;
        public IReadOnlyList<InstalledModel>? Installed;
        public DateTime TagsAt = DateTime.MinValue;
        public Task<MachineState>? Probe;
        public int InFlight;
    }
}
