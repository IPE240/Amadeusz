using System.Collections.Concurrent;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LokalneAI.Gateway;

namespace LokalneAI.Core.Tests;

/// <summary>
/// Wybór komputera do liczenia (<c>ComputeRouter</c>), model „domyślny”, modele dozwolone dla gości i opis bramy dla innych
/// komputerów. Sieć za bramą jest podstawiona (<c>GatewayOptions.UpstreamHandler</c>): Ollama tego PC i bramy innych komputerów
/// to <see cref="FakeNetwork"/>, porty tylko na 127.0.0.1 (<c>Port = 0</c>, „sieć” gości przez <c>LoopbackCountsAsLan</c>).
/// </summary>
public sealed class ComputeRouterTests
{
    /// <summary>Hasło gościa w próbach (z polskimi literami — idzie zakodowane w nagłówku).</summary>
    private const string Haslo = "próba-gościa-1";

    private const string LocalOllama = "http://127.0.0.1:11434";
    private const string MainUrl = "https://pc-glowny:11435";
    private const string SecondUrl = "https://pc-drugi:11435";
    private const string ThirdUrl = "https://pc-trzeci:11435";
    private const double GiB = 1024.0 * 1024 * 1024;

    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(20);

    // ---------------------------------------------------------------- nazwy modeli

    [Theory]
    [InlineData("bielik", "bielik", true)]
    [InlineData("Bielik:latest", "bielik", true)]
    [InlineData("bielik", "bielik:latest", true)]
    [InlineData("bielik:latest", "BIELIK:LATEST", true)]
    [InlineData("bielik:11b-q4_K_M", "bielik", true)] // klucz bez tagu = każdy tag
    [InlineData("qwen3.5:9b-q4_K_M", "qwen3.5:9b", true)]
    [InlineData(" qwen3.5:9b ", "qwen3.5:9b ", true)]
    [InlineData("qwen3.5:9b", "qwen3.5:90b", false)]
    [InlineData("qwen3.5:90b", "qwen3.5:9b", false)]
    [InlineData("qwen3.5:9b", "qwen3.5:4b", false)]
    [InlineData("qwen3.5:9b", "qwen3.5:9b-q4_K_M", false)] // nazwa z Ollamy krótsza niż klucz — to nie ten plik
    [InlineData("qwen3.5:9b", "qwen3", false)]
    [InlineData("qwen3:8b", "qwen3.5", false)]
    [InlineData("bielik:11b", "bielik:latest", false)]
    [InlineData("gemma4:12b", "bielik", false)]
    [InlineData(null, "bielik", false)]
    [InlineData("bielik", null, false)]
    [InlineData("", "", false)]
    [InlineData(" ", " ", false)]
    public void Modele_TaSamaNazwaZTagiemIBez(string? name, string? key, bool expected)
        => Assert.Equal(expected, GatewayModels.Same(name, key));

    [Theory]
    [InlineData("bielik", "bielik", true)]
    [InlineData("Bielik:latest", "bielik", true)]
    [InlineData("bielik", "BIELIK:LATEST", true)]
    [InlineData(" qwen3.5:9b ", "qwen3.5:9b", true)]
    [InlineData("bielik:11b-q4_K_M", "bielik", false)] // nazwa wpisana wprost idzie do Ollamy bez zmian — inny tag to inny model
    [InlineData("qwen3.5:9b-q4_K_M", "qwen3.5:9b", false)]
    [InlineData("qwen3.5:9b", "qwen3.5:9b-q4_K_M", false)]
    [InlineData("bielik:5000/obcy/model", "bielik", false)]
    [InlineData(null, "bielik", false)]
    [InlineData("bielik", " ", false)]
    public void Modele_NazwaWpisanaWprost_TylkoDokladnaAlboLatest(string? name, string? other, bool expected)
        => Assert.Equal(expected, GatewayModels.Exact(name, other));

    [Theory]
    [InlineData("domyslny", true)]
    [InlineData("domyślny", true)]
    [InlineData("DOMYSLNY", true)]
    [InlineData(" Domyślny ", true)]
    [InlineData("DOMYŚLNY", true)]
    [InlineData("domyslny:latest", false)]
    [InlineData("domysl", false)]
    [InlineData("bielik", false)]
    [InlineData("", false)]
    [InlineData(null, false)]
    public void Modele_NazwaModeluDomyslnego(string? model, bool expected)
        => Assert.Equal(expected, GatewayModels.IsDefault(model));

    [Fact]
    public void Modele_ListaWNaglowku_TamIZPowrotemZPolskimiLiterami()
    {
        var header = GatewayModels.EncodeList(["qwen3.5:9b", " bielik ", "", "  ", "żółw-łódź:źdźbło"]);
        Assert.All(header, c => Assert.True(c < 128)); // nagłówki HTTP przyjmują tylko ASCII
        Assert.DoesNotContain(",", header);
        Assert.Equal(["qwen3.5:9b", "bielik", "żółw-łódź:źdźbło"], GatewayModels.DecodeList(header));
    }

    [Fact]
    public void Modele_ListaWNaglowku_NajwyzejOsiemKrotkichNazw_SmieciNieRzucaja()
    {
        var ten = Enumerable.Range(1, 10).Select(i => "m" + i).ToList();
        Assert.Equal(ten.Take(8), GatewayModels.DecodeList(GatewayModels.EncodeList(ten)));
        Assert.Equal(ten.Take(8), GatewayModels.DecodeList(string.Join(",", ten))); // niezakodowana lista też się czyta

        var longest = new string('b', 120);
        Assert.Equal(["krotki", longest], GatewayModels.DecodeList("krotki," + new string('a', 121) + "," + longest));
        Assert.Equal(["bielik"], GatewayModels.DecodeList(" , ,bielik,, "));
        Assert.Empty(GatewayModels.DecodeList(null));
        Assert.Empty(GatewayModels.DecodeList("   "));
        Assert.Empty(GatewayModels.DecodeList(new string('x', 2001)));
        Assert.Contains("bielik", GatewayModels.DecodeList("%ZZ%,bielik")); // uszkodzone kodowanie: bez wyjątku
        Assert.Equal("", GatewayModels.EncodeList([]));
        Assert.Equal("", GatewayModels.EncodeList(null!));
    }

    [Fact]
    public void Limity_GosciomTylkoModeleDozwolone_DomyslnyZawsze()
    {
        var options = new GatewayOptions { MachineName = "PC-A", AllowedModels = ["bielik", "qwen3.5:9b"], PreferredModel = "gemma4:12b", KeepAliveForOthers = "5m" };
        string? Check(string model, string path = "/api/chat", GatewayOptions? other = null)
            => GatewayServer.ApplyLimitsForOthers(JsonNode.Parse($$"""{"model":"{{model}}"}""")!.AsObject(), path, other ?? options);

        Assert.Null(Check("bielik:latest"));
        Assert.Null(Check("BIELIK"));
        Assert.Null(Check("qwen3.5:9b"));
        Assert.NotNull(Check("bielik:11b")); // nazwa musi być dokładna: inny tag to inny (może większy) model
        Assert.NotNull(Check("qwen3.5:9b-q4_K_M"));
        Assert.NotNull(Check("qwen3.5:9b-fp16"));
        Assert.NotNull(Check("bielik:5000/obcy/model"));
        Assert.Null(Check("domyslny"));
        Assert.Null(Check("domyślny"));
        Assert.Null(Check("gemma4:12b")); // model domyślny komputera jest dozwolony zawsze
        Assert.NotNull(Check("gemma4:12b-q8_0")); // ale tylko pod nazwą z ustawień…
        Assert.Null(GatewayServer.ApplyLimitsForOthers(JsonNode.Parse("""{"model":"gemma4:12b-q8_0"}""")!.AsObject(), "/api/chat", options, "gemma4:12b-q8_0")); // …albo z Ollamy

        var error = Check("deepseek-r1:14b");
        Assert.Contains("PC-A liczy innym komputerom tylko modele: bielik, qwen3.5:9b", error);
        Assert.Contains("Modelu deepseek-r1:14b nie ma na tej liście", error);
        Assert.NotNull(Check("qwen3.5:4b"));
        Assert.NotNull(Check("deepseek-r1:14b", "/v1/chat/completions")); // także API zgodne z OpenAI
        Assert.Null(Check("deepseek-r1:14b", other: options with { AllowedModels = [] })); // pusta lista = wszystkie

        var body = JsonNode.Parse("""{"model":"bielik","keep_alive":-1}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(body, "/api/chat", options));
        Assert.Equal("5m", (string?)body["keep_alive"]);
        Assert.Equal(16384, (int?)body["options"]?["num_ctx"]); // bez num_ctx: kontekst tego PC, nie ustawienie z pliku modelu

        // num_ctx nie-liczbą albo „options” nie-obiektem: brama wstawia swój kontekst.
        var odd = JsonNode.Parse("""{"model":"bielik","options":{"num_ctx":"999999","temperature":0.1}}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(odd, "/api/generate", options));
        Assert.Equal(16384, (int?)odd["options"]?["num_ctx"]);
        Assert.Equal(0.1, (double?)odd["options"]?["temperature"]);
        var text = JsonNode.Parse("""{"model":"bielik","options":"duze"}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(text, "/api/embed", options));
        Assert.Equal(16384, (int?)text["options"]?["num_ctx"]);

        // API zgodne z OpenAI nie ma tych pól — brama ich nie dokłada.
        var openAi = JsonNode.Parse("""{"model":"bielik","messages":[]}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(openAi, "/v1/chat/completions", options));
        Assert.Null(openAi["options"]);
        Assert.Null(openAi["keep_alive"]);
    }

    // ---------------------------------------------------------------- lista komputerów

    [Fact]
    public void Kandydaci_GlownyPotemTenKomputerIZaznaczeni_BezPowtorzen()
    {
        static List<string> Names(GatewayOptions options)
            => GatewayServer.Candidates(options).Select(t => t is null ? "ten komputer" : t.Url + " (" + t.Name + ")").ToList();

        Assert.Null(Assert.Single(GatewayServer.Candidates(new GatewayOptions())));

        var options = new GatewayOptions
        {
            RemoteUrl = MainUrl + "/",
            RemoteName = "PC-GLOWNY",
            Targets =
            [
                new(SecondUrl, "PC-DRUGI"),
                new("HTTPS://PC-GLOWNY:11435", "ten sam główny"),
                new(SecondUrl + "/", "drugi jeszcze raz"),
                new("", "pusty"),
                new(ThirdUrl + "/", "PC-TRZECI"),
            ],
        };
        Assert.Equal(
            [MainUrl + " (PC-GLOWNY)", "ten komputer", SecondUrl + " (PC-DRUGI)", ThirdUrl + " (PC-TRZECI)"],
            Names(options));
        Assert.Equal([MainUrl + " (PC-GLOWNY)", SecondUrl + " (PC-DRUGI)", ThirdUrl + " (PC-TRZECI)"], Names(options with { UseThisComputer = false }));

        // Ten komputer jest główny: zawsze pierwszy, niezależnie od pola „ten komputer”.
        Assert.Equal(["ten komputer", SecondUrl + " (PC-DRUGI)"], Names(new GatewayOptions { UseThisComputer = false, Targets = [new(SecondUrl, "PC-DRUGI")] }));

        // Zły wpis na liście (bez schematu, bez hosta, nieszyfrowany adres innego komputera, null) jest pomijany.
        var broken = new GatewayOptions
        {
            Targets = [new("PC-ODS12", "bez schematu"), new("https://", "bez hosta"), new("http://10.0.0.5:11435", "bez szyfrowania"), new("ftp://pc:21", "ftp"),
                new(null!, "null"), null!, new("http://127.0.0.1:11999", "ten sam komputer, inny port"), new(SecondUrl, "PC-DRUGI")],
        };
        Assert.Equal(["ten komputer", "http://127.0.0.1:11999 (ten sam komputer, inny port)", SecondUrl + " (PC-DRUGI)"], Names(broken));
    }

    // ---------------------------------------------------------------- wybór komputera (funkcja czysta)

    [Fact]
    public void Wybor_GlownyWolny_LiczyGlowny()
    {
        var main = Machine("PC-GLOWNY");
        var warm = Machine("PC-DRUGI", loaded: ["bielik:latest"]);
        Assert.Same(main, ComputeRouter.Pick([main, warm], Ask(), 5));

        // Dwa gniazda: jedno zajęte, główny dalej wolny.
        var twoSlots = Machine("PC-GLOWNY", running: 1, slots: 2, busySeconds: 600);
        Assert.Same(twoSlots, ComputeRouter.Pick([twoSlots, warm], Ask(), 5));

        // Pamięci karty głównego się nie sprawdza (część może liczyć procesor) — inne komputery tak.
        var smallCard = Machine("PC-GLOWNY", vramGb: 2);
        Assert.Same(smallCard, ComputeRouter.Pick([smallCard, warm], Ask(), 5));
        Assert.False(ComputeRouter.CanServe(smallCard, Ask(), checkMemory: true));
    }

