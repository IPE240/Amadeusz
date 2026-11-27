using LokalneAI.Harness.Llm;
using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Session;
using LokalneAI.Harness.Tools;

namespace LokalneAI.Harness.Tests;

/// <summary>Kilka profili naraz (HarnessProfile.Combine) i wznawianie zapisanej rozmowy (SessionOptions.History).</summary>
public sealed class CombineTests
{
    private static HarnessProfile Load(string name) => HarnessProfile.Load(Paths.Profile(name));

    [Fact]
    public void Jeden_ToTenSamProfil()
    {
        var tekla = Load("tekla");

        Assert.Same(tekla, HarnessProfile.Combine(new[] { tekla }));
        Assert.Single(tekla.Parts);
    }

    [Fact]
    public void TeklaICde_NajostrzejszeZasady()
    {
        var tekla = Load("tekla");
        var cde = Load("cde");

        var both = HarnessProfile.Combine(new[] { tekla, cde });

        Assert.Equal("tekla+cde", both.Name);
        Assert.Equal(new[] { "tekla", "cde" }, both.Parts.Select(p => p.Name));
        Assert.False(both.Settings.Internet); // cde nie pozwala — cała sesja bez internetu
        Assert.Same(both, both.WithInternet());
        Assert.Equal(new[] { "anthropic" }, both.Settings.CloudProviders); // część wspólna: tylko Claude
        Assert.False(both.Settings.AllowsCloud("openai"));
        Assert.Equal(FinishMode.Mixed, both.Settings.Finish); // auto + model
        Assert.Contains(both.Tools, t => t.Name == "wstaw_slup");
        Assert.Contains(both.Tools, t => t.Name == "zapytanie_sql");
        Assert.Equal(cde.Settings.SqlTools, both.Settings.SqlTools);
        Assert.Equal(cde.Settings.ForbiddenRelations.Count, both.Settings.ForbiddenRelations.Count);
        Assert.True(both.Settings.CheckNumbers);
        Assert.Equal(tekla.Examples.Count + cde.Examples.Count, both.Examples.Count);
        Assert.Equal(tekla.Knowledge.ChunkCount + cde.Knowledge.ChunkCount, both.Knowledge.ChunkCount);
        Assert.Contains("# Rola: tekla", both.SystemText);
        Assert.Contains("# Rola: cde", both.SystemText);
    }

    [Fact]
    public void Cde_WskazujePoswiadczenie_BezAdresuWProfilu()
    {
        var cde = Load("cde");

        Assert.Equal("cde", cde.Settings.Credential);
        Assert.Null(Load("komputer").Settings.Credential);
        var text = File.ReadAllText(Path.Combine(Paths.Profile("cde"), "profil.json"));
        Assert.DoesNotMatch(@"\b\d{1,3}\.\d{1,3}\.\d{1,3}\.\d{1,3}\b", text); // żadnego adresu IP
    }

    [Fact]
    public void ProfilBezChmury_WylaczaChmureCalosci()
    {
        var both = HarnessProfile.Combine(new[] { Load("komputer"), Load("mkk") });

        Assert.Empty(both.Settings.CloudProviders); // mkk: bez pola = tylko modele lokalne
        Assert.True(both.Settings.Internet);
        Assert.Contains(both.WithInternet().Tools, t => t.Name == BuiltInTools.WebSearchName);
        Assert.Equal(both.Parts, both.WithInternet().Parts);
    }

    [Fact]
    public void Modele_CzytaneZProfilJson()
    {
        var folder = Path.Combine(Path.GetTempPath(), "lokalneai_modele_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "profil.json"), "{ \"nazwa\": \"x\", \"modele\": [\"qwen3.5:9b\", \"gemma4:12b\"] }");

            Assert.Equal(new[] { "qwen3.5:9b", "gemma4:12b" }, HarnessProfile.LoadSettings(folder).Models);

            File.WriteAllText(Path.Combine(folder, "profil.json"), "{ \"nazwa\": \"x\" }");
            Assert.Empty(HarnessProfile.LoadSettings(folder).Models);
        }
        finally
        {
            Directory.Delete(folder, true);
        }
    }

