using LokalneAI.Core.Ollama;

namespace LokalneAI.Core.Tests;

/// <summary>Sprawdzanie nowych wersji Ollamy: numery wersji i odpowiedź GitHuba (bez sieci).</summary>
public sealed class OllamaReleasesTests
{
    [Theory]
    [InlineData("v0.40.18", "0.40.18")]
    [InlineData("0.40.16", "0.40.16")]
    [InlineData("v0.41.0-rc2", "0.41.0")]
    [InlineData("ollama version is 0.40.16", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Wersja_BezPrzedrostkaIDopisku(string? tag, string? expected)
        => Assert.Equal(expected, OllamaReleases.Normalize(tag));

    [Theory]
    [InlineData("0.40.18", "0.40.16", true)]
    [InlineData("v0.41.0", "0.40.18", true)]
    [InlineData("0.40.9", "0.40.16", false)] // liczbowo, nie jak tekst
    [InlineData("0.40.16", "0.40.16", false)]
    [InlineData("?", "0.40.16", false)]
    public void Wersja_NowszaLiczbowo(string candidate, string current, bool expected)
        => Assert.Equal(expected, OllamaReleases.IsNewer(candidate, current));

    [Fact]
    public void Github_WydanieZWersjaIStrona_WstepnePominiete()
    {
        var release = OllamaReleases.Parse("""{"tag_name":"v0.41.0","html_url":"https://github.com/ollama/ollama/releases/tag/v0.41.0","prerelease":false,"draft":false}""");
        Assert.Equal(new OllamaRelease("0.41.0", "https://github.com/ollama/ollama/releases/tag/v0.41.0"), release);
        Assert.Null(OllamaReleases.Parse("""{"tag_name":"v0.42.0-rc1","prerelease":true}"""));
        Assert.Null(OllamaReleases.Parse("""{"message":"API rate limit exceeded"}"""));
        Assert.Null(OllamaReleases.Parse("nie json"));
        Assert.NotNull(OllamaReleases.Normalize(OllamaReleases.TestedVersion));
    }
}