    [Theory]
    [InlineData(5)] // równo próg = już długo
    [InlineData(30)]
    [InlineData(3600)]
    public void Wybor_GlownyZajetyDlugo_LiczyWolnyInny(int busySeconds)
    {
        var main = Machine("PC-GLOWNY", running: 1, busySeconds: busySeconds);
        var other = Machine("PC-DRUGI");
        Assert.Same(other, ComputeRouter.Pick([main, other], Ask(), 5));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(4)]
    public void Wybor_GlownyZajetyKrotko_CzekaNaGlownyGdyInnyMusialbyWczytacModel(int busySeconds)
    {
        var main = Machine("PC-GLOWNY", running: 1, busySeconds: busySeconds);
        var cold = Machine("PC-DRUGI", loaded: ["gemma4:12b"]);
        Assert.Same(main, ComputeRouter.Pick([main, cold], Ask(), 5));
    }

    [Fact]
    public void Wybor_GlownyZajetyKrotkoAleKtosCzeka_LiczyWolnyInny()
    {
        var main = Machine("PC-GLOWNY", running: 1, waiting: 1, busySeconds: 1);
        var other = Machine("PC-DRUGI");
        Assert.Same(other, ComputeRouter.Pick([main, other], Ask(), 5));
    }

    [Fact]
    public void Wybor_InnyZWczytanymModelemWygrywaZCzekaniemNaGlowny()
    {
        var main = Machine("PC-GLOWNY", running: 1, busySeconds: 1);
        var cold = Machine("PC-DRUGI");
        var warm = Machine("PC-TRZECI", loaded: ["bielik:latest"]);
        Assert.Same(warm, ComputeRouter.Pick([main, cold, warm], Ask(), 5));

        // Model wpisany wprost idzie do Ollamy bez zmian: liczy się tylko komputer, który ma go pod dokładnie tą nazwą.
        var mainQwen = Machine("PC-GLOWNY", running: 1, busySeconds: 1, installed: ["qwen3.5:9b-q4_K_M"]);
        var warmQwen = Machine("PC-DRUGI", installed: ["qwen3.5:9b-q4_K_M"], loaded: ["qwen3.5:9b-q4_K_M"]);
        Assert.Same(warmQwen, ComputeRouter.Pick([mainQwen, warmQwen], Ask("qwen3.5:9b-q4_K_M"), 5));
        Assert.False(ComputeRouter.CanServe(warmQwen, Ask("qwen3.5:9b"), checkMemory: true));
        Assert.Same(mainQwen, ComputeRouter.Pick([mainQwen, warmQwen], Ask("qwen3.5:9b"), 5)); // nikt nie ma — główny odpowie błędem
    }

    [Fact]
    public void Wybor_PomijaKomputerBezModeluZaMalaKarteZaMalyKontekstNiedostepnyIZakazany()
    {
        var request = Ask("bielik", 16384);
        var main = Machine("PC-GLOWNY", running: 1, busySeconds: 60);
        var good = Machine("PC-DOBRY");
        var bad = new[]
        {
            Machine("PC-BEZ-MODELU", installed: ["gemma4:12b"]),
            Machine("PC-MALA-KARTA", vramGb: 4, loaded: ["bielik:latest"]), // 6 GB + kontekst > 4 GB × 1,4
            Machine("PC-KROTKI-KONTEKST", maxContext: 8192, loaded: ["bielik:latest"]),
            Machine("PC-WYLACZONY", available: false, loaded: ["bielik:latest"]),
            Machine("PC-INNA-LISTA", allowed: ["gemma4:12b"], loaded: ["bielik:latest"]),
        };

        foreach (var machine in bad)
        {
            Assert.False(ComputeRouter.CanServe(machine, request, checkMemory: true), machine.Name);
            Assert.Same(good, ComputeRouter.Pick([main, machine, good], request, 5));
            Assert.Same(main, ComputeRouter.Pick([main, machine], request, 5)); // nikt inny nie obsłuży — czeka na głównego
        }
    }

    [Fact]
    public void Wybor_NiktNieObsluzy_Glowny()
    {
        var main = Machine("PC-GLOWNY", installed: ["gemma4:12b"]);
        var other = Machine("PC-DRUGI", installed: ["gemma4:12b"]);
        Assert.Same(main, ComputeRouter.Pick([main, other], Ask(), 5));

        var offline = Machine("PC-GLOWNY", available: false);
        Assert.Same(offline, ComputeRouter.Pick([offline], Ask(), 5));
        Assert.Same(offline, ComputeRouter.Pick([offline, other], Ask(), 5));
    }

    [Fact]
    public void Wybor_WszyscyZajeci_NajkrotszaKolejka()
    {
        var main = Machine("PC-GLOWNY", running: 1, waiting: 3, busySeconds: 60);
        var second = Machine("PC-DRUGI", running: 1, waiting: 1);
        var third = Machine("PC-TRZECI", running: 1);
        Assert.Same(third, ComputeRouter.Pick([main, second, third], Ask(), 5));

        // Równo z innym — główny ma pierwszeństwo.
        var mainShort = Machine("PC-GLOWNY", running: 1, busySeconds: 60);
        Assert.Same(mainShort, ComputeRouter.Pick([mainShort, second, third], Ask(), 5));
    }

    [Fact]
    public void Wybor_GlownyNiedostepny_LiczyInny()
    {
        var main = Machine("PC-GLOWNY", available: false);
        var free = Machine("PC-DRUGI");
        Assert.Same(free, ComputeRouter.Pick([main, free], Ask(), 5));

        var busy = Machine("PC-DRUGI", running: 1, waiting: 2);
        Assert.Same(busy, ComputeRouter.Pick([main, busy], Ask(), 5));
    }

    [Fact]
    public void Wybor_ZapytaniaWyslanePrzezTeBrameLiczaSieDoObciazenia()
    {
        Assert.False(Machine("PC-X", inFlight: 1).IsFree);
        Assert.Equal(3, Machine("PC-X", running: 1, waiting: 2, inFlight: 1).Load);
        Assert.Equal(2, Machine("PC-X", inFlight: 2).Load);

        var main = Machine("PC-GLOWNY", running: 1, busySeconds: 60);
        var sent = Machine("PC-DRUGI", inFlight: 1, loaded: ["bielik:latest"]);
        var free = Machine("PC-TRZECI");
        Assert.Same(free, ComputeRouter.Pick([main, sent, free], Ask(), 5));
    }

    [Fact]
    public void Wybor_ModelDomyslny_TamGdzieJestCzymLiczyc()
    {
        // Główny nie ma modelu domyślnego ani modelu z listy pytającego, ani nic wczytanego.
        var main = Machine("PC-GLOWNY");
        var other = Machine("PC-DRUGI", defaultModel: "bielik");
        Assert.Same(other, ComputeRouter.Pick([main, other], Ask("domyslny"), 5));

        // Lista pytającego wskazuje model, który główny ma.
        Assert.Same(main, ComputeRouter.Pick([main, other], Ask("domyslny", null, "gemma4:12b", "bielik"), 5));
    }

    [Fact]
    public void Obsluzy_KontekstOgraniczaInneKomputeryIModelDomyslny_NieWlasneZapytania()
    {
        var local = Machine("PC-TEN", local: true, maxContext: 8192, defaultModel: "bielik");
        Assert.True(ComputeRouter.CanServe(local, Ask("bielik", 32768), checkMemory: false)); // ten PC liczy sobie z dowolnym kontekstem
        Assert.False(ComputeRouter.CanServe(local, Ask("domyslny", 32768), checkMemory: false)); // model domyślny ma stały kontekst
        Assert.True(ComputeRouter.CanServe(local, Ask("domyslny", 8192), checkMemory: false));

        var remote = Machine("PC-DRUGI", maxContext: 8192);
        Assert.False(ComputeRouter.CanServe(remote, Ask("bielik", 8193), checkMemory: false));
        Assert.True(ComputeRouter.CanServe(remote, Ask("bielik", 8192), checkMemory: false));
        Assert.True(ComputeRouter.CanServe(remote, Ask("bielik"), checkMemory: false));

        var unknown = Machine("PC-STARY", maxContext: 0); // brama starszej wersji: kontekst nieznany
        Assert.True(ComputeRouter.CanServe(unknown, Ask("bielik", 131072), checkMemory: false));

        Assert.False(ComputeRouter.CanServe(Machine("PC-WYL", available: false), Ask(), checkMemory: false));
    }

    [Fact]
    public void Obsluzy_PamiecKarty_ModelDomyslnyLiczonyZeStalymKontekstem()
    {
        // 7 GB modelu na karcie 8 GB (zapas 40% = 11,2 GB): z kontekstem 2048 się mieści, z 65536 — nie.
        var machine = Machine("PC-DRUGI", vramGb: 8, maxContext: 65536, defaultModel: "bielik", modelGb: 7);
        Assert.True(ComputeRouter.CanServe(machine, Ask("bielik", 2048), checkMemory: true));
        Assert.False(ComputeRouter.CanServe(machine, Ask("domyslny", 2048), checkMemory: true)); // domyślny liczy z kontekstem 65536
        Assert.True(ComputeRouter.CanServe(machine, Ask("bielik"), checkMemory: true)); // bez num_ctx szacunek z kontekstem 4096 (domyślny Ollamy)
        Assert.False(ComputeRouter.CanServe(machine, Ask("bielik", 65536), checkMemory: true));
        Assert.Equal(4096, ComputeRouter.AssumedContext);
        Assert.True(ComputeRouter.CanServe(machine, Ask("domyslny", 2048), checkMemory: false));

        Assert.True(ComputeRouter.CanServe(Machine("PC-BEZ-KARTY", vramGb: null, modelGb: 70), Ask(), checkMemory: true));
        Assert.True(ComputeRouter.CanServe(Machine("PC-BEZ-ROZMIARU", vramGb: 1, modelGb: 0), Ask(), checkMemory: true));
        Assert.Equal(8.28, ComputeRouter.EstimateGb((long)(6 * GiB), 16384), 2);
    }

    [Fact]
    public void Obsluzy_InnyKomputer_TylkoModeleDozwoloneIJegoDomyslny()
    {
        string[] installed = ["bielik:latest", "gemma4:12b", "qwen3.5:9b-q4_K_M"];
        var remote = Machine("PC-DRUGI", installed: installed, allowed: ["bielik"], defaultModel: "qwen3.5:9b");
        Assert.True(ComputeRouter.CanServe(remote, Ask("bielik"), checkMemory: false));
        Assert.False(ComputeRouter.CanServe(remote, Ask("gemma4:12b"), checkMemory: false));
        Assert.True(ComputeRouter.CanServe(remote, Ask("qwen3.5:9b-q4_K_M"), checkMemory: false)); // jego model domyślny pod nazwą z Ollamy
        Assert.False(ComputeRouter.CanServe(remote, Ask("qwen3.5:9b"), checkMemory: false)); // tej nazwy tamta Ollama nie zna
        Assert.True(ComputeRouter.CanServe(remote, Ask("domyslny"), checkMemory: false));
        Assert.Equal(["bielik:latest", "qwen3.5:9b-q4_K_M"], ComputeRouter.Offered(remote));

        // Lista dozwolonych jest dokładna: „bielik” to nie „bielik:11b”.
        var tagged = Machine("PC-DRUGI", installed: ["bielik:latest", "bielik:11b"], allowed: ["bielik"]);
        Assert.Equal(["bielik:latest"], ComputeRouter.Offered(tagged));

        // Ten komputer nie ogranicza sam siebie listą dla gości.
        var local = Machine("PC-TEN", local: true, installed: installed, allowed: ["bielik"]);
        Assert.True(ComputeRouter.CanServe(local, Ask("gemma4:12b"), checkMemory: false));
        Assert.Equal(installed, ComputeRouter.Offered(local));

        // Lista modeli nieznana (/api/tags się nie udało): inny komputer — tyle, ile mówi lista dozwolonych; ten PC — nic.
        var unknownTags = Machine("PC-DRUGI", tagsKnown: false, allowed: ["bielik"]);
        Assert.Equal(["bielik"], ComputeRouter.Offered(unknownTags));
        Assert.True(ComputeRouter.CanServe(unknownTags, Ask("bielik"), checkMemory: true));
        Assert.False(ComputeRouter.CanServe(unknownTags, Ask("gemma4:12b"), checkMemory: true));
        Assert.Null(ComputeRouter.Offered(Machine("PC-DRUGI", tagsKnown: false)));
        Assert.Null(ComputeRouter.Offered(Machine("PC-TEN", local: true, tagsKnown: false)));
        Assert.False(ComputeRouter.CanServe(Machine("PC-DRUGI", tagsKnown: false), Ask("bielik"), checkMemory: false));

        // Komputer główny z nieznaną listą modeli dostaje zapytanie z modelem wprost (sam odpowie błędem, gdy modelu nie ma).
        Assert.True(ComputeRouter.CanServe(Machine("PC-GLOWNY", tagsKnown: false), Ask("bielik"), checkMemory: false, main: true));
        Assert.True(ComputeRouter.CanServe(Machine("PC-TEN", local: true, tagsKnown: false), Ask("bielik"), checkMemory: false, main: true));
        Assert.False(ComputeRouter.CanServe(Machine("PC-GLOWNY", tagsKnown: false), Ask("domyslny"), checkMemory: false, main: true)); // domyślnego nie ma z czego dobrać
        Assert.False(ComputeRouter.CanServe(Machine("PC-GLOWNY", tagsKnown: false, available: false), Ask("bielik"), checkMemory: false, main: true));
        var mainUnknown = Machine("PC-GLOWNY", tagsKnown: false);
        Assert.Same(mainUnknown, ComputeRouter.Pick([mainUnknown, Machine("PC-DRUGI")], Ask("bielik"), 5));
    }