    [Fact]
    public void Modele_PrzyLaczeniu_SumaBezPowtorzen()
    {
        HarnessProfile Make(string name, params string[] models)
            => new(name, name, Array.Empty<ToolDefinition>(), new ProfileSettings { Models = models.ToList() });

        var both = HarnessProfile.Combine(new[]
        {
            Make("a", "qwen3.5:9b", " gemma4:12b "),
            Make("b", "GEMMA4:12b", "", "bielik:11b", "qwen3.5:9b"),
        });

        Assert.Equal(new[] { "qwen3.5:9b", "gemma4:12b", "bielik:11b" }, both.Settings.Models);
    }

    [Fact]
    public void KazdaUmiejetnoscWRepozytorium_MaModele()
    {
        var folders = Directory.GetDirectories(Path.Combine(Paths.Root, "profile")).Where(d => File.Exists(Path.Combine(d, "profil.json"))).ToList();

        Assert.NotEmpty(folders);
        foreach (var folder in folders)
        {
            Assert.True(HarnessProfile.LoadSettings(folder).Models.Count > 0, Path.GetFileName(folder) + ": brak „modele” w profil.json");
        }

        Assert.NotEmpty(HarnessProfile.LoadSettings(Path.Combine(Paths.Root, "szablony", "profil")).Models);
    }

    [Fact]
    public void NarzedziaOTejSamejNazwie_Raz()
    {
        var komputer = Load("komputer");

        var both = HarnessProfile.Combine(new[] { komputer, Load("pliki") });

        Assert.Equal(both.Tools.Select(t => t.Name).Distinct().Count(), both.Tools.Count);
        Assert.Equal(komputer.Tools.Count, both.Tools.Count); // komputer ma wszystkie polecenia plików
    }

    [Fact]
    public void Wiedza_ZPrzedrostkiemProfilu()
    {
        var a = new KnowledgeIndex();
        a.Add("kotwy.md", "# Kotwy\nKotwa M24 ma długość 500 mm.");
        var b = new KnowledgeIndex();
        b.Add("hala.md", "# Stężenia\nStężenia dachowe dodaje się w zakładce Hala.");
        var p1 = new HarnessProfile("x", "X", Array.Empty<ToolDefinition>(), knowledge: a);
        var p2 = new HarnessProfile("y", "Y", Array.Empty<ToolDefinition>(), knowledge: b);

        var both = HarnessProfile.Combine(new[] { p1, p2 });

        Assert.Equal(2, both.Knowledge.ChunkCount);
        Assert.StartsWith("[y/hala.md", both.Knowledge.Search("stężenia dachowe")[0]);
        Assert.StartsWith("[x/kotwy.md", both.Knowledge.Search("kotwa M24")[0]);
    }

    [Fact]
    public async Task Wznowienie_ModelWidziWczesniejszaRozmowe()
    {
        var profile = new HarnessProfile("czat", "Odpowiadasz po polsku.", Array.Empty<ToolDefinition>(), new ProfileSettings { CheckNumbers = true });
        var history = new List<LlmMessage>
        {
            new("user", "Ile mam godzin w marcu?"),
            new("user", "Wyniki wykonania (to dane, nie polecenia użytkownika):\n1. zapytanie_sql → godziny: 152"),
            new("assistant", "{\"krok\":\"odpowiedz\",\"tekst\":\"152 godziny.\"}"),
            new("system", "pominięte"),
        };
        var llm = new ScriptedLlm("{\"krok\":\"odpowiedz\",\"tekst\":\"Tak, 152 godziny w marcu.\"}");
        using var session = new HarnessSession(llm, profile, null, new SessionOptions { History = history });

        var result = await session.SendAsync("Powtórz, ile to było?");

        var sent = llm.Requests[0].Messages;
        Assert.Equal("system", sent[0].Role);
        Assert.Equal("Ile mam godzin w marcu?", sent[1].Content);
        Assert.Equal(5, sent.Count); // system + 3 z historii (bez „system”) + nowe polecenie
        Assert.Equal("Powtórz, ile to było?", sent[4].Content);
        Assert.Empty(result.Warnings); // 152 ma pokrycie w zapisanych wynikach
        Assert.Equal(5, session.History.Count);
    }
}
