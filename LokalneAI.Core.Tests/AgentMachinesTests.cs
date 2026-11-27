using System.Text.Json;
using LokalneAI.Core.Ollama;
using LokalneAI.Core.Storage;

namespace LokalneAI.Core.Tests;

/// <summary>Komputery dla podagentów: ustawienia, dobór modelu do karty (ModelChooser), zapis przebiegu podagenta w rozmowie.</summary>
public sealed class AgentMachinesTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "LokalneAI_podagenci_" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_root))
        {
            Directory.Delete(_root, recursive: true);
        }
    }

    private static LocalModel Model(string name, double gib, params string[] capabilities)
        => new() { Name = name, Size = (long)(gib * 1024 * 1024 * 1024), Capabilities = capabilities.Length == 0 ? null : capabilities.ToList() };

    private static readonly IReadOnlyList<LocalModel> Models =
    [
        Model("gemma4:12b", 7.5),
        Model("qwen3.5:9b-q4_K_M", 6.1),
        Model("SpeakLeash/bielik-11b-v3.0-instruct:Q4_K_M", 6.3),
        Model("qwen3.5:4b-q4_K_M", 3.1),
        Model("nomic-embed-text:latest", 0.3, "embedding"),
        Model("deepseek-v3.1:671b-cloud", 0.0),
    ];

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4060 (8 GB)", 8.0)]
    [InlineData("NVIDIA GeForce RTX 4090, 24 GB", 24.0)]
    [InlineData("RTX 3090 (23,9 GB)", 23.9)]
    [InlineData("karta nieznana", null)]
    [InlineData(null, null)]
    public void ParseGpuGb_ZOpisuKarty(string? text, double? expected)
        => Assert.Equal(expected, ModelChooser.ParseGpuGb(text));

    [Fact]
    public void IsChatModel_PomijaEmbeddingiIChmureOllamy()
    {
        Assert.True(ModelChooser.IsChatModel(Model("gemma4:12b", 7.5)));
        Assert.True(ModelChooser.IsChatModel(Model("gemma4:12b", 7.5, "completion", "tools")));
        Assert.False(ModelChooser.IsChatModel(Model("nomic-embed-text", 0.3)));
        Assert.False(ModelChooser.IsChatModel(Model("x:latest", 1, "embedding")));
        Assert.False(ModelChooser.IsChatModel(Model("deepseek-v3.1:671b-cloud", 0)));
    }

    [Fact]
    public void EstimateGb_PlikZZapasemPlusKontekst()
    {
        var gb = ModelChooser.EstimateGb(Model("x", 6.0), 16384);
        Assert.InRange(gb, 8.2, 8.4);   // 6,6 + 1,28 + 0,4
    }

    [Fact]
    public void Choose_NajpierwPreferowany_GdyMiesciSieZZapasem()
    {
        // 8 GB: gemma4:12b potrzebuje ok. 9,9 GB — mieści się w 140% (11,2 GB), więc wybrany przez użytkownika model wygrywa.
        var chosen = ModelChooser.Choose(Models, [], 8.0, 16384, ["gemma4:12b"]);
        Assert.Equal("gemma4:12b", chosen!.Name);
        // Bielik Q8 (11 GB → ok. 13,9) nie zmieści się nawet z zapasem — bierze następny z listy preferowanych.
        var big = Models.Concat([Model("SpeakLeash/bielik-11b-v3.0-instruct:Q8_0", 11.1)]).ToList();
        Assert.Equal("qwen3.5:9b-q4_K_M", ModelChooser.Choose(big, [], 8.0, 16384, ["SpeakLeash/bielik-11b-v3.0-instruct:Q8_0", "qwen3.5:9b-q4_K_M"])!.Name);
        // Preferowany, którego na tym komputerze nie ma — pomijany.
        Assert.Equal("qwen3.5:4b-q4_K_M", ModelChooser.Choose(Models, [], 8.0, 16384, ["llama9:70b"])!.Name);
    }

    [Fact]
    public void Choose_BezPreferowanych_ZaladowanyPotemNajwiekszyMieszczacySie()
    {
        // 8 GB, kontekst 16k: w całości mieści się tylko qwen 4b (ok. 5,1 GB); qwen 9b (8,4) i bielik 11B Q4 (8,6) — nie.
        Assert.Equal("qwen3.5:4b-q4_K_M", ModelChooser.Choose(Models, [], 8.0, 16384, null)!.Name);
        // Już w pamięci karty — wygrywa z zapasem 10% (8,4 ≤ 8,8).
        var running = new[] { new RunningModel { Name = "qwen3.5:9b-q4_K_M", Size = 1, SizeVram = 1 } };
        Assert.Equal("qwen3.5:9b-q4_K_M", ModelChooser.Choose(Models, running, 8.0, 16384, null)!.Name);
        // Większa karta: największy, który się mieści (gemma4:12b ok. 9,9 GB).
        Assert.Equal("gemma4:12b", ModelChooser.Choose(Models, [], 12.0, 16384, null)!.Name);
        // Karta nieznana: wszystko się „mieści” — największy.
        Assert.Equal("gemma4:12b", ModelChooser.Choose(Models, [], null, 16384, null)!.Name);
        // Nic się nie mieści: najmniejszy model do rozmowy.
        Assert.Equal("qwen3.5:4b-q4_K_M", ModelChooser.Choose(Models, [], 2.0, 16384, null)!.Name);
        // Same embeddingi: null.
        Assert.Null(ModelChooser.Choose([Model("nomic-embed-text", 0.3)], [], 8.0, 16384, null));
    }

    [Theory]
    [InlineData("gemma4:12b", "gemma4:12b", true)]
    [InlineData("gemma4:12b", "GEMMA4:12B", true)]
    [InlineData("bielik:latest", "bielik", true)]
    [InlineData("gemma4:12b", "gemma4", true)]
    [InlineData("gemma4:12b", "gemma4:26b", false)]
    [InlineData("gemma4:12b", "anthropic|claude-sonnet-5-5", false)]
    [InlineData("", "x", false)]
    public void SameModel_NazwaIKlucz(string name, string key, bool expected)
        => Assert.Equal(expected, ModelChooser.SameModel(name, key));

    [Fact]
    public void Ustawienia_KomputeryPodagentow_NormalizacjaIDomyslne()
    {
        var settings = new AppSettings
        {
            AgentMachines =
            [
                new AgentMachineSetting { Address = " PC-ODS12 ", Name = "PC-ODS12" },
                new AgentMachineSetting { Address = "pc-ods12" },
                new AgentMachineSetting { Address = "  " },
                new AgentMachineSetting { Address = "10.0.0.50:12000", Name = " " },
            ],
        }.Normalize();

        Assert.Equal(["PC-ODS12", "10.0.0.50:12000"], settings.AgentMachines.Select(m => m.Address));
        Assert.Equal("PC-ODS12", settings.AgentMachines[0].Name);
        Assert.Null(settings.AgentMachines[1].Name);
        Assert.True(new AppSettings().AgentsUseThisComputer);
        Assert.False(new AppSettings().ShowSteps);
        Assert.Empty(new AppSettings().Normalize().AgentMachines);
    }

    [Fact]
    public void Rozmowa_PrzebiegPodagentaJakoWpisyPodrzedne_ZapisIOdczyt()
    {
        var group = Path.Combine(_root, "Projekt");
        Directory.CreateDirectory(group);
        var conversation = new CodeConversation
        {
            Title = "Podagenci",
            Created = DateTime.Now,
            Updated = DateTime.Now,
            Entries =
            [
                new CodeConversationEntry { Kind = "User", Text = "policz pliki" },
                new CodeConversationEntry { Kind = "Step", Text = "Krok 1: wywołania → zlec_podagentowi", Detail = "{\"krok\":\"wywolania\"}" },
                new CodeConversationEntry
                {
                    Kind = "Agent",
                    Text = "Podagent 1: policz pliki w A",
                    Detail = "ten komputer · gemma4:12b · pliki · 12 s\n3 pliki",
                    Success = true,
                    Children =
                    [
                        new CodeConversationEntry { Kind = "Call", Text = "→ policz_pliki", Success = true },
                        new CodeConversationEntry { Kind = "Answer", Text = "3 pliki" },
                    ],
                },
            ],
        };

        var path = CodeConversationStore.Save(group, conversation);
        var json = File.ReadAllText(path);
        var loaded = CodeConversationStore.Load(path)!;

        Assert.Equal(3, loaded.Entries.Count);
        Assert.Null(loaded.Entries[0].Children);
        Assert.Equal(2, loaded.Entries[2].Children!.Count);
        Assert.Equal("→ policz_pliki", loaded.Entries[2].Children![0].Text);
        // Zwykły wpis nie dostaje pustego pola „children”.
        using var document = JsonDocument.Parse(json);
        var first = document.RootElement.GetProperty("entries")[0];
        Assert.False(first.TryGetProperty("children", out _));
    }

    [Theory]
    [InlineData("qwen3.5:9b-q4_K_M", "qwen3.5:9b", true)] // klucz bez kwantyzacji — ten sam model pod dłuższym tagiem
    [InlineData("qwen3.5:9b", "qwen3.5:9b", true)]
    [InlineData("qwen3.5:90b", "qwen3.5:9b", false)]
    [InlineData("qwen3.5:4b-q4_K_M", "qwen3.5:9b", false)]
    [InlineData("qwen3.5:9b", "qwen3.5:9b-q4_K_M", false)] // odwrotnie nie: dłuższy klucz jest dokładny
    public void SameModel_KluczBezKwantyzacji(string name, string key, bool expected)
        => Assert.Equal(expected, ModelChooser.SameModel(name, key));

    [Theory]
    [InlineData(null, 1)]
    [InlineData(8.0, 1)]
    [InlineData(11.0, 1)]
    [InlineData(12.0, 2)]
    [InlineData(16.0, 2)]
    [InlineData(24.0, 4)]
    [InlineData(48.0, 4)]
    public void Gniazda_DobraneDoPamieciKarty(double? vramGb, int expected)
        => Assert.Equal(expected, AppSettings.SlotsFor(vramGb));

    [Fact]
    public void Ustawienia_ListaKomputerow_ZaznaczenieModelDomyslnyIGniazda()
    {
        var settings = new AppSettings
        {
            AgentMachines =
            [
                new AgentMachineSetting { Address = "PC-A", Enabled = false, ConfirmedFingerprint = Odcisk('A') },
                new AgentMachineSetting { Address = "PC-B" },
                new AgentMachineSetting { Address = "PC-C", Enabled = true, ConfirmedFingerprint = Odcisk('C') },
            ],
            PreferredModel = "  qwen3.5:9b ",
            AllowedModels = ["qwen3.5:9b", "QWEN3.5:9B", " ", "gemma4:12b"],
            GatewaySlots = 9,
        }.Normalize();

        Assert.False(settings.AgentMachines[0].Enabled); // odznaczony zostaje na liście, ale nic do niego nie idzie
        Assert.False(settings.AgentMachines[1].Enabled); // nowy wiersz jest odznaczony (decyzja z 2026-11-27)
        Assert.True(settings.AgentMachines[2].Enabled); // potwierdzony i zaznaczony
        Assert.False(new AgentMachineSetting().Enabled);
        Assert.Equal("qwen3.5:9b", settings.PreferredModel);
        Assert.Equal(["qwen3.5:9b", "gemma4:12b"], settings.AllowedModels);
        Assert.Equal(4, settings.GatewaySlots);
        Assert.Equal(0, new AppSettings().Normalize().GatewaySlots); // 0 = dobór po pamięci karty
        Assert.Null(new AppSettings { PreferredModel = " " }.Normalize().PreferredModel);
    }

    private static string Odcisk(char c) => new(c, 64);

    [Fact]
    public void Potwierdzenie_PrzeniesienieZ090_OdciskZPolaczeniaPotwierdzaRazem()
    {
        // Ustawienia z 0.9.0: odcisk zapamiętany przy pierwszym połączeniu (gatewayPins), wiersze bez potwierdzenia.
        var settings = new AppSettings
        {
            GatewayPins = new Dictionary<string, string> { ["pc-a:11435"] = Odcisk('a'), ["10.0.0.50:12000"] = Odcisk('5') },
            AgentMachines =
            [
                new AgentMachineSetting { Address = "PC-A", Enabled = true },
                new AgentMachineSetting { Address = "PC-B", Enabled = true },
                new AgentMachineSetting { Address = "10.0.0.50:12000", Enabled = false },
            ],
        }.Normalize();

        Assert.True(settings.MachinesConfirmationMigrated);
        Assert.Equal(Odcisk('A'), settings.AgentMachines[0].ConfirmedFingerprint); // łączył się w 0.9.0 = potwierdzony
        Assert.True(settings.AgentMachines[0].Enabled);
        Assert.Null(settings.AgentMachines[1].ConfirmedFingerprint); // nigdy się nie łączył: niepotwierdzony i odznaczony
        Assert.False(settings.AgentMachines[1].Enabled);
        Assert.Equal(Odcisk('5'), settings.AgentMachines[2].ConfirmedFingerprint);
        Assert.False(settings.AgentMachines[2].Enabled); // potwierdzenie nie zaznacza samo

        // Po przeniesieniu sam odcisk w gatewayPins już nie potwierdza (zapisuje go tylko świadome „Tak”).
        settings.GatewayPins = new Dictionary<string, string>(settings.GatewayPins) { ["pc-b:11435"] = Odcisk('b') };
        settings.AgentMachines[1].Enabled = true;
        settings.Normalize();
        Assert.Null(settings.AgentMachines[1].ConfirmedFingerprint);
        Assert.False(settings.AgentMachines[1].Enabled);
    }

    [Fact]
    public void Potwierdzenie_InnyOdciskKasuje_BrakujacyWracaDoPolaczen()
    {
        var settings = new AppSettings
        {
            MachinesConfirmationMigrated = true,
            GatewayPins = new Dictionary<string, string> { ["pc-a:11435"] = Odcisk('B') },
            AgentMachines =
            [
                new AgentMachineSetting { Address = "PC-A", Enabled = true, ConfirmedFingerprint = Odcisk('A') },
                new AgentMachineSetting { Address = "PC-C", Enabled = true, ConfirmedFingerprint = Odcisk('c') },
                new AgentMachineSetting { Address = "PC-D/zla/sciezka", Enabled = true, ConfirmedFingerprint = Odcisk('D') },
            ],
        }.Normalize();

        // Zapamiętany do połączeń odcisk jest inny niż potwierdzony — trzeba porównać od nowa.
        Assert.Null(settings.AgentMachines[0].ConfirmedFingerprint);
        Assert.False(settings.AgentMachines[0].Enabled);
        // Potwierdzony, a brak go w gatewayPins (np. ręcznie poprawiony plik): wraca, bo połączenia przyjmują tylko zapamiętany odcisk.
        Assert.Equal(Odcisk('C'), settings.AgentMachines[1].ConfirmedFingerprint);
        Assert.True(settings.AgentMachines[1].Enabled);
        Assert.Equal(Odcisk('C'), settings.GatewayPins["pc-c:11435"]);
        // Niepoprawny adres nie liczy.
        Assert.False(settings.AgentMachines[2].Enabled);
        Assert.Null(settings.AgentMachines[2].ConfirmedFingerprint);
    }

    [Fact]
    public void Potwierdzenie_ZapisIOdczytUstawien()
    {
        var path = Path.Combine(_root, "ustawienia.json");
        var store = new SettingsStore(path);
        store.Save(new AppSettings
        {
            MachinesConfirmationMigrated = true,
            AgentMachines = [new AgentMachineSetting { Address = "PC-A", Name = "PC-A", Enabled = true, ConfirmedFingerprint = Odcisk('A') }],
        }.Normalize());

        var json = File.ReadAllText(path);
        Assert.Contains("confirmedFingerprint", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("isConfirmed", json, StringComparison.OrdinalIgnoreCase);
        var loaded = store.Load();
        Assert.True(loaded.AgentMachines.Single().IsConfirmed);
        Assert.True(loaded.AgentMachines.Single().Enabled);
        Assert.Equal(Odcisk('A'), loaded.GatewayPins["pc-a:11435"]);
    }

    [Theory]
    [InlineData("PC-ODS12")]
    [InlineData(" pc-ods12 ")]
    [InlineData("10.0.0.50")]
    [InlineData("10.0.0.50:12000")]
    [InlineData("10.0.0.50:11435")]
    [InlineData("https://PC-ODS12:11435/")]
    [InlineData("http://PC-ODS12")]
    [InlineData("127.0.0.1:11446")]
    [InlineData("http://127.0.0.1:11446")]
    [InlineData("[fe80::1]:12000")]
    public void Potwierdzenie_KluczOdciskuJakWBramie(string address)
        => Assert.Equal(LokalneAI.Gateway.GatewayTrust.Key(new Uri(LokalneAI.Gateway.GatewayServer.NormalizeUrl(address))), AgentMachineSetting.PinKey(address));
}