    [Fact]
    public void Domyslny_UstawionyModelPodNazwaZOllamy_ListaPytajacegoGoNieZmienia()
    {
        string[] installed = ["bielik:latest", "qwen3.5:9b-q4_K_M"];
        var machine = Machine("PC-TEN", local: true, installed: installed, defaultModel: "qwen3.5:9b");
        Assert.Equal("qwen3.5:9b-q4_K_M", ComputeRouter.ResolveDefault(machine, ["bielik"]));

        // Ustawiony, ale niezainstalowany: nic (brama zgłasza błąd), bez cichej zamiany na inny model.
        Assert.Null(ComputeRouter.ResolveDefault(Machine("PC-TEN", local: true, installed: installed, defaultModel: "mistral-small:24b"), ["bielik"]));

        // Lista modeli nieznana: nazwa z ustawień.
        Assert.Equal("qwen3.5:9b", ComputeRouter.ResolveDefault(Machine("PC-TEN", local: true, tagsKnown: false, defaultModel: "qwen3.5:9b"), []));
        Assert.Equal("qwen3.5:9b", ComputeRouter.ResolveDefault(Machine("PC-DRUGI", tagsKnown: false, allowed: ["bielik"], defaultModel: "qwen3.5:9b"), []));
    }

    [Fact]
    public void Domyslny_BezUstawienia_PierwszyZListyPytajacegoPotemWczytany()
    {
        string[] installed = ["bielik:latest", "gemma4:12b", "qwen3.5:9b-q4_K_M"];
        var machine = Machine("PC-TEN", local: true, installed: installed, loaded: ["qwen3.5:9b-q4_K_M"]);
        Assert.Equal("gemma4:12b", ComputeRouter.ResolveDefault(machine, ["mistral", "gemma4", "bielik"]));
        Assert.Equal("bielik:latest", ComputeRouter.ResolveDefault(machine, ["bielik", "gemma4"]));
        Assert.Equal("qwen3.5:9b-q4_K_M", ComputeRouter.ResolveDefault(machine, []));
        Assert.Equal("qwen3.5:9b-q4_K_M", ComputeRouter.ResolveDefault(machine, ["mistral"]));
        Assert.Null(ComputeRouter.ResolveDefault(Machine("PC-TEN", local: true, installed: installed), ["mistral"]));
        Assert.Null(ComputeRouter.ResolveDefault(Machine("PC-TEN", local: true, tagsKnown: false, loaded: ["bielik:latest"]), ["bielik"]));

        Assert.True(ComputeRouter.HasLoaded(machine, Ask("domyslny")));
        Assert.True(ComputeRouter.HasLoaded(machine, Ask("qwen3.5:9b-q4_K_M")));
        Assert.False(ComputeRouter.HasLoaded(machine, Ask("qwen3.5:9b"))); // nazwa wprost: dokładna
        Assert.False(ComputeRouter.HasLoaded(machine, Ask("qwen3.5:4b")));
        Assert.False(ComputeRouter.HasLoaded(machine, Ask("domyslny", null, "bielik")));
    }

    [Fact]
    public void Domyslny_InnyKomputer_TylkoModeleDozwolone()
    {
        var remote = Machine("PC-DRUGI", installed: ["bielik:latest", "gemma4:12b"], allowed: ["bielik"], loaded: ["gemma4:12b"]);
        Assert.Equal("bielik:latest", ComputeRouter.ResolveDefault(remote, ["gemma4:12b", "bielik"]));
        Assert.Null(ComputeRouter.ResolveDefault(remote, ["gemma4:12b"])); // wczytany, ale niedozwolony
    }

    [Theory]
    [InlineData("NVIDIA GeForce RTX 4060 (8 GB)", 8.0)]
    [InlineData("NVIDIA GeForce RTX 4060 Ti (15,6 GB)", 15.6)]
    [InlineData("RTX 4090, 24 GB", 24.0)]
    [InlineData("RTX 3060 12GB", 12.0)]
    [InlineData("Quadro 7.5 gb", 7.5)]
    [InlineData("NVIDIA GeForce RTX 4060", null)]
    [InlineData("karta 0 GB", null)]
    [InlineData(null, null)]
    public void Karta_PamiecZOpisu(string? gpu, double? expected)
        => Assert.Equal(expected, ComputeRouter.ParseGpuGb(gpu));

    // ---------------------------------------------------------------- stan innego komputera

    [Fact]
    public async Task Router_StanInnegoKomputera_InfoILista_PamietaDwieSekundy()
    {
        var net = new FakeNetwork();
        net.Add(SecondUrl, new PeerInfo
        {
            Computer = "PC-DRUGI", Sharing = true, Running = 1, Waiting = 2, Slots = 2, BusySeconds = 7, Gpu = "NVIDIA GeForce RTX 3090 (24 GB)",
            MaxContext = 32768, DefaultModel = "bielik", Models = ["bielik"], Loaded = ["bielik:latest"],
        }).Has("bielik:latest", 7).Has("gemma4:12b", 8);
        using var http = new HttpClient(net, disposeHandler: false);
        var router = new ComputeRouter(http);
        var target = new ComputeTarget(SecondUrl + "/", "drugi");

        var state = await router.RemoteAsync(target, CancellationToken.None);
        Assert.Equal("PC-DRUGI", state.Name); // nazwa z /lokalneai/info, nie z listy
        Assert.Equal(SecondUrl, state.Url);
        Assert.False(state.IsLocal);
        Assert.True(state.Available);
        Assert.Null(state.Problem);
        Assert.Equal((1, 2, 2, 7, 32768), (state.Running, state.Waiting, state.Slots, state.BusySeconds, state.MaxContext));
        Assert.Equal(24, state.VramGb!.Value, 3); // z opisu karty, gdy brama nie podała pamiec_karty_gb
        Assert.Equal("bielik", state.DefaultModel);
        Assert.Equal(["bielik"], state.Allowed);
        Assert.Equal(["bielik:latest", "gemma4:12b"], state.Installed!.Select(m => m.Name));
        Assert.Equal((long)(7 * GiB), state.Installed![0].Size);
        Assert.Equal(["bielik:latest"], state.Loaded);
        Assert.Equal(["GET /lokalneai/info", "GET /api/tags"], net.Routes());

        // W ciągu 2 s z pamięci; wysłane zapytanie liczy się od razu do obciążenia.
        Assert.Equal(3, (await router.RemoteAsync(target, CancellationToken.None)).Load);
        router.Enter(SecondUrl);
        var busy = await router.RemoteAsync(target, CancellationToken.None);
        Assert.Equal(1, busy.InFlight);
        Assert.Equal(2, net.Calls.Count);

        // Koniec zapytania: następny wybór czyta stan od nowa (lista modeli ważna 2 min).
        router.Leave(SecondUrl);
        var fresh = await router.RemoteAsync(target, CancellationToken.None);
        Assert.Equal(0, fresh.InFlight);
        Assert.Equal(["GET /lokalneai/info", "GET /api/tags", "GET /lokalneai/info"], net.Routes());
    }

    [Fact]
    public async Task Router_KomputerNieUdostepniaNieJestBramaAlboNieOdpowiada_Niedostepny()
    {
        var net = new FakeNetwork();
        net.Add(SecondUrl, new PeerInfo { Computer = "PC-DRUGI", Sharing = false }).Has("bielik:latest");
        net.Add(ThirdUrl); // zwykła Ollama albo inny program: /lokalneai/info daje 404
        using var http = new HttpClient(net, disposeHandler: false);
        var router = new ComputeRouter(http);

        var notSharing = await router.RemoteAsync(new ComputeTarget(SecondUrl), CancellationToken.None);
        Assert.False(notSharing.Available);
        Assert.Equal("nie udostępnia modelu", notSharing.Problem);
        Assert.Null(notSharing.Installed);
        Assert.DoesNotContain(net.Calls, c => c.Path == "/api/tags"); // bez udostępniania nie pyta o modele

        var notGateway = await router.RemoteAsync(new ComputeTarget(ThirdUrl), CancellationToken.None);
        Assert.False(notGateway.Available);
        Assert.Equal("nie odpowiada jak brama LokalneAI", notGateway.Problem);
        Assert.Equal("pc-trzeci", notGateway.Name); // bez nazwy na liście — host z adresu

        var offline = await router.RemoteAsync(new ComputeTarget("https://pc-wylaczony:11435", "PC-WYLACZONY"), CancellationToken.None);
        Assert.False(offline.Available);
        Assert.Equal("PC-WYLACZONY", offline.Name);
        Assert.Contains("pc-wylaczony", offline.Problem);
    }

    [Fact]
    public async Task Router_ListaModeliOllamy_NazwyIRozmiary_SmieciToNull()
    {
        static async Task<IReadOnlyList<InstalledModel>?> Tags(HttpResponseMessage response)
        {
            using var http = new HttpClient(new FakeHandler(_ => response));
            return await ComputeRouter.ReadTagsAsync(http, LocalOllama + "/", TimeSpan.FromSeconds(5), CancellationToken.None);
        }

        var models = await Tags(FakeHandler.Json("""{"models":[{"name":"bielik:latest","size":123},{"name":""},{"size":5},"x",{"name":"gemma4:12b"}]}"""));
        Assert.Equal([new InstalledModel("bielik:latest", 123), new InstalledModel("gemma4:12b", 0)], models!);
        Assert.Empty((await Tags(FakeHandler.Json("""{"inne":1}""")))!);
        Assert.Null(await Tags(FakeHandler.Json("to nie JSON")));
        Assert.Null(await Tags(FakeHandler.Json("""{"error":"x"}""", HttpStatusCode.InternalServerError)));
    }

    // ---------------------------------------------------------------- brama: model domyślny z tego PC

