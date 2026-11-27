using System.Globalization;
using System.Text.RegularExpressions;
using LokalneAI.Core.Ollama;

namespace LokalneAI.Core;

/// <summary>
/// Inny komputer z listy Ustawienia → Gdzie liczyć: adres jego bramy (nazwa albo IP, port tylko gdy inny niż 11435).
/// Zaznaczone (<see cref="Enabled"/>) liczą zapytania zamiast zajętego komputera głównego i dla podagentów zakładki Code —
/// ale tylko potwierdzone (<see cref="ConfirmedFingerprint"/>, decyzja z 2026-11-27). „Ten komputer” nie jest wpisem — to
/// przełącznik <see cref="Storage.AppSettings.AgentsUseThisComputer"/>; komputer główny wskazuje <see cref="Storage.AppSettings.ComputeOn"/>.
/// </summary>
public sealed class AgentMachineSetting
{
    /// <summary>Adres, jak w „Gdzie liczyć”: <c>PC-ODS12</c>, <c>10.0.0.50</c> albo <c>10.0.0.50:12000</c>.</summary>
    public string Address { get; set; } = "";

    /// <summary>Nazwa komputera z jego odpowiedzi (<c>/lokalneai/info</c>); null, dopóki nie sprawdzono. Sam ją podaje — to opis, nie dowód.</summary>
    public string? Name { get; set; }

    /// <summary>
    /// Pole wyboru w wierszu: wolno na nim liczyć. Odznaczony zostaje na liście, ale nic do niego nie idzie. Nowy wiersz jest
    /// odznaczony, a niepotwierdzonego nie da się zaznaczyć (<see cref="Storage.AppSettings.Normalize"/> odznacza go).
    /// </summary>
    public bool Enabled { get; set; }

    /// <summary>
    /// Odcisk SHA-256 certyfikatu bramy tego komputera, który użytkownik potwierdził — porównał pełny odcisk z Ustawieniami →
    /// Udostępnianie tamtego komputera i kliknął „Tak”. Null = niepotwierdzony: nie liczy (ani jako zapasowy, ani dla podagentów),
    /// a program nie wysyła mu zapytań ani hasła gościa. Zmiana certyfikatu tamtego komputera kasuje potwierdzenie.
    /// </summary>
    public string? ConfirmedFingerprint { get; set; }

    /// <summary>Komputer potwierdzony (jest <see cref="ConfirmedFingerprint"/>).</summary>
    [System.Text.Json.Serialization.JsonIgnore]
    public bool IsConfirmed => !string.IsNullOrWhiteSpace(ConfirmedFingerprint);

    /// <summary>
    /// Klucz odcisku certyfikatu dla adresu z listy — ten sam co <c>GatewayTrust.Key</c> po <c>GatewayServer.NormalizeUrl</c>:
    /// <c>host:port</c> małymi literami, port 11435, gdy nie podany (<c>PC-ODS12</c> → <c>pc-ods12:11435</c>). Null = niepoprawny adres.
    /// </summary>
    public static string? PinKey(string? address)
    {
        var value = (address ?? "").Trim().TrimEnd('/');
        if (value.Length == 0)
        {
            return null;
        }

        if (!value.Contains("://", StringComparison.Ordinal))
        {
            value = "https://" + value;
        }

        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || uri.Host.Length == 0 || uri.AbsolutePath.Length > 1)
        {
            return null;
        }

        var scheme = uri.Scheme == Uri.UriSchemeHttp && uri.IsLoopback ? Uri.UriSchemeHttp : Uri.UriSchemeHttps;
        var explicitPort = !uri.IsDefaultPort || value.EndsWith(":" + uri.Port.ToString(CultureInfo.InvariantCulture), StringComparison.Ordinal);
        var port = explicitPort ? uri.Port : Storage.AppSettings.DefaultGatewayPort;
        return Uri.TryCreate(scheme + "://" + uri.Host + ":" + port.ToString(CultureInfo.InvariantCulture), UriKind.Absolute, out var normalized)
            ? normalized.Authority.ToLowerInvariant()
            : null;
    }
}

/// <summary>
/// Dobór modelu podagenta do karty danego komputera: z listy modeli tego komputera (<c>GET /api/tags</c>), tego, co już
/// siedzi w pamięci (<c>GET /api/ps</c>), i pamięci karty. Czysta logika, bez sieci — do testów.
/// </summary>
public static class ModelChooser
{
    private static readonly Regex GpuMemory = new(@"(\d+(?:[.,]\d+)?)\s*GB", RegexOptions.IgnoreCase | RegexOptions.Compiled);

    /// <summary>Pamięć karty w GB z opisu „NVIDIA GeForce RTX 4060 (8 GB)” albo „RTX 4090, 24 GB”; null, gdy opis jej nie podaje.</summary>
    public static double? ParseGpuGb(string? gpuDescription)
    {
        if (string.IsNullOrWhiteSpace(gpuDescription))
        {
            return null;
        }

        var match = GpuMemory.Match(gpuDescription);
        return match.Success && double.TryParse(match.Groups[1].Value.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out var gb) && gb > 0
            ? gb
            : null;
    }

