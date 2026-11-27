using System.Net.Http.Headers;
using System.Text.Json;

namespace LokalneAI.Core.Ollama;

/// <summary>Wydanie Ollamy z GitHuba: wersja (bez „v”) i strona wydania.</summary>
public sealed record OllamaRelease(string Version, string Url);

/// <summary>
/// Sprawdzanie nowych wersji Ollamy (raz dziennie z okna, <c>api.github.com/repos/ollama/ollama/releases/latest</c>).
/// Amadeusz jest sprawdzony z konkretną wersją Ollamy (<see cref="TestedVersion"/>): nowa wersja bywa inna w szczegółach
/// (szablony, myślenie modeli, liczniki tokenów), więc po aktualizacji trzeba sprawdzić Amadeusza i ewentualnie go poprawić.
/// Kopia działającego instalatora leży na serwerze biura (<c>narzedzia\kopia_ollamy.ps1</c>), nie w repozytorium.
/// </summary>
public static class OllamaReleases
{
    /// <summary>Wersja Ollamy, z którą Amadeusz był ostatnio sprawdzany (zmieniać razem z poprawkami po aktualizacji Ollamy).</summary>
    public const string TestedVersion = "0.40.16";

    /// <summary>Strona z ostatnim wydaniem (API GitHuba, bez logowania; limit 60 zapytań na godzinę z jednego adresu).</summary>
    public const string LatestUrl = "https://api.github.com/repos/ollama/ollama/releases/latest";

    /// <summary>„v0.40.18”, „0.40.18-rc1” → „0.40.18”; null, gdy to nie numer wersji.</summary>
    public static string? Normalize(string? tag)
    {
        var text = (tag ?? "").Trim();
        if (text.StartsWith("v", StringComparison.OrdinalIgnoreCase))
        {
            text = text[1..];
        }

        var end = text.IndexOfAny(['-', '+', ' ']);
        if (end >= 0)
        {
            text = text[..end];
        }

        return Version.TryParse(text, out var version) && version.Major >= 0 ? text : null;
    }

    /// <summary>Czy wersja <paramref name="candidate"/> jest nowsza niż <paramref name="current"/> (nieczytelna = nie).</summary>
    public static bool IsNewer(string? candidate, string? current)
        => Version.TryParse(Normalize(candidate), out var a) && Version.TryParse(Normalize(current), out var b) && a > b;

    /// <summary>Ostatnie wydanie Ollamy (bez wersji wstępnych) albo null, gdy GitHub nie odpowiada.</summary>
    public static async Task<OllamaRelease?> LatestAsync(HttpClient http, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        using var request = new HttpRequestMessage(HttpMethod.Get, LatestUrl);
        request.Headers.UserAgent.Add(new ProductInfoHeaderValue("Amadeusz", "1.0"));
        request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        try
        {
            using var response = await http.SendAsync(request, ct).ConfigureAwait(false);
            if (!response.IsSuccessStatusCode)
            {
                return null;
            }

            return Parse(await response.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException)
        {
            return null;
        }
    }

    /// <summary>Czyta odpowiedź <c>releases/latest</c> GitHuba; null przy wersji wstępnej albo nieczytelnej.</summary>
    public static OllamaRelease? Parse(string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || (root.TryGetProperty("prerelease", out var pre) && pre.ValueKind == JsonValueKind.True)
                || (root.TryGetProperty("draft", out var draft) && draft.ValueKind == JsonValueKind.True))
            {
                return null;
            }

            var version = Normalize(root.TryGetProperty("tag_name", out var tag) ? tag.GetString() : null);
            var url = root.TryGetProperty("html_url", out var html) ? html.GetString() : null;
            return version is null ? null : new OllamaRelease(version, url ?? "https://github.com/ollama/ollama/releases/tag/v" + version);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