    [Theory]
    [InlineData("domyslny")]
    [InlineData("Domyślny")]
    public async Task Brama_DomyslnyZTegoPc_ModelZUstawienIStalyKontekst(string alias)
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest").Has("qwen3.5:9b-q4_K_M");
        await using var gateway = new GatewayServer(Options(net) with { PreferredModel = "qwen3.5:9b", MaxContextForOthers = 8192 });
        await gateway.StartAsync();
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat",
            $$$"""{"model":"{{{alias}}}","messages":[],"options":{"num_ctx":4096,"temperature":0.2}}"""));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("PC-TEN", ComputedBy(answer));
        var sent = Assert.Single(net.Calls, c => c.Path == "/api/chat").Json;
        Assert.Equal("qwen3.5:9b-q4_K_M", (string?)sent["model"]);
        Assert.Equal(8192, (int?)sent["options"]?["num_ctx"]);
        Assert.Equal(0.2, (double?)sent["options"]?["temperature"]);
    }

    [Fact]
    public async Task Brama_DomyslnyZaDuzyKontekst_Blad400()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("qwen3.5:9b-q4_K_M");
        await using var gateway = new GatewayServer(Options(net) with { PreferredModel = "qwen3.5:9b", MaxContextForOthers = 8192 });
        await gateway.StartAsync();
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", """{"model":"domyslny","messages":[],"options":{"num_ctx":32768}}"""));
        Assert.Equal(HttpStatusCode.BadRequest, answer.StatusCode);
        var text = await answer.Content.ReadAsStringAsync();
        Assert.Contains("Model domyślny na PC-TEN liczy ze stałym kontekstem 8192 tokenów", text);
        Assert.Contains("chce 32768", text);
        Assert.DoesNotContain(net.Calls, c => c.Path == "/api/chat");
    }

    [Fact]
    public async Task Brama_DomyslnyBezUstawienia_ModelZListyPytajacegoAlboWczytany()
    {
        var net = new FakeNetwork();
        var ollama = net.Add(LocalOllama).Has("bielik:latest").Has("qwen3.5:9b-q4_K_M");
        await using var gateway = new GatewayServer(Options(net));
        await gateway.StartAsync();
        using var http = new HttpClient();

        using (var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("domyslny"), preferred: ["gemma4:12b", "bielik"])))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        var sent = Assert.Single(net.Calls, c => c.Path == "/api/chat").Json;
        Assert.Equal("bielik:latest", (string?)sent["model"]);
        Assert.Equal(16384, (int?)sent["options"]?["num_ctx"]);

        // Bez listy pytającego: model, który już jest w pamięci karty.
        ollama.Loaded.Add("qwen3.5:9b-q4_K_M");
        using (var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("domyslny"))))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        Assert.Equal("qwen3.5:9b-q4_K_M", (string?)net.Calls.Last(c => c.Path == "/api/chat").Json["model"]);
    }

    [Fact]
    public async Task Brama_DomyslnyNicDoWyboru_Blad400()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest");
        await using var gateway = new GatewayServer(Options(net));
        await gateway.StartAsync();
        using var http = new HttpClient();

        using (var none = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("domyslny"), preferred: ["gemma4:12b"])))
        {
            Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
            var text = await none.Content.ReadAsStringAsync();
            Assert.Contains("PC-TEN nie ma ustawionego modelu domyślnego ani żadnego z modeli z listy pytającego (gemma4:12b)", text);
        }

        await gateway.ApplyAsync(gateway.Options with { PreferredModel = "mistral-small:24b" });
        using (var missing = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("domyslny"), preferred: ["bielik"])))
        {
            Assert.Equal(HttpStatusCode.BadRequest, missing.StatusCode);
            Assert.Contains("Model domyślny komputera PC-TEN (mistral-small:24b) nie jest zainstalowany", await missing.Content.ReadAsStringAsync());
        }

        Assert.DoesNotContain(net.Calls, c => c.Path == "/api/chat");
    }

    // ---------------------------------------------------------------- brama: goście i modele dozwolone

    [Fact]
    public async Task Gosc_ModelSpozaListyDozwolonych_Blad400_DozwolonyLiczy()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest").Has("gemma4:12b");
        await using var gateway = new GatewayServer(Options(net) with
        {
            LoopbackCountsAsLan = true, ShareOnLan = true, GuestPassword = Haslo, AllowedModels = ["bielik"],
        });
        await gateway.StartAsync();
        using var guest = new HttpClient(new GatewayTrust(passwordFor: _ => Haslo).CreateHandler());

        using (var refused = await guest.SendAsync(Post(gateway.LanUrl + "/api/chat", Chat("gemma4:12b"))))
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            var text = await refused.Content.ReadAsStringAsync();
            Assert.Contains("PC-TEN liczy innym komputerom tylko modele: bielik", text);
            Assert.Contains("gemma4:12b", text);
        }

        Assert.DoesNotContain(net.Calls, c => c.Path == "/api/chat");
        using var allowed = await guest.SendAsync(Post(gateway.LanUrl + "/api/chat", Chat("bielik:latest")));
        Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);
        var sent = Assert.Single(net.Calls, c => c.Path == "/api/chat");
        Assert.Equal("bielik:latest", (string?)sent.Json["model"]);
        Assert.Equal("5m", (string?)sent.Json["keep_alive"]);
        Assert.Equal(16384, (int?)sent.Json["options"]?["num_ctx"]); // gość bez num_ctx liczy z kontekstem tego PC
        Assert.False(sent.HasPassword); // hasło gościa zostaje na bramie
    }

    [Fact]
    public async Task Gosc_ModelDomyslny_UstawionyAlboDozwolonyZListyPytajacego()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest").Has("gemma4:12b").Has("qwen3.5:9b-q4_K_M").Loaded.Add("gemma4:12b");
        await using var gateway = new GatewayServer(Options(net) with
        {
            LoopbackCountsAsLan = true, ShareOnLan = true, GuestPassword = Haslo, AllowedModels = ["bielik"], PreferredModel = "qwen3.5:9b",
            MaxContextForOthers = 8192,
        });
        await gateway.StartAsync();
        using var guest = new HttpClient(new GatewayTrust(passwordFor: _ => Haslo).CreateHandler());

        // Model domyślny tego PC — choć nie ma go na liście dozwolonych.
        using (var answer = await guest.SendAsync(Post(gateway.LanUrl + "/api/chat", Chat("domyslny"), preferred: ["bielik"])))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.Equal("PC-TEN", ComputedBy(answer));
        }

        var first = net.Calls.Last(c => c.Path == "/api/chat").Json;
        Assert.Equal("qwen3.5:9b-q4_K_M", (string?)first["model"]);
        Assert.Equal(8192, (int?)first["options"]?["num_ctx"]);
        Assert.Equal("5m", (string?)first["keep_alive"]);
        using (var byName = await guest.SendAsync(Post(gateway.LanUrl + "/api/chat", Chat("qwen3.5:9b-q4_K_M"))))
        {
            Assert.Equal(HttpStatusCode.OK, byName.StatusCode);
        }

        // Bez modelu domyślnego: pierwszy dozwolony z listy pytającego; niedozwolonego nie bierze nawet z pamięci karty.
        await gateway.ApplyAsync(gateway.Options with { PreferredModel = null });
        using (var answer = await guest.SendAsync(Post(gateway.LanUrl + "/api/chat", Chat("domyslny"), preferred: ["gemma4:12b", "bielik"])))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        Assert.Equal("bielik:latest", (string?)net.Calls.Last(c => c.Path == "/api/chat").Json["model"]);
        using (var refused = await guest.SendAsync(Post(gateway.LanUrl + "/api/chat", Chat("domyslny"), preferred: ["gemma4:12b"])))
        {
            Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            Assert.Contains("nie ma ustawionego modelu domyślnego", await refused.Content.ReadAsStringAsync());
        }

        Assert.Equal(3, net.Calls.Count(c => c.Path == "/api/chat"));
    }

    // ---------------------------------------------------------------- brama: wybór komputera

    [Fact]
    public async Task Wybor_Brama_GlownyWolny_LiczyGlownyZNaglowkiemPrzekazane()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest");
        net.Add(MainUrl, Info("PC-GLOWNY")).Has("bielik:latest");
        net.Add(SecondUrl, Info("PC-DRUGI", loaded: ["bielik:latest"])).Has("bielik:latest");
        await using var gateway = new GatewayServer(Routing(net, useThisComputer: true, SecondUrl));
        await gateway.StartAsync();
        var activity = Watch(gateway);
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik"), program: "Code: tekla"));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("PC-GLOWNY", ComputedBy(answer));
        var sent = Assert.Single(net.Calls, c => c.Path == "/api/chat");
        Assert.Equal(Host(MainUrl), sent.Authority);
        Assert.Equal("1", sent.Forwarded);
        Assert.Equal("PC-TEN", GatewayHeaders.Decode(sent.Computer));
        Assert.Equal("Code: tekla", GatewayHeaders.Decode(sent.Program));
        Assert.Empty(activity);
    }

    [Fact]
    public async Task Wybor_Brama_GlownyZajetyDlugo_LiczyWolnyDrugi()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest");
        net.Add(MainUrl, Info("PC-GLOWNY", running: 1, busySeconds: 40)).Has("bielik:latest");
        net.Add(SecondUrl, Info("PC-DRUGI")).Has("bielik:latest");
        await using var gateway = new GatewayServer(Routing(net, useThisComputer: false, SecondUrl));
        await gateway.StartAsync();
        var activity = Watch(gateway);
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("PC-DRUGI", ComputedBy(answer));
        var sent = Assert.Single(net.Calls, c => c.Path == "/api/chat");
        Assert.Equal(Host(SecondUrl), sent.Authority);
        Assert.Equal("1", sent.Forwarded);
        Assert.Contains(activity, a => a.Contains("PC-GLOWNY zajęty (liczy 1, czeka 0) — liczy PC-DRUGI"));
        Assert.Empty(net.To(LocalOllama)); // „ten komputer” odznaczony: ani sprawdzany, ani używany
    }

    [Fact]
    public async Task Wybor_Brama_GlownyZajetyKrotko_CzekaNaGlownyGdyDrugiMusiWczytacModel()
    {
        var net = new FakeNetwork();
        net.Add(MainUrl, Info("PC-GLOWNY", running: 1, busySeconds: 2)).Has("bielik:latest");
        net.Add(SecondUrl, Info("PC-DRUGI")).Has("bielik:latest");
        await using var gateway = new GatewayServer(Routing(net, useThisComputer: false, SecondUrl));
        await gateway.StartAsync();
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
        Assert.Equal("PC-GLOWNY", ComputedBy(answer));
        Assert.Equal(Host(MainUrl), Assert.Single(net.Calls, c => c.Path == "/api/chat").Authority);
    }

    [Fact]
    public async Task Wybor_Brama_DrugiZWczytanymModelemZamiastCzekaniaNaGlowny()
    {
        var net = new FakeNetwork();
        net.Add(MainUrl, Info("PC-GLOWNY", running: 1, busySeconds: 2)).Has("bielik:latest");
        net.Add(SecondUrl, Info("PC-DRUGI", loaded: ["bielik:latest"])).Has("bielik:latest");
        await using var gateway = new GatewayServer(Routing(net, useThisComputer: false, SecondUrl));
        await gateway.StartAsync();
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
        Assert.Equal("PC-DRUGI", ComputedBy(answer));
        Assert.Equal(Host(SecondUrl), Assert.Single(net.Calls, c => c.Path == "/api/chat").Authority);
    }

    [Fact]
    public async Task Wybor_Brama_TenKomputerZamiastZajetegoGlownego()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest", 4);
        net.Add(MainUrl, Info("PC-GLOWNY", running: 1, waiting: 2, busySeconds: 60)).Has("bielik:latest");
        await using var gateway = new GatewayServer(Routing(net, useThisComputer: true));
        await gateway.StartAsync();
        var activity = Watch(gateway);
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("PC-TEN", ComputedBy(answer));
        var sent = Assert.Single(net.Calls, c => c.Path == "/api/chat");
        Assert.Equal(Host(LocalOllama), sent.Authority);
        Assert.Null(sent.Forwarded); // do Ollamy tego PC bez nagłówków bramy
        Assert.Contains(activity, a => a.Contains("PC-GLOWNY zajęty (liczy 1, czeka 2) — liczy PC-TEN"));
    }

    [Fact]
    public async Task Wybor_Brama_GlownyNiedostepny_LiczyDrugi()
    {
        var net = new FakeNetwork(); // komputera głównego nie ma w sieci
        net.Add(SecondUrl, Info("PC-DRUGI")).Has("bielik:latest");
        await using var gateway = new GatewayServer(Routing(net, useThisComputer: false, SecondUrl));
        await gateway.StartAsync();
        var activity = Watch(gateway);
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("PC-DRUGI", ComputedBy(answer));
        Assert.Contains(activity, a => a.Contains("PC-GLOWNY —") && a.Contains("liczy PC-DRUGI"));
    }

    [Fact]
    public async Task Wybor_Brama_DrugiNieUdostepniaTrzeciBezModelu_ZostajeGlowny()
    {
        var net = new FakeNetwork();
        net.Add(MainUrl, Info("PC-GLOWNY", running: 1, busySeconds: 60)).Has("bielik:latest");
        net.Add(SecondUrl, Info("PC-DRUGI", sharing: false, loaded: ["bielik:latest"])).Has("bielik:latest");
        net.Add(ThirdUrl, Info("PC-TRZECI")).Has("gemma4:12b");
        await using var gateway = new GatewayServer(Routing(net, useThisComputer: false, SecondUrl, ThirdUrl));
        await gateway.StartAsync();
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
        Assert.Equal("PC-GLOWNY", ComputedBy(answer));
        Assert.Equal(Host(MainUrl), Assert.Single(net.Calls, c => c.Path == "/api/chat").Authority);
        Assert.DoesNotContain(net.To(SecondUrl), c => c.Path == "/api/tags");
    }

    [Fact]
    public async Task Wybor_Brama_ModelDomyslnyIdzieDalejBezZmianZListaPytajacego()
    {
        var net = new FakeNetwork();
        net.Add(MainUrl, Info("PC-GLOWNY", running: 1, busySeconds: 60)).Has("bielik:latest");
        net.Add(SecondUrl, Info("PC-DRUGI", defaultModel: "qwen3.5:9b")).Has("qwen3.5:9b-q4_K_M");
        // Model domyślny tego PC nie ma znaczenia, gdy liczy inny komputer.
        await using var gateway = new GatewayServer(Routing(net, useThisComputer: false, SecondUrl) with { PreferredModel = "bielik" });
        await gateway.StartAsync();
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("domyslny"), preferred: ["bielik"]));
        Assert.Equal("PC-DRUGI", ComputedBy(answer));
        var sent = Assert.Single(net.Calls, c => c.Path == "/api/chat");
        Assert.Equal(Host(SecondUrl), sent.Authority);
        Assert.Equal("domyslny", (string?)sent.Json["model"]); // model domyślny zamienia komputer, który liczy
        Assert.Null(sent.Json["options"]);
        Assert.Equal(GatewayModels.EncodeList(["bielik"]), sent.Preferred);
    }

    [Fact]
    public async Task Wybor_Brama_TenKomputerZajety_DrugiZWczytanymModelem()
    {
        var net = new FakeNetwork();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var local = net.Add(LocalOllama).Has("bielik:latest");
        local.ChatGate = gate;
        net.Add(SecondUrl, Info("PC-DRUGI", loaded: ["bielik:latest"])).Has("bielik:latest");
        await using var gateway = new GatewayServer(Options(net) with { Targets = [new(SecondUrl, "PC-DRUGI")] });
        await gateway.StartAsync();
        using var http = new HttpClient();

        try
        {
            var first = http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
            await local.ChatEntered.Task.WaitAsync(Limit); // pierwsze liczy się na tym PC

            using (var second = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik"))).WaitAsync(Limit))
            {
                Assert.Equal(HttpStatusCode.OK, second.StatusCode);
                Assert.Equal("PC-DRUGI", ComputedBy(second));
            }

            gate.SetResult();
            using var firstAnswer = await first.WaitAsync(Limit);
            Assert.Equal("PC-TEN", ComputedBy(firstAnswer));
        }
        finally
        {
            gate.TrySetResult();
        }

        Assert.Single(net.To(LocalOllama), c => c.Path == "/api/chat");
        Assert.Single(net.To(SecondUrl), c => c.Path == "/api/chat");
    }

    [Fact]
    public async Task Wybor_Brama_TenKomputerZajetyKrotko_CzekaGdyDrugiMusiWczytacModel()
    {
        var net = new FakeNetwork();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var local = net.Add(LocalOllama).Has("bielik:latest");
        local.ChatGate = gate;
        net.Add(SecondUrl, Info("PC-DRUGI")).Has("bielik:latest");
        await using var gateway = new GatewayServer(Options(net) with { Targets = [new(SecondUrl, "PC-DRUGI")] });
        await gateway.StartAsync();
        var activity = Watch(gateway);
        var waiting = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        gateway.Queue.Changed += (_, _) =>
        {
            if (gateway.Queue.Snapshot().Any(i => i.State == QueueState.Waiting))
            {
                waiting.TrySetResult();
            }
        };
        using var http = new HttpClient();

        try
        {
            var first = http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
            await local.ChatEntered.Task.WaitAsync(Limit);
            var second = http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
            await waiting.Task.WaitAsync(Limit); // drugie czeka w kolejce tego PC
            Assert.DoesNotContain(net.Calls, c => c.Path == "/api/chat" && c.Authority == Host(SecondUrl));

            gate.SetResult();
            using var firstAnswer = await first.WaitAsync(Limit);
            using var secondAnswer = await second.WaitAsync(Limit);
            Assert.Equal("PC-TEN", ComputedBy(firstAnswer));
            Assert.Equal("PC-TEN", ComputedBy(secondAnswer));
        }
        finally
        {
            gate.TrySetResult();
        }

        Assert.Equal(2, net.To(LocalOllama).Count(c => c.Path == "/api/chat"));
        Assert.Empty(activity);
    }

    [Theory]
    [InlineData(false, false)] // liczy ten komputer, bez listy
    [InlineData(true, false)] // liczy inny komputer, „ten komputer” odznaczony
    [InlineData(true, true)] // jak wyżej, a na liście jeszcze raz ten sam komputer główny
    public async Task Wybor_Brama_JedenKomputer_BezSprawdzaniaStanu(bool remoteMain, bool duplicateTarget)
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest");
        net.Add(MainUrl, Info("PC-GLOWNY")).Has("bielik:latest");
        var options = Options(net);
        if (remoteMain)
        {
            options = options with { RemoteUrl = MainUrl, RemoteName = "PC-GLOWNY", UseThisComputer = false };
        }

        if (duplicateTarget)
        {
            options = options with { Targets = [new("HTTPS://PC-GLOWNY:11435/", "jeszcze raz")] };
        }

        await using var gateway = new GatewayServer(options);
        await gateway.StartAsync();
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal(["POST /api/chat"], net.Routes());
        Assert.Equal(Host(remoteMain ? MainUrl : LocalOllama), net.Calls[0].Authority);
    }

    [Fact]
    public async Task Wybor_Brama_ZapytaniePrzekazaneLiczyTenKomputerBezSprawdzania()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest");
        net.Add(MainUrl, Info("PC-GLOWNY")).Has("bielik:latest");
        net.Add(SecondUrl, Info("PC-DRUGI")).Has("bielik:latest");
        await using var gateway = new GatewayServer(Routing(net, useThisComputer: true, SecondUrl));
        await gateway.StartAsync();
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik"), forwarded: true));
        Assert.Equal("PC-TEN", ComputedBy(answer));
        Assert.Equal(["POST /api/chat"], net.Routes());
        Assert.Equal(Host(LocalOllama), net.Calls[0].Authority);
    }

    // ---------------------------------------------------------------- brama: opis dla innych i szybkość

    [Fact]
    public async Task Info_GniazdaModelDomyslnyDozwoloneWczytaneIPamiecKarty()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("qwen3.5:9b-q4_K_M").Loaded.Add("qwen3.5:9b-q4_K_M");
        await using var gateway = new GatewayServer(Options(net) with
        {
            Parallel = 2, PreferredModel = " qwen3.5:9b ", AllowedModels = ["bielik", "qwen3.5:9b"], MaxContextForOthers = 8192,
            GpuDescription = "NVIDIA GeForce RTX 4060 Ti (15,6 GB)",
        });
        await gateway.StartAsync();
        using var http = new HttpClient();

        var json = await http.GetStringAsync(gateway.LocalUrl + "/lokalneai/info");
        var info = PeerInfo.Parse(json)!;
        Assert.Equal("PC-TEN", info.Computer);
        Assert.Equal(2, info.Slots);
        Assert.Equal(0, info.BusySeconds);
        Assert.Equal(8192, info.MaxContext);
        Assert.Equal("qwen3.5:9b", info.DefaultModel);
        Assert.Equal(["bielik", "qwen3.5:9b"], info.Models);
        Assert.Equal(["qwen3.5:9b-q4_K_M"], info.Loaded);
        Assert.Equal(15.6, info.VramGb!.Value, 3);
        Assert.Null(info.Speed);
        foreach (var field in new[] { "\"gniazda\":2", "\"liczy_od_s\":0", "\"model_domyslny\":\"qwen3.5:9b\"", "\"modele\":[\"bielik\",\"qwen3.5:9b\"]",
            "\"wczytane\":[\"qwen3.5:9b-q4_K_M\"]", "\"pamiec_karty_gb\":15.6" })
        {
            Assert.Contains(field, json);
        }

        // Bez ustawień: model domyślny i lista dozwolonych puste (wszystkie modele).
        await gateway.ApplyAsync(gateway.Options with { PreferredModel = "  ", AllowedModels = [] });
        var plain = gateway.DescribeSelf();
        Assert.Null(plain.DefaultModel);
        Assert.Null(plain.Models);
    }

    [Fact]
    public async Task Info_SzybkoscPisaniaPoOdpowiedziTegoPc()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest");
        await using var gateway = new GatewayServer(Options(net));
        await gateway.StartAsync();
        using var http = new HttpClient();

        Assert.Null(gateway.DescribeSelf().Speed);
        using (var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik"))))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            await answer.Content.ReadAsStringAsync();
        }

        var info = PeerInfo.Parse(await http.GetStringAsync(gateway.LocalUrl + "/lokalneai/info"))!;
        Assert.Equal(50.0, info.Speed); // 120 tokenów w 2,4 s
    }

    [Fact]
    public void Info_ZajetyDopieroGdyWszystkieGniazdaZajete_StaraBramaMaJedno()
    {
        var info = new PeerInfo { Computer = "PC-A", Running = 1, Slots = 2 };
        Assert.False(info.IsBusy);
        Assert.Equal("wolny", info.BusyText);
        info.Waiting = 1;
        Assert.True(info.IsBusy);
        Assert.Equal("zajęty (liczy 1, czeka 1)", info.BusyText);
        info.BusySeconds = 42;
        Assert.Equal("zajęty (liczy 1, czeka 1, od 42 s)", info.BusyText);

        var old = PeerInfo.Parse("""{"program":"LokalneAI","komputer":"PC-STARY","udostepnia":true,"liczy":1,"czeka":0}""")!;
        Assert.Equal(1, old.Slots);
        Assert.Equal(0, old.BusySeconds);
        Assert.Null(old.DefaultModel);
        Assert.Null(old.Models);
        Assert.Null(old.Loaded);
        Assert.Null(old.VramGb);
        Assert.True(old.IsBusy);
    }

    [Fact]
    public void KoniecOdpowiedzi_SzybkoscPisaniaZOllamy_BezCzasuCzytaniaPromptu()
    {
        static double? Speed(params string[] parts)
        {
            var tail = new ResponseTail();
            foreach (var part in parts)
            {
                tail.Append(Encoding.UTF8.GetBytes(part));
            }

            return tail.ReadSpeed();
        }

        // 120 tokenów w 2,4 s = 50 na sekundę; czas czytania promptu (przed polem albo za nim) się nie liczy.
        Assert.Equal(50, Speed(
            """{"message":{"content":"Dzień"},"done":false}""" + "\n",
            """{"done":true,"prompt_eval_count":3462,"prompt_eval_duration":3800000000,"eval_count":120,"eval_duration":2400000000}""" + "\n")!.Value, 6);
        Assert.Equal(50, Speed("""{"done":true,"eval_count":120,"eval_duration":2400000000,"prompt_eval_duration":100}""")!.Value, 6);
        Assert.Equal(32, Speed("""{"done":true,"eval_count":16,"eval_duration":500000000}""")!.Value, 6);

        Assert.Null(Speed("""{"done":true,"eval_count":15,"eval_duration":500000000}""")); // poniżej 16 tokenów — za mało do pomiaru
        Assert.Null(Speed("""{"done":true,"eval_count":120,"eval_duration":0}"""));
        Assert.Null(Speed("""{"done":true,"eval_count":120}"""));
        Assert.Null(Speed("""{"message":{"content":"\"eval_count\": 500, \"eval_duration\": 1"},"done":false}""")); // treść, nie liczby Ollamy
        Assert.Null(Speed("""{"choices":[],"usage":{"prompt_tokens":120,"completion_tokens":70}}""")); // API OpenAI nie podaje czasu
    }

    // ---------------------------------------------------------------- poprawki po przeglądzie bezpieczeństwa (2026-11-26)

    [Theory]
    [InlineData("""{"Model":"gemma4:12b","messages":[]}""", "Model")]
    [InlineData("""{"model":"bielik","MODEL":"gemma4:12b"}""", "MODEL")]
    [InlineData("""{"model":"bielik","Options":{"num_ctx":262144}}""", "Options")]
    [InlineData("""{"model":"bielik","keep_alive":"1m","Keep_Alive":-1}""", "Keep_Alive")]
    [InlineData("""{"model":"bielik","optionſ":{"num_ctx":262144}}""", "optionſ")] // Ollama (Go) zwija „ſ” do „s”
    [InlineData("""{"model":"bielik","Keep_alive":-1}""", "eep_alive")] // i znak kelwina do „k”
    [InlineData("""{"model":"bielik","model":"gemma4:12b"}""", "dwa razy")]
    [InlineData("""{"model":"bielik","options":{"num_ctx":1,"num_ctx":262144}}""", "dwa razy")]
    [InlineData("""[1,2]""", "obiektem JSON")]
    [InlineData("""{"model":""", "obiektem JSON")]
    public void Tresc_PolaInnaPisowniaAlboPowtorzone_Blad(string body, string expected)
    {
        var error = GatewayServer.ParseBody(Encoding.UTF8.GetBytes(body), out var json);
        Assert.Contains(expected, error);
        Assert.Null(json);
    }

    [Fact]
    public void Tresc_ZwykleZapytanieSieCzyta_PolaWGlebiNieSaSprawdzane()
    {
        var error = GatewayServer.ParseBody(
            Encoding.UTF8.GetBytes("""{"model":"bielik","messages":[{"role":"user","content":"Cześć","Uwaga":1}],"options":{"num_ctx":8192},"keep_alive":"5m","max_tokens":5}"""),
            out var json);
        Assert.Null(error);
        Assert.Equal("bielik", (string?)json!["model"]);
        Assert.Equal(8192, (int?)json["options"]?["num_ctx"]);
    }

    [Fact]
    public async Task Tresc_Brama_GoscIProgramZTegoPcNieObejdaLimitowPisowniaPol()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest").Has("gemma4:12b");
        await using var gateway = new GatewayServer(Options(net) with
        {
            LoopbackCountsAsLan = true, ShareOnLan = true, GuestPassword = Haslo, AllowedModels = ["bielik"], MaxContextForOthers = 8192,
        });
        await gateway.StartAsync();
        using var guest = new HttpClient(new GatewayTrust(passwordFor: _ => Haslo).CreateHandler());
        using var local = new HttpClient();

        string[] tricks =
        [
            """{"Model":"gemma4:12b","messages":[]}""",
            """{"model":"bielik","MODEL":"gemma4:12b","messages":[]}""",
            """{"model":"bielik","Options":{"num_ctx":262144},"messages":[]}""",
            """{"model":"bielik","keep_alive":"1m","Keep_Alive":-1,"messages":[]}""",
            """{"model":"bielik","model":"gemma4:12b","messages":[]}""",
        ];
        foreach (var path in new[] { "/api/chat", "/v1/chat/completions" })
        {
            foreach (var trick in tricks)
            {
                using var refused = await guest.SendAsync(Post(gateway.LanUrl + path, trick));
                Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
            }
        }

        // Program z tego PC: tą samą sztuczką nie ominie blokady modeli liczonych w chmurze Ollamy.
        using (var cloudTrick = await local.SendAsync(Post(gateway.LocalUrl + "/api/chat", """{"Model":"deepseek-v3.1:671b-cloud","messages":[]}""")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, cloudTrick.StatusCode);
            Assert.Contains("małymi literami", await cloudTrick.Content.ReadAsStringAsync());
        }

        using (var cloud = await local.SendAsync(Post(gateway.LocalUrl + "/api/chat", """{"model":"deepseek-v3.1:671b-cloud","messages":[]}""")))
        {
            Assert.Equal(HttpStatusCode.Forbidden, cloud.StatusCode);
        }

        Assert.DoesNotContain(net.Calls, c => c.Path is "/api/chat" or "/v1/chat/completions");
    }

    [Fact]
    public async Task Chmura_ModelDomyslnyNieWybieraModeluZChmuryOllamy()
    {
        const string cloud = "deepseek-v3.1:671b-cloud";
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has(cloud, 0).Has("bielik:latest").Loaded.Add(cloud);
        await using var gateway = new GatewayServer(Options(net));
        await gateway.StartAsync();
        using var http = new HttpClient();

        // Lista pytającego zaczyna się od modelu z chmury: pomijany, liczy następny.
        using (var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("domyslny"), preferred: [cloud, "bielik"])))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        Assert.Equal("bielik:latest", (string?)Assert.Single(net.Calls, c => c.Path == "/api/chat").Json["model"]);

        // Tylko model z chmury na liście i w pamięci: nie ma czym liczyć.
        using (var none = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("domyslny"), preferred: [cloud])))
        {
            Assert.Equal(HttpStatusCode.BadRequest, none.StatusCode);
        }

        // Model z chmury ustawiony jako domyślny: ta sama odmowa co dla modelu wpisanego wprost.
        await gateway.ApplyAsync(gateway.Options with { PreferredModel = cloud });
        using (var refused = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("domyslny"))))
        {
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Contains("chmura Ollamy", await refused.Content.ReadAsStringAsync());
        }

        Assert.Single(net.Calls, c => c.Path == "/api/chat");
        Assert.Equal(["bielik:latest"], ComputeRouter.Offered(Machine("PC-TEN", local: true, installed: [cloud, "bielik:latest"])));
        Assert.Equal(["bielik"], ComputeRouter.Offered(Machine("PC-DRUGI", tagsKnown: false, allowed: [cloud, "bielik"])));
        Assert.Null(ComputeRouter.ResolveDefault(Machine("PC-DRUGI", tagsKnown: false, defaultModel: cloud), []));
        Assert.Null(ComputeRouter.ResolveDefault(Machine("PC-TEN", local: true, installed: [cloud], defaultModel: "deepseek-v3.1"), []));
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Router_HasloGosciaOdrzucone_NiedostepnyIPytanyRzadko(HttpStatusCode refusal)
    {
        var net = new FakeNetwork();
        var second = net.Add(SecondUrl, Info("PC-DRUGI", loaded: ["bielik:latest"])).Has("bielik:latest");
        second.TagsStatus = refusal;
        var now = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        using var http = new HttpClient(net, disposeHandler: false);
        var router = new ComputeRouter(http, () => now);
        var target = new ComputeTarget(SecondUrl, "PC-DRUGI");

        var state = await router.RemoteAsync(target, CancellationToken.None);
        Assert.False(state.Available);
        Assert.Contains("hasło gościa odrzucone", state.Problem);
        Assert.Null(state.Installed);
        Assert.False(ComputeRouter.CanServe(state, Ask(), checkMemory: true));
        var main = Machine("PC-GLOWNY", running: 1, waiting: 3, busySeconds: 600);
        Assert.Same(main, ComputeRouter.Pick([main, state], Ask(), 5)); // nigdy nie liczy tam, gdzie hasło odrzucono
        Assert.Equal(["GET /lokalneai/info", "GET /api/tags"], net.Routes());

        // Przez 5 minut nie pyta ponownie (każde pytanie to złe hasło u tamtego komputera) — także po zakończonym zapytaniu.
        now += TimeSpan.FromMinutes(4);
        router.Enter(SecondUrl);
        router.Leave(SecondUrl);
        Assert.False((await router.RemoteAsync(target, CancellationToken.None)).Available);
        Assert.Equal(2, net.Calls.Count);

        now += TimeSpan.FromMinutes(2);
        Assert.False((await router.RemoteAsync(target, CancellationToken.None)).Available);
        Assert.Equal(4, net.Calls.Count);

        // Poprawione hasło: brama zapomina odmowę (ApplyAsync, RecheckTargets) i sprawdza od razu.
        second.TagsStatus = HttpStatusCode.OK;
        router.Forget();
        var fixedState = await router.RemoteAsync(target, CancellationToken.None);
        Assert.True(fixedState.Available);
        Assert.Equal(["bielik:latest"], fixedState.Installed!.Select(m => m.Name));
    }

    [Fact]
    public async Task Router_ListaModeliChwilowoNiedostepna_PonawiaPoDziesieciuSekundach()
    {
        var net = new FakeNetwork();
        var second = net.Add(SecondUrl, Info("PC-DRUGI")).Has("bielik:latest");
        second.TagsStatus = HttpStatusCode.InternalServerError;
        var now = new DateTime(2026, 11, 26, 12, 0, 0, DateTimeKind.Utc);
        using var http = new HttpClient(net, disposeHandler: false);
        var router = new ComputeRouter(http, () => now);
        var target = new ComputeTarget(SecondUrl);

        var state = await router.RemoteAsync(target, CancellationToken.None);
        Assert.True(state.Available); // to nie odmowa hasła
        Assert.Null(state.Installed);

        now += TimeSpan.FromSeconds(3);
        await router.RemoteAsync(target, CancellationToken.None);
        Assert.Equal(["GET /lokalneai/info", "GET /api/tags", "GET /lokalneai/info"], net.Routes());

        second.TagsStatus = HttpStatusCode.OK;
        now += TimeSpan.FromSeconds(8);
        Assert.NotNull((await router.RemoteAsync(target, CancellationToken.None)).Installed);
    }

    [Fact]
    public async Task Router_JednoSprawdzanieKomputeraNaraz()
    {
        var net = new FakeNetwork();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        net.Add(SecondUrl, Info("PC-DRUGI")).Has("bielik:latest").InfoGate = gate;
        using var http = new HttpClient(net, disposeHandler: false);
        var router = new ComputeRouter(http);
        var target = new ComputeTarget(SecondUrl);

        var waiting = Enumerable.Range(0, 5).Select(_ => router.RemoteAsync(target, CancellationToken.None)).ToList();
        Assert.All(waiting, t => Assert.False(t.IsCompleted));

        // Pytający, który się rozłączył, nie przerywa sprawdzania pozostałym.
        using var gone = new CancellationTokenSource();
        var cancelled = router.RemoteAsync(target, gone.Token);
        gone.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => cancelled);

        gate.SetResult();
        var states = await Task.WhenAll(waiting).WaitAsync(Limit);
        Assert.All(states, s => Assert.True(s.Available));
        Assert.Single(net.Calls, c => c.Path == "/lokalneai/info");
        Assert.Single(net.Calls, c => c.Path == "/api/tags");
    }

    [Fact]
    public async Task Wybor_Brama_GlownyWolny_PozostalychNieSprawdza()
    {
        const string offline = "https://pc-wylaczony:11435";
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest");
        net.Add(MainUrl, Info("PC-GLOWNY")).Has("bielik:latest");
        net.Add(SecondUrl, Info("PC-DRUGI")).Has("bielik:latest");
        await using var gateway = new GatewayServer(Routing(net, useThisComputer: true, SecondUrl, offline));
        await gateway.StartAsync();
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
        Assert.Equal("PC-GLOWNY", ComputedBy(answer));
        Assert.Empty(net.To(SecondUrl));
        Assert.Empty(net.To(offline));
        Assert.Empty(net.To(LocalOllama));
    }

    [Theory]
    [InlineData("PC-ODS12")]
    [InlineData("https://")]
    [InlineData("http://10.0.0.5:11435")]
    [InlineData("")]
    public async Task Wybor_Brama_ZlyWpisNaLiscieNieZatrzymujeLiczenia(string badUrl)
    {
        var net = new FakeNetwork();
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var local = net.Add(LocalOllama).Has("bielik:latest");
        net.Add(SecondUrl, Info("PC-DRUGI", loaded: ["bielik:latest"])).Has("bielik:latest");
        await using var gateway = new GatewayServer(Options(net) with { Targets = [new(badUrl, "zły wpis"), new(SecondUrl, "PC-DRUGI")] });
        await gateway.StartAsync();
        using var http = new HttpClient();

        using (var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik"))))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.Equal("PC-TEN", ComputedBy(answer));
        }

        // Ten PC zajęty: zły wpis jest pominięty, liczy następny dobry.
        local.ChatGate = gate;
        try
        {
            var first = http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
            await Task.Delay(200);
            using var second = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik"))).WaitAsync(Limit);
            Assert.Equal(HttpStatusCode.OK, second.StatusCode);
            Assert.Equal("PC-DRUGI", ComputedBy(second));
            gate.SetResult();
            using var firstAnswer = await first.WaitAsync(Limit);
        }
        finally
        {
            gate.TrySetResult();
        }
    }

    [Theory]
    [InlineData("PC-ODS12")]
    [InlineData("https://")]
    [InlineData("http://10.0.0.5:11435")]
    public async Task Wybor_Brama_ZlyAdresGlownego_CzytelnyBladANie500(string badMain)
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest");
        await using var gateway = new GatewayServer(Options(net) with { RemoteUrl = badMain, RemoteName = "PC-ZLY", UseThisComputer = false });
        await gateway.StartAsync();
        using var http = new HttpClient();

        using (var chat = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik"))))
        {
            Assert.Equal(HttpStatusCode.BadGateway, chat.StatusCode);
            var text = await chat.Content.ReadAsStringAsync();
            Assert.Contains("Adres komputera PC-ZLY", text);
            Assert.Contains("jest niepoprawny", text);
        }

        using (var tags = await http.GetAsync(gateway.LocalUrl + "/api/tags"))
        {
            Assert.Equal(HttpStatusCode.BadGateway, tags.StatusCode);
        }

        Assert.Empty(net.Calls); // nic nie wyszło nieszyfrowanym ani zgadywanym adresem

        // Z „tym komputerem” na liście: główny jest niedostępny, liczy ten PC.
        await gateway.ApplyAsync(gateway.Options with { UseThisComputer = true });
        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("PC-TEN", ComputedBy(answer));
    }

    [Fact]
    public async Task Router_ZaDuzaOdpowiedzInnegoKomputera_JakBrakOdpowiedzi()
    {
        var big = "\"" + new string('x', ComputeRouter.MaxProbeBytes + 10) + "\"";
        using (var http = new HttpClient(new FakeHandler(_ => FakeHandler.Json(big))))
        {
            var (status, body) = await ComputeRouter.GetLimitedAsync(http, SecondUrl + "/lokalneai/info", CancellationToken.None);
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Null(body);
            Assert.Null(await ComputeRouter.ReadTagsAsync(http, SecondUrl, TimeSpan.FromSeconds(5), CancellationToken.None));
            Assert.Null(await ComputeRouter.ReadLoadedAsync(http, SecondUrl, TimeSpan.FromSeconds(5), CancellationToken.None));
        }

        var net = new FakeNetwork();
        net.Add(SecondUrl).RawInfo = """{"program":"LokalneAI","komputer":"PC-DRUGI","udostepnia":true,"karta":""" + big + "}";
        using var client = new HttpClient(net, disposeHandler: false);
        var state = await new ComputeRouter(client).RemoteAsync(new ComputeTarget(SecondUrl, "PC-DRUGI"), CancellationToken.None);
        Assert.False(state.Available);
        Assert.Equal("nie odpowiada jak brama LokalneAI", state.Problem);

        var probe = await GatewayServer.ProbeAsync("http://127.0.0.1:11435", TimeSpan.FromSeconds(5), net);
        Assert.Null(probe.Info);
    }

    [Fact]
    public void Info_OpisZInnegoKomputeraJestPorzadkowany()
    {
        var models = string.Join(",", Enumerable.Range(1, 100).Select(i => $"\"m{i}\""));
        var json = $$"""
            {"program":"LokalneAI","komputer":"PC-\nZLY\r\u0007 {{new string('x', 200)}}","wersja":null,"karta":"RTX\t4090 (24 GB)","liczy":-5,"czeka":999999999,
             "gniazda":-3,"liczy_od_s":-1,"maks_kontekst":-1,"port":99999999,"pamiec_karty_gb":-8,"tokeny_na_s":-1,"temperatura":5000,"model_domyslny":"  ",
             "modele":[{{models}}],"wczytane":[null,"",{{models}}]}
            """;
        var info = PeerInfo.Parse(json)!;
        Assert.StartsWith("PC-ZLY xxx", info.Computer);
        Assert.Equal(63, info.Computer.Length);
        Assert.DoesNotContain(info.Computer, char.IsControl);
        Assert.Equal("", info.Version);
        Assert.Equal("RTX4090 (24 GB)", info.Gpu);
        Assert.Equal((0, 10_000, 1, 0, 0, 65535), (info.Running, info.Waiting, info.Slots, info.BusySeconds, info.MaxContext, info.Port));
        Assert.Null(info.VramGb);
        Assert.Null(info.Speed);
        Assert.Null(info.Temperature);
        Assert.Null(info.DefaultModel);
        Assert.Equal(PeerInfo.MaxModels, info.Models!.Count);
        Assert.Equal(PeerInfo.MaxLoaded, info.Loaded!.Count);
        Assert.Equal("m1", info.Loaded[0]);

        Assert.Null(PeerInfo.Parse("""{"program":"LokalneAI","komputer":null}"""));
        Assert.Null(PeerInfo.Parse("""{"program":"LokalneAI","komputer":"\n\t"}"""));
        Assert.Null(PeerInfo.Parse("null"));
        Assert.Null(PeerInfo.Parse($$"""{"program":"LokalneAI","komputer":"PC-A","karta":"{{new string('x', PeerInfo.MaxJsonLength)}}"}""")); // za długi opis

        // Nagłówki od innych komputerów: bez nowych linii (kolejka i dziennik w oknie).
        Assert.Equal("PC-BOdrzucono PC-A", GatewayHeaders.Decode("PC-B%0A%0DOdrzucono%20PC-A"));
        Assert.Null(GatewayHeaders.Decode("%0A%09"));
        Assert.Equal(["bielik"], GatewayModels.DecodeList("bielik,zly%0Amodel"));

        // Opis karty: długi ciąg nie zatrzymuje bramy, pamięć czytana tylko z początku opisu.
        Assert.Null(ComputeRouter.ParseGpuGb(new string('9', 200_000)));
        Assert.Null(ComputeRouter.ParseGpuGb(new string(' ', 300) + "8 GB"));
        Assert.Equal(8, ComputeRouter.ParseGpuGb(new string('x', 150) + " 8 GB"));
    }

    [Fact]
    public async Task Info_SzczegolyTylkoDlaTegoPcIZHaslemGoscia_ZleHasloLiczySieDoPrzerwy()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("qwen3.5:9b-q4_K_M").Loaded.Add("qwen3.5:9b-q4_K_M");
        await using var gateway = new GatewayServer(Options(net) with
        {
            LoopbackCountsAsLan = true, ShareOnLan = true, GuestPassword = Haslo, PreferredModel = "qwen3.5:9b", AllowedModels = ["bielik"],
        });
        await gateway.StartAsync();
        var lan = gateway.LanUrl!;
        using var local = new HttpClient();
        using (var chat = await local.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("qwen3.5:9b-q4_K_M"))))
        {
            await chat.Content.ReadAsStringAsync(); // żeby brama miała zmierzoną szybkość
        }

        static void AssertBasic(PeerInfo info, string json)
        {
            Assert.Equal("PC-TEN", info.Computer);
            Assert.True(info.Sharing);
            Assert.True(info.Secure);
            Assert.NotNull(info.Fingerprint);
            Assert.Equal((1, 16384, 8.0), (info.Slots, info.MaxContext, info.VramGb));
            Assert.Null(info.DefaultModel);
            Assert.Null(info.Models);
            Assert.Null(info.Loaded);
            Assert.Null(info.Speed);
            Assert.DoesNotContain("qwen", json);
            Assert.DoesNotContain("bielik", json);
        }

        // Bez hasła: opis podstawowy.
        using var none = new HttpClient(new GatewayTrust().CreateHandler());
        using (var basic = await none.GetAsync(lan + "/lokalneai/info"))
        {
            Assert.False(basic.Headers.Contains(GatewayHeaders.GuestAccepted));
            var json = await basic.Content.ReadAsStringAsync();
            AssertBasic(PeerInfo.Parse(json)!, json);
        }

        // Z hasłem gościa: szczegóły.
        using var good = new HttpClient(new GatewayTrust(passwordFor: _ => Haslo).CreateHandler());
        using (var detailed = await good.GetAsync(lan + "/lokalneai/info"))
        {
            Assert.Equal("1", detailed.Headers.GetValues(GatewayHeaders.GuestAccepted).Single());
            var info = PeerInfo.Parse(await detailed.Content.ReadAsStringAsync())!;
            Assert.Equal("qwen3.5:9b", info.DefaultModel);
            Assert.Equal(["bielik"], info.Models);
            Assert.Equal(["qwen3.5:9b-q4_K_M"], info.Loaded);
            Assert.Equal(50.0, info.Speed);
        }

        // Ten PC: szczegóły bez hasła. Wyszukiwanie UDP: opis podstawowy.
        Assert.Equal("qwen3.5:9b", PeerInfo.Parse(await local.GetStringAsync(gateway.LocalUrl + "/lokalneai/info"))!.DefaultModel);
        var udp = gateway.DescribeSelf(withDetails: false);
        AssertBasic(udp, udp.ToJson());
        Assert.Equal(["bielik"], gateway.DescribeSelf().Models);

        // Złe hasło przy opisie: opis podstawowy i błąd liczony do przerwy — opis nie służy do zgadywania hasła.
        for (var i = 0; i < GuestLockout.MaxFailures; i++)
        {
            using var guess = new HttpRequestMessage(HttpMethod.Get, lan + "/lokalneai/info");
            guess.Headers.Add(GatewayHeaders.Password, "zgadywane" + i);
            using var answer = await none.SendAsync(guess);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
            Assert.Equal("0", answer.Headers.GetValues(GatewayHeaders.GuestAccepted).Single());
            var json = await answer.Content.ReadAsStringAsync();
            AssertBasic(PeerInfo.Parse(json)!, json);
        }

        using (var locked = await good.GetAsync(lan + "/api/tags"))
        {
            Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        }

        using (var duringBreak = new HttpRequestMessage(HttpMethod.Get, lan + "/lokalneai/info"))
        {
            duringBreak.Headers.Add(GatewayHeaders.Password, Uri.EscapeDataString(Haslo));
            using var answer = await none.SendAsync(duringBreak);
            Assert.Equal("0", answer.Headers.GetValues(GatewayHeaders.GuestAccepted).Single()); // w czasie przerwy nawet dobre hasło nie daje szczegółów
            Assert.Null(PeerInfo.Parse(await answer.Content.ReadAsStringAsync())!.Models);
        }
    }

    [Fact]
    public async Task Haslo_OdrzuconeNieIdzieZPytaniemOOpis_OdswiezanieNieWywolujePrzerwy()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Has("bielik:latest");
        await using var gateway = new GatewayServer(Options(net) with { LoopbackCountsAsLan = true, ShareOnLan = true, GuestPassword = Haslo, PreferredModel = "bielik" });
        await gateway.StartAsync();
        var lan = gateway.LanUrl!;
        var current = "stare-haslo";
        var trust = new GatewayTrust(passwordFor: _ => current);
        using var client = new HttpClient(trust.CreateHandler());
        var key = GatewayTrust.Key(new Uri(lan));

        // Lista komputerów odświeża opis co kilka sekund: złe hasło idzie raz, potem pytanie o opis jest bez hasła.
        for (var i = 0; i < 2 * GuestLockout.MaxFailures; i++)
        {
            Assert.Null(PeerInfo.Parse(await client.GetStringAsync(lan + "/lokalneai/info"))!.DefaultModel);
        }

        Assert.True(trust.WasRejected(key, "stare-haslo"));
        Assert.False(trust.WasRejected(key, Haslo));

        // Poprawione hasło działa od razu — przerwy po złych hasłach nie było.
        current = Haslo;
        using (var tags = await client.GetAsync(lan + "/api/tags"))
        {
            Assert.Equal(HttpStatusCode.OK, tags.StatusCode);
        }

        Assert.Equal("bielik", PeerInfo.Parse(await client.GetStringAsync(lan + "/lokalneai/info"))!.DefaultModel);
        Assert.False(trust.WasRejected(key, Haslo));
    }

    [Fact]
    public async Task Wybor_Brama_KomputerONazwieOllamaNieUdajeTegoPc()
    {
        var net = new FakeNetwork();
        net.Add(MainUrl, Info("PC-GLOWNY", running: 1, busySeconds: 60)).Has("bielik:latest");
        net.Add(SecondUrl, Info("Ollama")).Has("bielik:latest");
        await using var gateway = new GatewayServer(Routing(net, useThisComputer: false, SecondUrl));
        await gateway.StartAsync();
        using var http = new HttpClient();

        using var answer = await http.SendAsync(Post(gateway.LocalUrl + "/api/chat", Chat("bielik")));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Equal("Ollama", ComputedBy(answer)); // nazwa, którą podał tamten komputer — nie „PC-TEN”
        Assert.Equal(Host(SecondUrl), Assert.Single(net.Calls, c => c.Path == "/api/chat").Authority);
    }

    [Fact]
    public async Task Wybor_Brama_ListaPytajacegoIdzieDalejOdczytanaIZakodowanaOdNowa()
    {
        var net = new FakeNetwork();
        net.Add(MainUrl, Info("PC-GLOWNY")).Has("bielik:latest");
        await using var gateway = new GatewayServer(Routing(net, useThisComputer: false));
        await gateway.StartAsync();
        using var http = new HttpClient();
        var twelve = Enumerable.Range(1, 12).Select(i => "m" + i).ToList();

        using (var raw = Post(gateway.LocalUrl + "/api/chat", Chat("domyslny")))
        {
            raw.Headers.TryAddWithoutValidation(GatewayModels.PreferredHeader, string.Join(",", twelve)); // niezakodowana, za długa lista
            using var answer = await http.SendAsync(raw);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        Assert.Equal(GatewayModels.EncodeList(twelve.Take(8)), net.Calls.Last(c => c.Path == "/api/chat").Preferred);

        using (var huge = Post(gateway.LocalUrl + "/api/chat", Chat("domyslny")))
        {
            huge.Headers.TryAddWithoutValidation(GatewayModels.PreferredHeader, new string('x', 3000));
            using var answer = await http.SendAsync(huge);
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        Assert.Null(net.Calls.Last(c => c.Path == "/api/chat").Preferred); // śmieci nie idą dalej
    }

    [Fact]
    public async Task Gosc_ListyModeliIOpisModelu_TylkoDozwoloneIDomyslny()
    {
        var net = new FakeNetwork();
        var ollama = net.Add(LocalOllama).Has("bielik:latest").Has("gemma4:12b").Has("qwen3.5:9b-q4_K_M");
        ollama.Loaded.AddRange(["gemma4:12b", "bielik:latest"]);
        await using var gateway = new GatewayServer(Options(net) with
        {
            LoopbackCountsAsLan = true, ShareOnLan = true, GuestPassword = Haslo, AllowedModels = ["bielik"], PreferredModel = "qwen3.5:9b",
        });
        await gateway.StartAsync();
        var lan = gateway.LanUrl!;
        using var guest = new HttpClient(new GatewayTrust(passwordFor: _ => Haslo).CreateHandler());
        using var local = new HttpClient();

        static List<string?> Names(string json, string list, string field)
            => JsonNode.Parse(json)![list]!.AsArray().Select(m => (string?)m![field]).ToList();

        string[] visible = ["bielik:latest", "qwen3.5:9b-q4_K_M"];
        Assert.Equal(visible, Names(await guest.GetStringAsync(lan + "/api/tags"), "models", "name"));
        Assert.Equal(["bielik:latest"], Names(await guest.GetStringAsync(lan + "/api/ps"), "models", "name"));
        Assert.Equal(visible, Names(await guest.GetStringAsync(lan + "/v1/models"), "data", "id"));

        // Ten PC widzi wszystko.
        Assert.Equal(3, Names(await local.GetStringAsync(gateway.LocalUrl + "/api/tags"), "models", "name").Count);

        // Opis modelu (Modelfile, prompt systemowy): tylko modeli dozwolonych.
        foreach (var body in new[] { """{"model":"gemma4:12b"}""", """{"name":"gemma4:12b"}""", """{"model":"bielik","name":"gemma4:12b"}""", "{}", """{"model":7}""" })
        {
            using var refused = await guest.SendAsync(Post(lan + "/api/show", body));
            Assert.Equal(HttpStatusCode.Forbidden, refused.StatusCode);
            Assert.Contains("tylko modele: bielik", await refused.Content.ReadAsStringAsync());
        }

        using (var trick = await guest.SendAsync(Post(lan + "/api/show", """{"Model":"gemma4:12b"}""")))
        {
            Assert.Equal(HttpStatusCode.BadRequest, trick.StatusCode);
        }

        Assert.DoesNotContain(net.Calls, c => c.Path == "/api/show");
        foreach (var name in visible)
        {
            using var shown = await guest.SendAsync(Post(lan + "/api/show", $$"""{"model":"{{name}}"}"""));
            Assert.Equal(HttpStatusCode.OK, shown.StatusCode);
        }

        Assert.Equal(2, net.Calls.Count(c => c.Path == "/api/show"));

        // Bez listy dozwolonych goście widzą wszystkie modele.
        await gateway.ApplyAsync(gateway.Options with { AllowedModels = [] });
        Assert.Equal(3, Names(await guest.GetStringAsync(lan + "/api/tags"), "models", "name").Count);
        using var any = await guest.SendAsync(Post(lan + "/api/show", """{"model":"gemma4:12b"}"""));
        Assert.Equal(HttpStatusCode.OK, any.StatusCode);
    }

    [Fact]
    public void Gosc_FiltrListyModeli_NieListaToNull()
    {
        static bool OnlyBielik(string name) => name.StartsWith("bielik", StringComparison.Ordinal);
        Assert.Equal("""{"models":[{"name":"bielik:latest","size":1}]}""",
            GatewayServer.FilterModelList("""{"models":[{"name":"bielik:latest","size":1},{"name":"gemma4:12b"},"śmieć",{"size":5},{"model":"gemma4:12b"}]}""", OnlyBielik));
        Assert.Equal("""{"object":"list","data":[{"id":"bielik:11b"}]}""",
            GatewayServer.FilterModelList("""{"object":"list","data":[{"id":"gemma4:12b"},{"id":"bielik:11b"}]}""", OnlyBielik));
        Assert.Equal("""{"version":"0.40.18"}""", GatewayServer.FilterModelList("""{"version":"0.40.18"}""", OnlyBielik));
        Assert.Null(GatewayServer.FilterModelList("to nie JSON", OnlyBielik));
        Assert.Null(GatewayServer.FilterModelList("[1,2]", OnlyBielik));
    }

    [Fact]
    public async Task Info_NajwyzejTrzydziesciDwaModeleDozwoloneIOsiemWczytanych()
    {
        var net = new FakeNetwork();
        net.Add(LocalOllama).Loaded.AddRange(Enumerable.Range(1, 12).Select(i => "wczytany" + i));
        await using var gateway = new GatewayServer(Options(net) with { AllowedModels = Enumerable.Range(1, 40).Select(i => "model" + i).ToList() });
        await gateway.StartAsync();
        using var http = new HttpClient();

        var info = PeerInfo.Parse(await http.GetStringAsync(gateway.LocalUrl + "/lokalneai/info"))!;
        Assert.Equal(32, info.Models!.Count);
        Assert.Equal("model32", info.Models[^1]);
        Assert.Equal(8, info.Loaded!.Count);
    }

    [Fact]
    public void Domyslny_WczytanyModelDoWektorowNieJestModelemDomyslnym()
    {
        string[] installed = ["nomic-embed-text:latest", "bielik:latest"];
        Assert.Null(ComputeRouter.ResolveDefault(Machine("PC-TEN", local: true, installed: installed, loaded: ["nomic-embed-text:latest"]), []));
        Assert.Equal("bielik:latest",
            ComputeRouter.ResolveDefault(Machine("PC-TEN", local: true, installed: installed, loaded: ["nomic-embed-text:latest", "bielik:latest"]), []));
        Assert.Equal("nomic-embed-text:latest",
            ComputeRouter.ResolveDefault(Machine("PC-TEN", local: true, installed: installed, loaded: ["nomic-embed-text:latest"]), ["nomic-embed-text"])); // wskazany wprost przez pytającego
    }

    // ---------------------------------------------------------------- pomocnicze

    private static RouteRequest Ask(string model = "bielik", int? context = null, params string[] preferred) => new(model, context, preferred);

    private static MachineState Machine(
        string name, bool local = false, bool available = true, int running = 0, int waiting = 0, int busySeconds = 0, int slots = 1, int inFlight = 0,
        double? vramGb = 24, int maxContext = 16384, string? defaultModel = null, string[]? allowed = null, string[]? loaded = null,
        string[]? installed = null, double modelGb = 6, bool tagsKnown = true)
        => new()
        {
            Name = name,
            Url = local ? null : "https://" + name.ToLowerInvariant() + ":11435",
            Available = available,
            Problem = available ? null : "nie odpowiada",
            Running = running,
            Waiting = waiting,
            Slots = slots,
            BusySeconds = busySeconds,
            InFlight = inFlight,
            VramGb = vramGb,
            MaxContext = maxContext,
            DefaultModel = defaultModel,
            Allowed = allowed,
            Installed = tagsKnown ? (installed ?? ["bielik:latest"]).Select(n => new InstalledModel(n, (long)(modelGb * GiB))).ToList() : null,
            Loaded = loaded ?? [],
        };

    private static PeerInfo Info(string computer, int running = 0, int waiting = 0, int busySeconds = 0, bool sharing = true, string? defaultModel = null, string[]? loaded = null)
        => new()
        {
            Computer = computer, Sharing = sharing, Secure = sharing, PasswordRequired = true, Running = running, Waiting = waiting, BusySeconds = busySeconds,
            Slots = 1, MaxContext = 16384, Gpu = "NVIDIA GeForce RTX 4090 (24 GB)", DefaultModel = defaultModel, Loaded = loaded?.ToList(),
        };

    private static GatewayOptions Options(FakeNetwork net) => new()
    {
        Port = 0, DiscoveryPort = 0, MachineName = "PC-TEN", UpstreamHandler = net, GpuDescription = "NVIDIA GeForce RTX 4060 (8 GB)",
    };

    /// <summary>Liczy inny komputer (<see cref="MainUrl"/>), a na liście „Gdzie liczyć” są jeszcze <paramref name="targets"/>.</summary>
    private static GatewayOptions Routing(FakeNetwork net, bool useThisComputer, params string[] targets) => Options(net) with
    {
        RemoteUrl = MainUrl, RemoteName = "PC-GLOWNY", UseThisComputer = useThisComputer,
        Targets = targets.Select(url => new ComputeTarget(url, new Uri(url).Host.ToUpperInvariant())).ToList(),
    };

    private static string Chat(string model) => $$"""{"model":"{{model}}","messages":[{"role":"user","content":"Cześć"}],"stream":true}""";

    private static HttpRequestMessage Post(string url, string json, string program = "Czat", IEnumerable<string>? preferred = null, bool forwarded = false)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        message.Headers.Add(GatewayHeaders.Program, GatewayHeaders.Encode(program));
        if (preferred is not null)
        {
            message.Headers.Add(GatewayModels.PreferredHeader, GatewayModels.EncodeList(preferred));
        }

        if (forwarded)
        {
            message.Headers.Add(GatewayHeaders.Forwarded, "1");
        }

        return message;
    }

    private static string? ComputedBy(HttpResponseMessage response)
        => response.Headers.TryGetValues(GatewayHeaders.ComputedBy, out var values) ? GatewayHeaders.Decode(values.FirstOrDefault()) : null;

    private static string Host(string url) => new Uri(url).Authority;

    private static ConcurrentQueue<string> Watch(GatewayServer gateway)
    {
        var activity = new ConcurrentQueue<string>();
        gateway.Activity += (_, text) => activity.Enqueue(text);
        return activity;
    }

    /// <summary>Zapytanie, które brama wysłała dalej (do Ollamy tego PC albo do bramy innego komputera).</summary>
    private sealed record UpstreamCall(string Authority, string Method, string Path, string? Body, string? Program, string? Forwarded, string? Computer, string? Preferred, bool HasPassword)
    {
        public JsonObject Json => JsonNode.Parse(Body!)!.AsObject();
    }

    /// <summary>
    /// Udaje sieć za bramą: Ollamę tego PC i bramy innych komputerów, rozpoznane po <c>host:port</c>. Zapisuje każde zapytanie
    /// z nagłówkami bramy. Bezpieczna wątkowo — brama sprawdza kilka komputerów naraz. Adres spoza listy = brak połączenia.
    /// </summary>
    private sealed class FakeNetwork : HttpMessageHandler
    {
        private readonly ConcurrentDictionary<string, FakeMachine> _machines = new(StringComparer.OrdinalIgnoreCase);
        private readonly ConcurrentQueue<UpstreamCall> _calls = new();

        public IReadOnlyList<UpstreamCall> Calls => _calls.ToArray();

        public FakeMachine Add(string url, PeerInfo? info = null)
        {
            var machine = new FakeMachine { Info = info };
            _machines[Host(url)] = machine;
            return machine;
        }

        public IReadOnlyList<UpstreamCall> To(string url) => Calls.Where(c => string.Equals(c.Authority, Host(url), StringComparison.OrdinalIgnoreCase)).ToList();

        public IReadOnlyList<string> Routes() => Calls.Select(c => c.Method + " " + c.Path).ToList();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri!;
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            _calls.Enqueue(new UpstreamCall(
                uri.Authority, request.Method.Method, uri.AbsolutePath, body, Header(request, GatewayHeaders.Program), Header(request, GatewayHeaders.Forwarded),
                Header(request, GatewayHeaders.Computer), Header(request, GatewayModels.PreferredHeader),
                request.Headers.Authorization is not null || request.Headers.Contains(GatewayHeaders.Password)));
            if (!_machines.TryGetValue(uri.Authority, out var machine))
            {
                throw new HttpRequestException($"Brak komputera {uri.Authority} w próbie.");
            }

            return await machine.RespondAsync(request.Method.Method + " " + uri.AbsolutePath, cancellationToken);
        }

        private static string? Header(HttpRequestMessage request, string name)
            => request.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
    }

    /// <summary>Jeden komputer w <see cref="FakeNetwork"/>: opis bramy (null = sama Ollama), modele zainstalowane i wczytane.</summary>
    private sealed class FakeMachine
    {
        public PeerInfo? Info { get; init; }

        public List<(string Name, long Size)> Installed { get; } = [];

        public List<string> Loaded { get; } = [];

        /// <summary>Gdy ustawione, odpowiedź na czat czeka na nie (zapytanie „liczy się” w tym czasie).</summary>
        public TaskCompletionSource? ChatGate { get; set; }

        public TaskCompletionSource ChatEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        /// <summary>Kod odpowiedzi na <c>GET /api/tags</c> (401 = brama odrzuca hasło gościa).</summary>
        public HttpStatusCode TagsStatus { get; set; } = HttpStatusCode.OK;

        /// <summary>Gdy ustawione, odpowiedź na <c>GET /lokalneai/info</c> czeka na nie.</summary>
        public TaskCompletionSource? InfoGate { get; set; }

        /// <summary>Surowa odpowiedź na <c>GET /lokalneai/info</c> zamiast <see cref="Info"/>.</summary>
        public string? RawInfo { get; set; }

        public FakeMachine Has(string name, double gb = 6)
        {
            Installed.Add((name, (long)(gb * GiB)));
            return this;
        }

        public async Task<HttpResponseMessage> RespondAsync(string route, CancellationToken cancellationToken)
        {
            switch (route)
            {
                case "GET /lokalneai/info":
                    if (InfoGate is { } infoGate)
                    {
                        await infoGate.Task.WaitAsync(cancellationToken);
                    }

                    if (RawInfo is not null)
                    {
                        return FakeHandler.Json(RawInfo);
                    }

                    return Info is null ? FakeHandler.Json("""{"error":"404 page not found"}""", HttpStatusCode.NotFound) : FakeHandler.Json(Info.ToJson());
                case "GET /api/tags":
                    return TagsStatus != HttpStatusCode.OK
                        ? FakeHandler.Json("""{"error":"Złe hasło gościa."}""", TagsStatus)
                        : FakeHandler.Json(JsonSerializer.Serialize(new { models = Installed.Select(m => new { name = m.Name, model = m.Name, size = m.Size }) }));
                case "GET /v1/models":
                    return FakeHandler.Json(JsonSerializer.Serialize(new { @object = "list", data = Installed.Select(m => new { id = m.Name, @object = "model" }) }));
                case "POST /api/show":
                    return FakeHandler.Json("""{"modelfile":"FROM x","details":{}}""");
                case "GET /api/ps":
                    return FakeHandler.Json(JsonSerializer.Serialize(new { models = Loaded.Select(n => new { name = n, model = n }) }));
                case "POST /api/chat":
                    ChatEntered.TrySetResult();
                    if (ChatGate is { } gate)
                    {
                        await gate.Task.WaitAsync(cancellationToken);
                    }

                    return FakeHandler.NdJson(
                        """{"message":{"role":"assistant","content":"Dzień"},"done":false}""",
                        """{"message":{"role":"assistant","content":" dobry"},"done":true,"prompt_eval_count":12,"prompt_eval_duration":3800000000,"eval_count":120,"eval_duration":2400000000}""");
                default:
                    return FakeHandler.Json("{}");
            }
        }
    }
}