    /// <summary>
    /// Szacunek pamięci karty, jakiej model potrzebuje z kontekstem: plik modelu z 10% zapasu, pamięć podręczna kontekstu
    /// (ok. 0,08 GB na 1 000 tokenów) i stały narzut. Zgrubnie — do wyboru modelu, nie do rozliczeń.
    /// </summary>
    public static double EstimateGb(LocalModel model, int contextLength)
        => model.Size / (1024.0 * 1024 * 1024) * 1.1 + Math.Max(0, contextLength) / 1024.0 * 0.08 + 0.4;

    /// <summary>
    /// Model do rozmowy (nie embeddingi, nie chmura Ollamy): po możliwościach z <c>/api/tags</c>, gdy serwer je podaje,
    /// inaczej po nazwie.
    /// </summary>
    public static bool IsChatModel(LocalModel model)
    {
        var name = (model.Name ?? "").Trim().ToLowerInvariant();
        if (name.Length == 0 || name.Contains("embed", StringComparison.Ordinal) || name.EndsWith(":cloud", StringComparison.Ordinal) || name.EndsWith("-cloud", StringComparison.Ordinal))
        {
            return false;
        }

        if (model.Capabilities is { Count: > 0 } capabilities)
        {
            return capabilities.Any(c => string.Equals(c, "completion", StringComparison.OrdinalIgnoreCase))
                && !capabilities.Any(c => string.Equals(c, "embedding", StringComparison.OrdinalIgnoreCase));
        }

        return true;
    }

    /// <summary>
    /// Wybiera model podagenta. Kolejność: pierwszy z <paramref name="preferred"/> (klucze jak w ustawieniach: nazwa z Ollamy),
    /// który jest na tym komputerze i mieści się w karcie z zapasem 40% (model wybrany przez użytkownika może częściowo liczyć
    /// procesor — tak pracuje Bielik 11B na 8 GB); potem największy model już załadowany do pamięci (<paramref name="running"/>)
    /// z zapasem 10%; potem największy, który mieści się w całości; gdy nic się nie mieści — najmniejszy. Null = brak modeli do rozmowy.
    /// </summary>
    public static LocalModel? Choose(IReadOnlyList<LocalModel> models, IReadOnlyList<RunningModel>? running, double? vramGb, int contextLength, IEnumerable<string>? preferred)
    {
        var candidates = (models ?? []).Where(IsChatModel).ToList();
        if (candidates.Count == 0)
        {
            return null;
        }

        bool Fits(LocalModel m, double tolerance = 1.0) => vramGb is null || EstimateGb(m, contextLength) <= vramGb.Value * tolerance;
        foreach (var key in preferred ?? [])
        {
            var wanted = candidates.FirstOrDefault(c => SameModel(c.Name, key));
            if (wanted is not null && Fits(wanted, 1.4))
            {
                return wanted;
            }
        }

        var loaded = (running ?? []).Select(r => r.Name).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var inMemory = candidates.Where(c => loaded.Contains(c.Name) && Fits(c, 1.1)).OrderByDescending(c => c.Size).FirstOrDefault();
        if (inMemory is not null)
        {
            return inMemory;
        }

        return candidates.Where(c => Fits(c)).OrderByDescending(c => c.Size).FirstOrDefault()
            ?? candidates.OrderBy(c => c.Size).First();
    }

    /// <summary>
    /// Czy nazwa modelu z Ollamy odpowiada kluczowi: równa, klucz bez tagu równy nazwie bez tagu (<c>bielik</c> = <c>bielik:latest</c>)
    /// albo tag nazwy zaczyna się od tagu klucza i myślnika (<c>qwen3.5:9b</c> = <c>qwen3.5:9b-q4_K_M</c>).
    /// </summary>
    public static bool SameModel(string? name, string? key)
    {
        if (string.IsNullOrWhiteSpace(name) || string.IsNullOrWhiteSpace(key))
        {
            return false;
        }

        name = name.Trim();
        key = key.Trim();
        if (key.Contains('|'))
        {
            return false; // klucz modelu w chmurze („dostawca|id”) — podagent liczy tylko lokalnie
        }

        if (string.Equals(name, key, StringComparison.OrdinalIgnoreCase) || string.Equals(name, key + ":latest", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!key.Contains(':'))
        {
            return string.Equals(name.Split(':')[0], key, StringComparison.OrdinalIgnoreCase);
        }

        // Klucz bez kwantyzacji: „qwen3.5:9b” odpowiada „qwen3.5:9b-q4_K_M” (na komputerach biura ten sam model bywa pod oboma tagami).
        return name.StartsWith(key + "-", StringComparison.OrdinalIgnoreCase);
    }
}
