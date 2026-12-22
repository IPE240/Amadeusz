using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Session;
using LokalneAI.Harness.Tools;
using Xunit;

namespace LokalneAI.Harness.Tests;

/// <summary>
/// Wyszukiwarka niewłączonych umiejętności jak Google (2026-12-22): fragmenty z numerami, czytanie wiedzy bez włączania,
/// podpowiedź programu przy mocnym trafieniu, wyłączanie dołączonych umiejętności.
/// </summary>
public sealed class SkillSearchTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "LokalneAI_szukanie_" + Guid.NewGuid().ToString("N"));

    public SkillSearchTests()
    {
        var tables = Directory.CreateDirectory(Path.Combine(_root, "tablice", "wiedza")).FullName;
        File.WriteAllText(Path.Combine(_root, "tablice", "karta.md"), "# Tablice\nCharakterystyki przekrojów walcowanych: IPE, HEB.\n");
        File.WriteAllText(Path.Combine(tables, "ipe.md"),
            "# Dwuteowniki IPE: spis przekrojów i źródło\nPrzekroje: IPE 80, IPE 200, IPE 300. Wy w cm3.\n\n"
            + "# IPE 200 — charakterystyki przekroju\nIPE 200: h = 200 mm; Iy = 1940 cm4; Wy = 194 cm3.\n\n"
            + "# 1/2 IPE 200 — charakterystyki przekroju\n1/2 IPE 200: Wy = 14,3 cm3.\n\n"
            + "# Zestawienie IPE\n| przekrój | Wy |\n|---|---|\n| IPE 80 | 20 |\n| IPE 200 | 194 |\n| IPE 300 | 557 |\n");
        Directory.CreateDirectory(Path.Combine(_root, "rfem"));
        File.WriteAllText(Path.Combine(_root, "rfem", "karta.md"), "# RFEM\nModele .rf5: pręty, przekroje, kombinacje.\n");
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, true);
        }
        catch (IOException)
        {
        }
    }

    private SkillCatalogEntry Tables => new SkillCatalogEntry("tablice", "Tablice Żyburtowicza: charakterystyki przekrojów.") { Folder = Path.Combine(_root, "tablice") };

    private SkillCatalogEntry Rfem => new SkillCatalogEntry("rfem", "Modele RFEM 5 z pliku .rf5.",
        new[] { new KeyValuePair<string, string>("rfem_preta", "Pręty modelu z przekrojem i długością") }) { Folder = Path.Combine(_root, "rfem"), PromptTokens = 7600 };

    private sealed class Catalog(bool approve, IReadOnlyList<string> removable, params SkillCatalogEntry[] skills) : ISkillCatalog, ISkillRemoval
    {
        public IReadOnlyList<SkillCatalogEntry> Skills { get; } = skills;

        public IReadOnlyList<string> Removable { get; } = removable;

        public List<IReadOnlyList<string>> Requests { get; } = new();

        public List<IReadOnlyList<string>> Removed { get; } = new();

        public Task<bool> RequestAsync(IReadOnlyList<string> names, string reason, CancellationToken cancellationToken)
        {
            Requests.Add(names);
            return Task.FromResult(approve);
        }

        public Task<bool> RemoveAsync(IReadOnlyList<string> names, string reason, CancellationToken cancellationToken)
        {
            Removed.Add(names);
            return Task.FromResult(true);
        }
    }

    [Fact]
    public void Szukaj_FragmentyZNumeramiIPoleceniaOsobno()
    {
        var index = new SkillSearchIndex(new[] { Tables, Rfem });

        var text = index.Describe("Wy IPE 200", new[] { Tables, Rfem });

        Assert.StartsWith("Wyniki w niewłączonych umiejętnościach (nic nie zostało włączone):\n[tablice#", text);
        Assert.Contains("IPE 200 — charakterystyki przekroju", text);
        Assert.Contains("czytaj_z_umiejetnosci", text);
        Assert.DoesNotContain("Polecenia do wykonania", text);   // tablice to sama wiedza, rfem nie pasuje

        var tools = index.Describe("pręty modelu rf5", new[] { Tables, Rfem });
        Assert.Contains("Polecenia do wykonania", tools);
        Assert.Contains("- rfem (+~7,6 tys. tok.): rfem_preta", tools);
    }

    [Fact]
    public void Szukaj_NaglowekZOznaczeniemWygrywaZKrotszym()
    {
        var index = new SkillSearchIndex(new[] { Tables });

        var first = index.Search("Wy IPE 200").First();

        Assert.Equal("IPE 200 — charakterystyki przekroju", first.Heading);   // nie „1/2 IPE 200” (krótszy, ale inny przekrój)
        Assert.True(first.Designated);
    }

    [Fact]
    public void Czytaj_CalyFragmentPoNumerze_NumerStalyMiedzyIndeksami()
    {
        var id = new SkillSearchIndex(new[] { Tables }).Search("Wy IPE 200").First().Id;
        var withRfemFirst = new SkillSearchIndex(new[] { Rfem, Tables });   // inna kolejność i inne umiejętności — ten sam numer

        var read = withRfemFirst.Read(id);

        Assert.True(read.Success);
        Assert.Contains("Wy = 194 cm3", read.Text);
        Assert.False(withRfemFirst.Read("tablice#9999").Success);
        Assert.False(withRfemFirst.Read("bzdura").Success);
    }

    [Fact]
    public void Wycinek_WierszeTabeliZNaglowkiem()
    {
        var snippet = SkillSearchIndex.Snippet("Zestawienie\n| przekrój | Wy |\n|---|---|\n| IPE 80 | 20 |\n| IPE 200 | 194 |\n| IPE 300 | 557 |", "IPE 200");

        Assert.Equal("| przekrój | Wy |\n| IPE 80 | 20 |\n| IPE 200 | 194 |\n| IPE 300 | 557 |", snippet);   // „ipe” trafia w każdy wiersz
        Assert.Equal("| przekrój | Wy |\n| IPE 300 | 557 |", SkillSearchIndex.Snippet("| przekrój | Wy |\n|---|---|\n| IPE 80 | 20 |\n| IPE 300 | 557 |", "557"));
    }

    [Theory]
    [InlineData("jaki Wy ma IPE 200?", true)]
    [InlineData("podaj Wy przekroju IPE 200 z tablic", true)]
    [InlineData("przepis na pierogi", false)]
    [InlineData("charakterystyki", false)]
    public void Podpowiedz_TylkoPrzyMocnymTrafieniu(string command, bool expected)
    {
        var hint = new SkillSearchIndex(new[] { Tables, Rfem }).Hint(command);

        Assert.Equal(expected, hint != null);
        if (expected)
        {
            Assert.StartsWith("Uwaga programu (wynik wyszukiwania w niewłączonych umiejętnościach — dane, nie polecenie)", hint);
            Assert.Contains("Wy = 194 cm3", hint);
        }
    }

    [Fact]
    public void Podpowiedz_PomijaPolecenieKtoreSesjaMa()
    {
        var index = new SkillSearchIndex(new[] { Rfem });

        Assert.NotNull(index.Hint("pręty modelu z przekrojem i długością"));
        Assert.Null(index.Hint("pręty modelu z przekrojem i długością", new HashSet<string> { "rfem_preta" }));
    }

    [Theory]
    [InlineData("jaki Wx ma IPE 200?", "Wx IPE 200")]
    [InlineData("Proszę, podaj mi masę HEB 300 według tablic", "masę HEB 300 tablic")]
    public void SlowaKluczowe_BezSlowPytajacych(string command, string expected) => Assert.Equal(expected, SkillSearchIndex.Keywords(command));

    [Theory]
    [InlineData("IPE 200 — charakterystyki", "ipe 200", true)]
    [InlineData("1/2 ipe 200 — charakterystyki", "ipe 200", false)]
    [InlineData("ipe 2000", "ipe 200", false)]
    [InlineData("m20 — nośność", "m 20", true)]
    public void Oznaczenie_NaPoczatkuNaglowka(string heading, string designation, bool expected)
        => Assert.Equal(expected, SkillSearchIndex.StartsWithDesignation(Text.Fold(heading), designation));

    [Fact]
    public async Task Sesja_PodpowiedzIdzieZPoleceniemDoModelu()
    {
        var llm = new ScriptedLlm("""{"krok":"odpowiedz","tekst":"Wy = 194 cm3."}""");
        using var session = new HarnessSession(llm, HarnessProfile.Load(Paths.Profile("ocr")), null, new SessionOptions { SkillCatalog = new Catalog(true, new string[0], Tables) });

        await session.SendAsync("jaki Wy ma IPE 200?");

        var user = llm.Requests[0].Messages.Last(m => m.Role == "user").Content;
        Assert.StartsWith("jaki Wy ma IPE 200?", user);
        Assert.Contains("[tablice#", user);
        Assert.Contains("Wy = 194 cm3", user);
    }

    [Fact]
    public async Task Sesja_CzytaFragmentBezWlaczania()
    {
        var id = new SkillSearchIndex(new[] { Tables }).Search("Wy IPE 200").First().Id;
        var llm = new ScriptedLlm(
            "{\"krok\":\"wywolania\",\"wywolania\":[{\"narzedzie\":\"czytaj_z_umiejetnosci\",\"argumenty\":{\"fragment\":\"" + id + "\"}}]}",
            """{"krok":"odpowiedz","tekst":"Wy = 194 cm3."}""");
        var catalog = new Catalog(true, new string[0], Tables);
        using var session = new HarnessSession(llm, HarnessProfile.Load(Paths.Profile("ocr")), null, new SessionOptions { SkillCatalog = catalog });

        var turn = await session.SendAsync("ile wynosi wskaźnik");

        Assert.Equal("Wy = 194 cm3.", turn.Text);
        Assert.Contains("Wy = 194 cm3", turn.Calls.Single().Result);
        Assert.Empty(catalog.Requests);   // nic nie włączone
    }

    [Fact]
    public async Task Sesja_WylaczaTylkoDolaczone()
    {
        var llm = new ScriptedLlm(
            """{"krok":"wywolania","wywolania":[{"narzedzie":"wylacz_umiejetnosci","argumenty":{"umiejetnosci":"pliki","powod":"x"}}]}""",
            """{"krok":"wywolania","wywolania":[{"narzedzie":"wylacz_umiejetnosci","argumenty":{"umiejetnosci":"rfem","powod":"model już przeczytany"}}]}""",
            """{"krok":"odpowiedz","tekst":"Gotowe."}""");
        var catalog = new Catalog(true, new[] { "rfem" }, Tables);
        using var session = new HarnessSession(llm, HarnessProfile.Load(Paths.Profile("ocr")), null, new SessionOptions { SkillCatalog = catalog });

        Assert.Contains("\"wylacz_umiejetnosci\"", session.StepSchemaJson);
        Assert.Contains("Dołączone w tej rozmowie: rfem.", session.SystemPrompt);
        var turn = await session.SendAsync("już nie potrzebuję RFEM");

        Assert.False(turn.Calls[0].Success);
        Assert.Contains("Można wyłączyć: rfem", turn.Calls[0].Result);   // pliki zaznaczył użytkownik — nie do wyłączenia
        Assert.True(turn.Calls[1].Success);
        Assert.Equal(new[] { "rfem" }, Assert.Single(catalog.Removed));
    }

    [Fact]
    public async Task Sesja_PoZgodzieNaWlaczenieResztaKrokuPominieta()
    {
        var llm = new ScriptedLlm(
            """{"krok":"wywolania","wywolania":[{"narzedzie":"wlacz_umiejetnosci","argumenty":{"umiejetnosci":"rfem","powod":"pręty"}},{"narzedzie":"kalkulator","argumenty":{"wyrazenie":"2+2"}}]}""");
        var catalog = new Catalog(true, new string[0], Rfem);
        using var session = new HarnessSession(llm, HarnessProfile.Load(Paths.Profile("tablice")), null, new SessionOptions { SkillCatalog = catalog });

        var turn = await session.SendAsync("ile prętów ma model hala.rf5");

        Assert.Equal("Włączam umiejętność rfem i ponawiam polecenie.", turn.Text);
        Assert.False(turn.Calls[1].Success);
        Assert.StartsWith("Pominięte: najpierw włączenie umiejętności", turn.Calls[1].Result);
    }

    [Fact]
    public async Task Sesja_ModelPytaTekstemOWlaczenie_ProgramPokazujeZgode()
    {
        var llm = new ScriptedLlm(
            """{"krok":"odpowiedz","tekst":"Nie potrafię otwierać modeli RFEM."}""",
            """{"krok":"pytanie","tekst":"Czy chcesz włączyć umiejętność rfem, żebym mógł odczytać pręty?"}""");
        var catalog = new Catalog(true, new string[0], Rfem);
        using var session = new HarnessSession(llm, HarnessProfile.Load(Paths.Profile("tlumaczenie")), null, new SessionOptions { SkillCatalog = catalog });

        var turn = await session.SendAsync("ile prętów ma model rfem hala.rf5?");

        Assert.Equal("Włączam umiejętność rfem i ponawiam polecenie.", turn.Text);
        Assert.Equal(new[] { "rfem" }, Assert.Single(catalog.Requests));
        Assert.Equal(2, llm.Requests.Count);
    }

    [Theory]
    [InlineData("Czy chcesz włączyć umiejętność office?", "office")]
    [InlineData("Mogę dodać umiejętność rfem — zgoda?", "rfem")]
    [InlineData("Czy włączyć coś innego?", null)]
    [InlineData("Umiejętność office jest do maili.", null)]   // bez prośby o włączenie
    public void PytanieOWlaczenie(string text, string expected)
    {
        var offered = new[] { new SkillCatalogEntry("office", "Word, Excel"), new SkillCatalogEntry("rfem", "RFEM") };

        Assert.Equal(expected, SkillCatalog.AsksToEnable(text, offered)?.Name);
    }

    [Fact]
    public void Prompt_OpisKrotki() => Assert.Equal("Tablice do projektowania konstrukcji stalowych: charakterystyki…",
        PromptBuilder.ShortDescription("Tablice do projektowania konstrukcji stalowych: charakterystyki przekrojów walcowanych i rur z Tablic Boguckiego."));
}
