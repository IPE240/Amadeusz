using System.Collections;
using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using LokalneAI.Gateway;
using LokalneAI.Harness.Llm;
using LokalneAI.Harness.Postgres;
using LokalneAI.Harness.Profiles;
using LokalneAI.Harness.Session;
using LokalneAI.Harness.Tools;
using Npgsql;

namespace LokalneAI.Core.Tests;

/// <summary>
/// Wejście „obsługa CDE” (<see cref="CdeServer"/>, kontrakt wersja 2): parowanie i szyfrowanie, kontrakt HTTP,
/// bezpieczeństwo i bezstanowość — na 127.0.0.1, z atrapą modelu i bazy (bez Ollamy i PostgreSQL).
/// </summary>
public sealed class CdeServerTests
{
    private const string Person = "0b0c0d0e-1111-4222-8333-944455556666";
    private const string Secret = "TajneHaslo-7f3a91";
    private const string SecretQuestion = "Ile godzin ma projekt Xq9-znacznik-pytania?";
    private static readonly string ProfileFolder = FindProfile("cde");

    // ---------- Kontrakt wersja 2: kryptografia ----------

    [Fact]
    public void Parowanie_WektorTestowyZKontraktu()
    {
        var key = Enumerable.Range(0, 32).Select(i => (byte)i).ToArray();
        Assert.Equal("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8", CdePairing.EncodeKey(key));
        Assert.Equal(key, CdePairing.DecodeKey("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8"));
        const string nc = "00112233445566778899aabbccddeeff", ns = "ffeeddccbbaa99887766554433221100";
        Assert.Equal("39bcac476e469a8391edc241a7f63b4407c75baa8744c2f11056bf6d6a89689f", CdePairing.Sign(key, nc, ns));
        var session = CdePairing.SessionKey(key, nc, ns);
        Assert.Equal("c3278d19ba2724981d1f0459a1698cea0ac0c11d8e6e9abc7e04a50616eed24d", Convert.ToHexStringLower(session));

        const string cipher = "ZGVmZ2hpamtsbW5vbspQmOifvAgnqjhlcQ9BB/99Mzh2bPbOASrjXNYYPlVewWfTLeyuP/Q0Jrkmzjlza+dFlkKHnlG3fCvM";
        var plain = Encoding.UTF8.GetBytes("{\"pytanie\":\"Ile projektów jest w fazie R?\"}");
        Assert.Equal(cipher, CdePairing.Encrypt(session, plain, "pytanie", Convert.FromHexString("6465666768696a6b6c6d6e6f")));
        Assert.Equal(plain, CdePairing.Decrypt(session, cipher, "pytanie"));
        Assert.Null(CdePairing.Decrypt(session, cipher, "odpowiedz"));                 // inne AAD
        Assert.Null(CdePairing.Decrypt(CdePairing.SessionKey(key, nc, nc), cipher, "pytanie")); // inny klucz sesji
        Assert.True(CdePairing.SameSignature("39BCAC476E469A8391EDC241A7F63B4407C75BAA8744C2F11056BF6D6A89689F", CdePairing.Sign(key, nc, ns)));
    }

    [Theory]
    [InlineData("")]
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh8=")]
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh")]
    [InlineData("AAECAwQFBgcICQoLDA0ODxAREhMUFRYXGBkaGxwdHh+")]
    public void Parowanie_ZlyKluczTekstowyOdrzucony(string text) => Assert.Null(CdePairing.DecodeKey(text));

    [Fact]
    public void Wyzwania_JednorazoweWygasajaINajwyzej256()
    {
        var now = new DateTimeOffset(2026, 11, 18, 12, 0, 0, TimeSpan.Zero);
        var store = new CdeChallenges(() => now);
        var a = store.Issue("aa".PadRight(32, '0'));
        Assert.Equal("aa".PadRight(32, '0'), store.Take(a));
        Assert.Null(store.Take(a));                                   // jednorazowe

        var b = store.Issue(new string('b', 32));
        now = now.AddSeconds(61);
        Assert.Null(store.Take(b));                                   // po 60 s nieważne

        var first = store.Issue(new string('c', 32));
        for (var i = 0; i < CdeChallenges.Capacity; i++)
        {
            store.Issue(new string('d', 32));
        }

        Assert.Equal(CdeChallenges.Capacity, store.Count);
        Assert.Null(store.Take(first));                               // najstarsze wypadło
    }

    // ---------- Nasłuch i nagłówki ----------

    [Fact]
    public async Task Info_OpisujeWejscieZWyzwaniemIPodpisem()
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        var plain = await fixture.GetJsonAsync(CdeServer.InfoPath, HttpStatusCode.OK);
        Assert.Equal("LokalneAI", (string?)plain["program"]);
        Assert.Equal("cde", (string?)plain["usluga"]);
        Assert.Equal(2, (int?)plain["kontrakt"]);
        Assert.Equal(fixture.Server.Port, (int?)plain["port"]);
        Assert.Equal("qwen-test:9b", (string?)plain["model"]);
        Assert.Equal("cde", (string?)plain["umiejetnosci"]![0]);
        Assert.Equal(0, (int?)plain["w_toku"]);
        Assert.Equal(4, (int?)plain["limit_rownoleglych"]);
        Assert.Null(plain["wyzwanie"]);
        Assert.Null(plain["podpis"]);

        var nc = CdePairing.NewChallenge();
        var signed = await fixture.GetJsonAsync(CdeServer.InfoPath + "?wyzwanie=" + nc, HttpStatusCode.OK);
        var ns = (string)signed["wyzwanie"]!;
        Assert.Matches("^[0-9a-f]{32}$", ns);
        Assert.Equal(CdePairing.Sign(fixture.Key, nc, ns), (string?)signed["podpis"]);
        Assert.DoesNotContain(CdePairing.EncodeKey(fixture.Key), signed.ToJsonString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("00112233445566778899AABBCCDDEEFF")]
    [InlineData("zz112233445566778899aabbccddeeff")]
    public async Task Info_ZleWyzwanie_400(string challenge)
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        var json = await fixture.GetJsonAsync(CdeServer.InfoPath + "?wyzwanie=" + challenge, HttpStatusCode.BadRequest);
        Assert.Equal("zle_zapytanie", (string?)json["kod"]);
    }

    [Fact]
    public async Task Nasluch_TylkoNaPetliZwrotnej()
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        Assert.NotEmpty(fixture.Server.ListeningAddresses);
        Assert.All(fixture.Server.ListeningAddresses, a => Assert.StartsWith("http://127.0.0.1:", a, StringComparison.Ordinal));

        // Z adresu karty sieciowej tego komputera portu nie widać (gniazdo jest związane z 127.0.0.1).
        var lan = NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !IPAddress.IsLoopback(a));
        if (lan is not null)
        {
            using var client = new TcpClient();
            await Assert.ThrowsAnyAsync<SocketException>(() => client.ConnectAsync(lan, fixture.Server.Port).WaitAsync(TimeSpan.FromSeconds(5)));
        }
    }

    [Fact]
    public async Task ZmiennaSrodowiskowaUrls_NieDokladaNasluchu()
    {
        var previous = Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        Environment.SetEnvironmentVariable("ASPNETCORE_URLS", "http://127.0.0.2:0");
        try
        {
            await using var fixture = await Fixture.StartAsync(new FakeBackend());
            Assert.All(fixture.Server.ListeningAddresses, a => Assert.StartsWith("http://127.0.0.1:", a, StringComparison.Ordinal));
        }
        finally
        {
            Environment.SetEnvironmentVariable("ASPNETCORE_URLS", previous);
        }
    }

    [Theory]
    [InlineData("GET", CdeServer.InfoPath, "http://strona.example")]
    [InlineData("GET", CdeServer.InfoPath, "null")]
    [InlineData("POST", CdeServer.QuestionPath, "http://strona.example")]
    public async Task Origin_403(string method, string path, string origin)
    {
        var backend = new FakeBackend();
        await using var fixture = await Fixture.StartAsync(backend);
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.TryAddWithoutValidation("Origin", origin);
        request.Headers.Add("X-LokalneAI-Program", "CDE");
        if (method == "POST")
        {
            request.Content = new StringContent("{\"szyfr\":\"AAAA\"}", Encoding.UTF8, "application/json");
        }

        var (status, json) = await fixture.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("zabronione", (string?)json["kod"]);
        Assert.Equal(0, backend.TotalCalls);
    }

    [Fact]
    public async Task BrakNaglowkaProgramu_403()
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        using var request = new HttpRequestMessage(HttpMethod.Get, CdeServer.InfoPath);
        var (status, json) = await fixture.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("zabronione", (string?)json["kod"]);
    }

    [Theory]
    [InlineData("zly.example:{0}", HttpStatusCode.Forbidden)]
    [InlineData("localhost:{0}", HttpStatusCode.OK)]
    [InlineData("LOCALHOST:{0}", HttpStatusCode.OK)]
    [InlineData("127.0.0.1:{0}", HttpStatusCode.OK)]
    public async Task NaglowekHost(string host, HttpStatusCode expected)
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        using var request = new HttpRequestMessage(HttpMethod.Get, CdeServer.InfoPath);
        request.Headers.Add("X-LokalneAI-Program", "CDE");
        request.Headers.Host = string.Format(System.Globalization.CultureInfo.InvariantCulture, host, fixture.Server.Port);
        var (status, _) = await fixture.SendAsync(request);
        Assert.Equal(expected, status);
    }

    [Fact]
    public async Task Http10BezNaglowkaHost_Dziala()
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        using var tcp = new TcpClient();
        await tcp.ConnectAsync(IPAddress.Loopback, fixture.Server.Port);
        var stream = tcp.GetStream();
        var request = Encoding.ASCII.GetBytes("GET " + CdeServer.InfoPath + " HTTP/1.0\r\nX-LokalneAI-Program: CDE\r\n\r\n");
        await stream.WriteAsync(request);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var response = await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
        Assert.StartsWith("HTTP/1.1 200", response, StringComparison.Ordinal);
        Assert.Contains("\"usluga\":\"cde\"", response, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("GET", "/api/chat")]
    [InlineData("GET", CdeServer.QuestionPath)]
    [InlineData("POST", CdeServer.InfoPath)]
    [InlineData("GET", "/")]
    [InlineData("OPTIONS", CdeServer.InfoPath)]
    [InlineData("GET", "/lokalneai/cde%2finfo")]
    [InlineData("GET", CdeServer.InfoPath + "/")]
    public async Task InnaSciezkaAlboMetoda_404(string method, string path)
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Add("X-LokalneAI-Program", "CDE");
        var (status, json) = await fixture.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("nie_ma", (string?)json["kod"]);
    }

    [Fact]
    public async Task Head_404BezTresci()
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        using var request = new HttpRequestMessage(HttpMethod.Head, CdeServer.InfoPath);
        request.Headers.Add("X-LokalneAI-Program", "CDE");
        using var response = await fixture.Http.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    // ---------- Pytanie: parowanie przed jakąkolwiek pracą ----------

    [Fact]
    public async Task ZlyKlucz_403IZeroWywolanZaplecza()
    {
        var backend = new FakeBackend(Step.Answer("x"));
        await using var fixture = await Fixture.StartAsync(backend);
        var wrong = CdePairing.GenerateKey();
        var (status, json, sealedBody) = await fixture.AskAsync(Body(), key: wrong, verifySignature: false);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.False(sealedBody);
        Assert.Equal("zabronione", (string?)json["kod"]);
        Assert.Equal(0, backend.WorkCalls);
    }

    [Fact]
    public async Task WyzwaniePowtorzone_403()
    {
        var backend = new FakeBackend(Step.Answer("Raz."), Step.Answer("Dwa."));
        await using var fixture = await Fixture.StartAsync(backend);
        var (nc, ns) = await fixture.HandshakeAsync();
        var first = await fixture.PostSealedAsync(Body().ToJsonString(), nc, ns);
        Assert.Equal(HttpStatusCode.OK, first.Status);
        var checks = backend.WorkCalls;

        var again = await fixture.PostSealedAsync(Body().ToJsonString(), nc, ns);
        Assert.Equal(HttpStatusCode.Forbidden, again.Status);
        Assert.False(again.Sealed);
        Assert.Equal(checks, backend.WorkCalls);
    }

    [Fact]
    public async Task WyzwaniePrzeterminowane_403()
    {
        var now = DateTimeOffset.UtcNow;
        var backend = new FakeBackend(Step.Answer("x"));
        await using var fixture = await Fixture.StartAsync(backend, clock: () => now);
        var (nc, ns) = await fixture.HandshakeAsync();
        now = now.AddSeconds(61);
        var result = await fixture.PostSealedAsync(Body().ToJsonString(), nc, ns);
        Assert.Equal(HttpStatusCode.Forbidden, result.Status);
        Assert.Equal(0, backend.WorkCalls);
    }

    [Fact]
    public async Task BrakNaglowkaWyzwania_403_BrakPolaSzyfr_400Jawnie()
    {
        var backend = new FakeBackend();
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, json) = await fixture.PostRawAsync("{\"szyfr\":\"" + Convert.ToBase64String(new byte[40]) + "\"}", "application/json");
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("zabronione", (string?)json["kod"]);

        (status, json) = await fixture.PostRawAsync(Body().ToJsonString(), "application/json"); // jawne pytanie wersji 1
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("zle_zapytanie", (string?)json["kod"]);
        Assert.Equal(0, backend.WorkCalls);
    }

    [Fact]
    public async Task UszkodzonySzyfrogram_403()
    {
        var backend = new FakeBackend();
        await using var fixture = await Fixture.StartAsync(backend);
        var (_, ns) = await fixture.HandshakeAsync();
        using var request = new HttpRequestMessage(HttpMethod.Post, CdeServer.QuestionPath)
        {
            Content = new StringContent("{\"szyfr\":\"" + Convert.ToBase64String(RandomNumberGenerator.GetBytes(64)) + "\"}", Encoding.UTF8, "application/json"),
        };
        request.Headers.Add("X-LokalneAI-Program", "CDE");
        request.Headers.Add(CdeServer.ChallengeHeader, ns);
        var (status, json) = await fixture.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("zabronione", (string?)json["kod"]);
        Assert.Equal(0, backend.WorkCalls);
    }

    [Fact]
    public async Task BrakKluczaWOknie_403()
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend(), o => o with { PairingKey = () => null });
        var json = await fixture.GetJsonAsync(CdeServer.InfoPath + "?wyzwanie=" + CdePairing.NewChallenge(), HttpStatusCode.Forbidden);
        Assert.Equal("zabronione", (string?)json["kod"]);
    }

    [Fact]
    public async Task CialoWiekszeNizLimit_400Jawnie()
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend(), o => o with { MaxRequestBytes = 2048 });
        var (status, json) = await fixture.PostRawAsync("{\"szyfr\":\"" + new string('A', 10_000) + "\"}", "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("zle_zapytanie", (string?)json["kod"]);
    }

    [Fact]
    public async Task ZlyContentType_400Jawnie()
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        var (status, body) = await fixture.PostRawAsync("{\"szyfr\":\"AAAA\"}", "text/plain");
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("zle_zapytanie", (string?)body["kod"]);
    }

    // ---------- Pytanie: odpowiedzi (zaszyfrowane) ----------

    [Fact]
    public async Task Pytanie_OdpowiedzZWywolaniamiBezDanychZWynikow()
    {
        var backend = new FakeBackend(
            Step.Sql("SELECT ROUND(SUM(h.hours_counted),2) AS godziny FROM timesheet.v_my_hours h WHERE h.person_id = '{{ja}}' AND h.month >= DATE '2025-01-01' AND h.month < DATE '2026-01-01'", "Moje godziny w 2025."),
            Step.Answer("W 2025 roku przepracowałeś 1234,5 h."))
        {
            SqlResult = "kolumny: godziny\n1234.5\n(1 wiersz)",
        };
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, json, sealedBody) = await fixture.AskAsync(Body(question: "Ile godzin przepracowałem w 2025 roku?", person: Person, asker: "login-testowy"));

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(sealedBody);
        Assert.Equal("odpowiedz", (string?)json["rodzaj"]);
        Assert.Equal("W 2025 roku przepracowałeś 1234,5 h.", (string?)json["tekst"]);
        Assert.True((bool?)json["liczby_sprawdzone"]);
        Assert.Empty(json["ostrzezenia"]!.AsArray());
        Assert.Equal("qwen-test:9b", (string?)json["model"]);
        Assert.Equal("PC-TEST", (string?)json["liczyl"]);
        Assert.Equal(2 * 1000, (int?)json["tokeny_wejscie"]);
        Assert.Equal(2 * 50, (int?)json["tokeny_wyjscie"]);
        Assert.NotNull(json["czas_s"]);

        var call = json["wywolania"]!.AsArray().Single()!;
        Assert.Equal("zapytanie_sql", (string?)call["narzedzie"]);
        Assert.True((bool?)call["ok"]);
        Assert.Equal("Moje godziny w 2025.", (string?)call["cel"]);
        Assert.Contains("h.person_id = '{{ja}}'", (string?)call["sql"], StringComparison.Ordinal);
        Assert.Equal(1, (int?)call["wiersze"]);
        Assert.Null(call["blad"]);
        Assert.DoesNotContain("1234.5", json["wywolania"]!.ToJsonString(), StringComparison.Ordinal);
        Assert.DoesNotContain(Person, json.ToJsonString(), StringComparison.OrdinalIgnoreCase);

        Assert.Contains("h.person_id = '" + Person + "'", backend.ExecutedSql.Single(), StringComparison.Ordinal);
        Assert.Equal("CDE: login-testowy", backend.LlmSettings.Single().ClientName);
        Assert.True(backend.LlmSettings.Single().ContextLength >= 16384);
        var system = backend.Requests[0].Messages[0].Content;
        Assert.Contains("Dziś jest 2026-11-18.", system, StringComparison.Ordinal);
        Assert.Contains("identyfikator osoby {{ja}}", system, StringComparison.Ordinal);
        Assert.Equal(1, backend.DatabaseChecks);
        Assert.True(backend.LlmDisposed);
        Assert.Equal(1, backend.ExecutorsDisposed); // źródło połączeń z hasłem zwolnione po pytaniu
    }

    [Fact]
    public async Task Pytanie_BezOsobyUuidZerowyNotatkaIJaWSql()
    {
        var backend = new FakeBackend(
            Step.Sql("SELECT ROUND(SUM(h.hours_counted),2) AS godziny FROM timesheet.v_my_hours h WHERE h.person_id = '{{ja}}'", "Moje godziny."),
            Step.Answer("W bazie nie ma danych o Tobie."))
        {
            SqlResult = "kolumny: godziny\nNULL\n(1 wiersz)",
        };
        await using var fixture = await Fixture.StartAsync(backend);
        var body = Body();
        body["osoba"] = null;
        var (status, json, _) = await fixture.AskAsync(body);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("'00000000-0000-0000-0000-000000000000'", backend.ExecutedSql.Single(), StringComparison.Ordinal);
        Assert.Contains("nie ma osoby w bazie", backend.Requests[0].Messages[0].Content, StringComparison.Ordinal);
        Assert.Null(json["liczby_sprawdzone"]); // odpowiedź bez liczb — „nie dotyczy”
        Assert.Contains("'{{ja}}'", (string?)json["wywolania"]![0]!["sql"], StringComparison.Ordinal); // także przy UUID zerowym
    }

    [Fact]
    public async Task Pytanie_BezPolaOsobaTakzeUuidZerowy()
    {
        var backend = new FakeBackend(
            Step.Sql("SELECT COUNT(*) AS n FROM project.v_project p WHERE p.phase = 'R'", "Projekty w fazie R."),
            Step.Answer("W fazie R jest 57 projektów."))
        {
            SqlResult = "kolumny: n\n57\n(1 wiersz)",
        };
        await using var fixture = await Fixture.StartAsync(backend);
        var body = Body(question: "Ile projektów jest w fazie R?");
        body.Remove("osoba");
        var (status, json, _) = await fixture.AskAsync(body);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True((bool?)json["liczby_sprawdzone"]);
        Assert.Contains("nie ma osoby w bazie", backend.Requests[0].Messages[0].Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Pytanie_PustaOdpowiedzModelu_RodzajBlad()
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend(Step.Answer("   ")));
        var (status, json, _) = await fixture.AskAsync(Body());
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("blad", (string?)json["rodzaj"]);
        Assert.Contains("pustą odpowiedź", (string?)json["tekst"], StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rozmowa_BezstanowaHistoriaWracaUzupelniona()
    {
        var backend = new FakeBackend(Step.Question("O który projekt chodzi? Podaj numer."));
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, first, _) = await fixture.AskAsync(Body(question: "Ile godzin jest na projekcie?", person: Person));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("pytanie", (string?)first["rodzaj"]);
        Assert.Null(first["liczby_sprawdzone"]);
        var history = first["historia"]!.AsArray();
        Assert.Equal(["user", "assistant"], history.Select(m => (string?)m!["rola"]));
        Assert.Equal("Ile godzin jest na projekcie?", (string?)history[0]!["tresc"]);
        Assert.Equal("O który projekt chodzi? Podaj numer.", (string?)history[1]!["tresc"]);

        backend.Enqueue(Step.Answer("Dobrze, projekt 1063."));
        var body = Body(question: "1063", person: Person);
        body["historia"] = JsonNode.Parse(history.ToJsonString());
        var (status2, second, _) = await fixture.AskAsync(body);
        Assert.Equal(HttpStatusCode.OK, status2);
        Assert.Equal("odpowiedz", (string?)second["rodzaj"]);
        Assert.Equal(4, second["historia"]!.AsArray().Count);
        Assert.Equal("1063", (string?)second["historia"]![2]!["tresc"]);

        var messages = backend.Requests[^1].Messages;
        Assert.Contains(messages, m => m.Role == "user" && m.Content == "Ile godzin jest na projekcie?");
        Assert.Contains(messages, m => m.Role == "assistant" && m.Content.StartsWith("{\"krok\":\"pytanie\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Historia_PrzycietaDoLimitowKontraktu()
    {
        var input = Enumerable.Range(0, 20).Select(i => new LlmMessage(i % 2 == 0 ? "user" : "assistant", new string('x', 900))).ToList();
        var result = CdeServer.ExtendHistory(input, "pytanie", new string('y', 3000));
        Assert.True(result.Count <= 20);
        Assert.True(result.Sum(m => m.Content.Length) <= 20000);
        Assert.Equal("user", result[0].Role);
        Assert.Equal(("user", "pytanie"), (result[^2].Role, result[^2].Content));
    }

    // ---------- liczby_sprawdzone (W3): tylko z tej tury ----------

    [Fact]
    public async Task Liczby_ZmyslonaWPoprzedniejTurzeNieJestSprawdzona()
    {
        // Poprzednia tura (w historii) zawiera liczbę 4321,5 bez pokrycia; w tej turze model powtarza ją po SQL, który jej nie zwrócił.
        var backend = new FakeBackend(
            Step.Sql("SELECT COUNT(*) AS n FROM project.v_project p", "Liczba projektów."),
            Step.Answer("Razem 4321,5 h."))
        {
            SqlResult = "kolumny: n\n700\n(1 wiersz)",
        };
        await using var fixture = await Fixture.StartAsync(backend);
        var body = Body(question: "A razem?");
        body["historia"] = new JsonArray(
            new JsonObject { ["rola"] = "user", ["tresc"] = "Ile godzin?" },
            new JsonObject { ["rola"] = "assistant", ["tresc"] = "Masz 4321,5 h." });
        var (status, json, _) = await fixture.AskAsync(body);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False((bool?)json["liczby_sprawdzone"]);
    }

    [Fact]
    public async Task Liczby_ZPytaniaBezSql_NieSaSprawdzone()
    {
        var backend = new FakeBackend(Step.Answer("Projekt 1063 ma się dobrze."));
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, json, _) = await fixture.AskAsync(Body(question: "Jak idzie projekt 1063?"));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.False((bool?)json["liczby_sprawdzone"]);
    }

    [Fact]
    public void Liczby_ZPytaniaPoUdanymSql_SaSprawdzone()
    {
        var sql = new HashSet<string> { "zapytanie_sql" };
        var calls = new List<ExecutedCall> { new() { Tool = "zapytanie_sql", Success = true, Result = "kolumny: h\n812.5\n(1 wiersz)" } };
        Assert.True(CdeServer.VerifyNumbers("Na projekcie 1063 jest 812,5 h.", calls, "Ile godzin ma projekt 1063?", sql));
        Assert.False(CdeServer.VerifyNumbers("Na projekcie 1063 jest 900 h.", calls, "Ile godzin ma projekt 1063?", sql));
        Assert.Null(CdeServer.VerifyNumbers("Nie ma danych.", calls, "Ile godzin?", sql));
    }

    // ---------- Walidacja zapytania (po odszyfrowaniu — błędy też zaszyfrowane) ----------

    public static TheoryData<string> ZleZapytania => new()
    {
        """{"polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":"   ","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":"A{{4001}}","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":12,"polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":"Ile?"}""",
        """{"pytanie":"Ile?","polaczenie":"Host=serwer"}""",
        """{"pytanie":"Ile?","polaczenie":{"port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","baza":"cde","uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","haslo":"h"}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u"}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":"5432","baza":"cde","uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":0,"baza":"cde","uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":""}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer,zly","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"/tmp","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer\\inny","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"ser wer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"},"osoba":"to-nie-uuid"}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"},"osoba":5}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"},"historia":"tekst"}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"},"historia":[{"rola":"system","tresc":"x"}]}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"},"historia":[{"rola":"user"}]}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"},"historia":{{21}}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"},"historia":{{dluga}}}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"},"model":7}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"},"pytajacy":7}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"},"limit_czasu_s":0}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"},"limit_czasu_s":901}""",
        """{"pytanie":"Ile?","polaczenie":{"host":"serwer","port":5432,"baza":"cde","uzytkownik":"u","haslo":"h"},"limit_czasu_s":"60"}""",
        """[1,2,3]""",
        """to nie jest JSON""",
    };

    [Theory]
    [MemberData(nameof(ZleZapytania))]
    public async Task ZleZapytanie_400Zaszyfrowane(string template)
    {
        var json = template
            .Replace("A{{4001}}", new string('A', 4001), StringComparison.Ordinal)
            .Replace("{{21}}", "[" + string.Join(",", Enumerable.Range(0, 21).Select(i => $$"""{"rola":"{{(i % 2 == 0 ? "user" : "assistant")}}","tresc":"x"}""")) + "]", StringComparison.Ordinal)
            .Replace("{{dluga}}", $$"""[{"rola":"user","tresc":"{{new string('x', 20001)}}"}]""", StringComparison.Ordinal);
        var backend = new FakeBackend();
        await using var fixture = await Fixture.StartAsync(backend);
        var (nc, ns) = await fixture.HandshakeAsync();
        var (status, body, sealedBody) = await fixture.PostSealedAsync(json, nc, ns);
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.True(sealedBody);
        Assert.Equal("zle_zapytanie", (string?)body["kod"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)body["blad"]));
        Assert.Equal(0, backend.WorkCalls);
    }

    [Theory]
    [InlineData("nie-ma-takiego:7b")]
    [InlineData("deepseek-v3.1:671b-cloud")]
    [InlineData("claude-sonnet-5-5")]
    public async Task ModelSpozaListyAlboWChmurze_400(string model)
    {
        var backend = new FakeBackend { Models = ["qwen-test:9b", "deepseek-v3.1:671b-cloud"] };
        await using var fixture = await Fixture.StartAsync(backend);
        var body = Body();
        body["model"] = model;
        var (status, json, sealedBody) = await fixture.AskAsync(body);
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.True(sealedBody);
        Assert.Equal("zle_zapytanie", (string?)json["kod"]);
        Assert.Equal(0, backend.DatabaseChecks);
        Assert.Equal(0, backend.LlmCalls);
    }

    [Fact]
    public async Task ChmuraZUstawienOkna_503PrzedBaza()
    {
        var backend = new FakeBackend(Step.Answer("x")) { CloudProvider = "outside" };
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, json, _) = await fixture.AskAsync(Body());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.Equal("model_niedostepny", (string?)json["kod"]);
        Assert.Equal(0, backend.DatabaseChecks);
        Assert.Equal(0, backend.LlmCalls);
    }

    [Fact]
    public async Task WOknieModelWChmurze_UzywaModeluZapasowegoAlbo503()
    {
        var backend = new FakeBackend(Step.Answer("Gotowe."));
        await using (var fixture = await Fixture.StartAsync(backend, o => o with { DefaultModel = () => null, FallbackModel = "qwen-test:9b" }))
        {
            var (status, json, _) = await fixture.AskAsync(Body());
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("qwen-test:9b", (string?)json["model"]);
        }

        await using (var fixture = await Fixture.StartAsync(backend, o => o with { DefaultModel = () => null, FallbackModel = "bielik:11b" }))
        {
            Assert.Null((await fixture.GetJsonAsync(CdeServer.InfoPath, HttpStatusCode.OK))["model"]); // /info: nie ma czym liczyć
            var (status, json, _) = await fixture.AskAsync(Body());
            Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
            Assert.Equal("model_niedostepny", (string?)json["kod"]);
            Assert.Contains("chmurze", (string?)json["blad"], StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task Info_PokazujeModelKtorymPoliczy()
    {
        var backend = new FakeBackend { Models = ["bielik:11b"] };
        await using var fixture = await Fixture.StartAsync(backend, o => o with { DefaultModel = () => "nie-ma:1b", FallbackModel = "bielik:11b" });
        Assert.Equal("bielik:11b", (string?)(await fixture.GetJsonAsync(CdeServer.InfoPath, HttpStatusCode.OK))["model"]);
    }

    [Fact]
    public async Task BazaOdmawia_422PrzedModelemZaszyfrowaneIBezHasla()
    {
        var backend = new FakeBackend(Step.Answer("x"))
        {
            Check = c => new CdeDatabaseCheck(false, "Baza odmówiła logowania użytkownikowi „u” (hasło " + c.Password + ")."),
        };
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, json, sealedBody) = await fixture.AskAsync(Body());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.True(sealedBody);
        Assert.Equal("baza_odmowa", (string?)json["kod"]);
        Assert.DoesNotContain(Secret, json.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(0, backend.LlmCalls);
    }

    [Fact]
    public async Task BazaNieOdpowiada_503BazaNiedostepnaPrzedModelem()
    {
        var backend = new FakeBackend(Step.Answer("x"))
        {
            Check = _ => new CdeDatabaseCheck(false, "Serwer bazy serwer:5432 nie odpowiada.", ServerUnreachable: true),
        };
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, json, sealedBody) = await fixture.AskAsync(Body());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        Assert.True(sealedBody);
        Assert.Equal("baza_niedostepna", (string?)json["kod"]);
        Assert.Equal(0, backend.LlmCalls);
    }

    [Fact]
    public async Task ModelNiedostepny_503ZPrzyczynaWZdarzeniu()
    {
        var noModels = new FakeBackend { ListError = new LlmUnavailableException("http://127.0.0.1:11435") };
        await using (var fixture = await Fixture.StartAsync(noModels))
        {
            var (status, json, _) = await fixture.AskAsync(Body());
            Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
            Assert.Equal("model_niedostepny", (string?)json["kod"]);
        }

        var modelDown = new FakeBackend { LlmError = new LlmException("PC-B przyjmuje od innych komputerów kontekst do 8192 tokenów") };
        await using (var fixture = await Fixture.StartAsync(modelDown))
        {
            var activity = new ConcurrentBag<CdeActivity>();
            fixture.Server.Activity += (_, a) => activity.Add(a);
            var (status, json, _) = await fixture.AskAsync(Body());
            Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
            Assert.Equal("model_niedostepny", (string?)json["kod"]);
            Assert.Contains("8192", activity.Single().Error, StringComparison.Ordinal); // administrator widzi przyczynę
        }
    }

    [Fact]
    public async Task LimitRownoleglych_429()
    {
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new FakeBackend(Step.Answer("Pierwsze."), Step.Answer("Trzecie.")) { Wait = _ => gate.Task };
        await using var fixture = await Fixture.StartAsync(backend, o => o with { MaxParallel = 1 });
        var first = fixture.AskAsync(Body());
        await backend.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));

        var (status, json, sealedBody) = await fixture.AskAsync(Body());
        Assert.Equal((HttpStatusCode)429, status);
        Assert.True(sealedBody);
        Assert.Equal("zajete", (string?)json["kod"]);
        Assert.Equal(1, (int?)(await fixture.GetJsonAsync(CdeServer.InfoPath, HttpStatusCode.OK))["w_toku"]);

        gate.SetResult();
        Assert.Equal(HttpStatusCode.OK, (await first).Status);
        Assert.Equal(HttpStatusCode.OK, (await fixture.AskAsync(Body())).Status);
        Assert.Equal(0, fixture.Server.InProgress);
    }

    [Fact]
    public async Task LimitCzasu_504()
    {
        var backend = new FakeBackend(Step.Answer("Za późno.")) { Wait = ct => Task.Delay(Timeout.Infinite, ct) };
        await using var fixture = await Fixture.StartAsync(backend);
        var body = Body();
        body["limit_czasu_s"] = 1;
        var (status, json, sealedBody) = await fixture.AskAsync(body);
        Assert.Equal(HttpStatusCode.GatewayTimeout, status);
        Assert.True(sealedBody);
        Assert.Equal("limit_czasu", (string?)json["kod"]);
        Assert.Equal(0, fixture.Server.InProgress);
    }

    [Fact]
    public async Task RozlaczenieKlienta_PrzerywaModelIZwalniaMiejsce()
    {
        var cancelled = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var backend = new FakeBackend(Step.Answer("x"))
        {
            Wait = async ct =>
            {
                try
                {
                    await Task.Delay(Timeout.Infinite, ct);
                }
                finally
                {
                    cancelled.TrySetResult();
                }
            },
        };
        await using var fixture = await Fixture.StartAsync(backend);
        using var stop = new CancellationTokenSource();
        var request = fixture.AskAsync(Body(), cancellationToken: stop.Token);
        await backend.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        Assert.Equal(1, fixture.Server.InProgress);
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
        for (var i = 0; i < 100 && fixture.Server.InProgress != 0; i++)
        {
            await Task.Delay(50);
        }

        Assert.Equal(0, fixture.Server.InProgress);
    }

    [Fact]
    public async Task ZatrzymanieWejscia_PrzerywaTrwajacePytanieOdRazu()
    {
        var backend = new FakeBackend(Step.Answer("x")) { Wait = ct => Task.Delay(Timeout.Infinite, ct) };
        var fixture = await Fixture.StartAsync(backend);
        var request = fixture.AskAsync(Body());
        await backend.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await fixture.Server.StopAsync();
        Assert.True(clock.Elapsed < TimeSpan.FromSeconds(2), "Zamknięcie czekało na model: " + clock.Elapsed);
        try
        {
            var (status, _, _) = await request;
            Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
        }
        catch (HttpRequestException)
        {
            // port już zamknięty, zanim odpowiedź doszła — też dobrze
        }

        await fixture.DisposeAsync();
    }

    [Fact]
    public async Task ApplyAsync_ZmianaPortuISzybkiePrzelaczanie()
    {
        var backend = new FakeBackend(Step.Answer("A."), Step.Answer("B."));
        var portA = FreePort();
        await using var fixture = await Fixture.StartAsync(backend, o => o with { Port = portA });
        Assert.Equal(portA, fixture.Server.Port);

        var portB = FreePort();
        await fixture.Server.ApplyAsync(fixture.Server.Options with { Port = portB });
        Assert.Equal(portB, fixture.Server.Port);
        using (var probe = new TcpClient())
        {
            await Assert.ThrowsAnyAsync<SocketException>(() => probe.ConnectAsync(IPAddress.Loopback, portA));
        }

        for (var i = 0; i < 5; i++)
        {
            await fixture.Server.StopAsync();
            await fixture.Server.StartAsync();
        }

        fixture.Rebase();
        Assert.Equal(HttpStatusCode.OK, (await fixture.AskAsync(Body())).Status);
    }

    [Fact]
    public async Task ZapytanieZmieniajaceDane_NieDocieraDoBazy()
    {
        var backend = new FakeBackend(
            Step.Sql("DELETE FROM project.project p WHERE p.code = '1063'", "Usuń projekt."),
            Step.Answer("Nie mogę zmieniać danych."));
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, json, _) = await fixture.AskAsync(Body());
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Empty(backend.ExecutedSql);
        var call = json["wywolania"]!.AsArray().Single()!;
        Assert.False((bool?)call["ok"]);
        Assert.NotNull((string?)call["blad"]);
    }

    [Fact]
    public async Task Wykonawca_OdrzucaNarzedzieSpozaSql()
    {
        var called = 0;
        var inner = new DelegateExecutor((_, _) => { called++; return Task.FromResult(ToolResult.Ok("x")); });
        var guard = CdeServer.ReadOnlyGuard(inner, new HashSet<string> { "zapytanie_sql" });
        var schema = """{"type":"object","properties":{"sql":{"type":"string"}},"additionalProperties":false}""";
        var other = new ToolCall(new ToolDefinition("usun_plik", "x", schema), JsonDocument.Parse("{}").RootElement, 1, 1);
        var mutating = new ToolCall(new ToolDefinition("zapytanie_sql", "x", schema, mutates: true), JsonDocument.Parse("{}").RootElement, 1, 1);
        var allowed = new ToolCall(new ToolDefinition("zapytanie_sql", "x", schema), JsonDocument.Parse("{\"sql\":\"SELECT 1\"}").RootElement, 1, 1);
        Assert.False((await guard.ExecuteAsync(other, CancellationToken.None)).Success);
        Assert.False((await guard.ExecuteAsync(mutating, CancellationToken.None)).Success);
        Assert.Equal(0, called);
        Assert.True((await guard.ExecuteAsync(allowed, CancellationToken.None)).Success);
        Assert.Equal(1, called);
    }

    [Theory]
    [InlineData("zmieniajace")]
    [InlineData("gospodarz")]
    [InlineData("internet")]
    [InlineData("wbudowane_internet")]
    public async Task ProfilNieTylkoDoOdczytu_Odrzucony(string variant)
    {
        var folder = Path.Combine(Path.GetTempPath(), "LokalneAI_cde_test_" + Guid.NewGuid().ToString("N"));
        CopyFolder(ProfileFolder, folder);
        try
        {
            const string sqlTool = """{"nazwa":"zapytanie_sql","opis":"SQL","zmienia_model":ZM,"parametry":{"type":"object","properties":{"sql":{"type":"string"},"cel":{"type":"string"}},"required":["sql","cel"],"additionalProperties":false}}""";
            var profileJson = Path.Combine(folder, "profil.json");
            var settings = JsonNode.Parse(File.ReadAllText(profileJson))!.AsObject();
            switch (variant)
            {
                case "zmieniajace":
                    File.WriteAllText(Path.Combine(folder, "narzedzia.json"), "{\"narzedzia\":[" + sqlTool.Replace("ZM", "true", StringComparison.Ordinal) + "]}");
                    break;
                case "gospodarz":
                    File.WriteAllText(Path.Combine(folder, "narzedzia.json"), "{\"narzedzia\":[" + sqlTool.Replace("ZM", "false", StringComparison.Ordinal)
                        + ",{\"nazwa\":\"usun_plik\",\"opis\":\"x\",\"parametry\":{\"type\":\"object\",\"properties\":{},\"additionalProperties\":false}}]}");
                    break;
                case "internet":
                    settings["internet"] = true;
                    break;
                case "wbudowane_internet":
                    settings["narzedzia_wbudowane"] = new JsonArray("kalkulator", "szukaj_w_internecie");
                    break;
            }

            File.WriteAllText(profileJson, settings.ToJsonString());
            Assert.Null(CdeServer.LoadReadOnlyProfile(folder, out var error));
            Assert.NotNull(error);

            var backend = new FakeBackend(Step.Answer("x"));
            await using var fixture = await Fixture.StartAsync(backend, o => o with { ProfileFolder = folder });
            var (status, json, _) = await fixture.AskAsync(Body());
            Assert.Equal(HttpStatusCode.InternalServerError, status);
            Assert.Equal("blad_wewnetrzny", (string?)json["kod"]);
            Assert.Equal(0, backend.LlmCalls);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void ProfilCdeZRepozytorium_JestTylkoDoOdczytu()
    {
        var profile = CdeServer.LoadReadOnlyProfile(ProfileFolder, out var error);
        Assert.Null(error);
        Assert.NotNull(profile);
    }

    // ---------- Nic wrażliwego nie zostaje ----------

    [Fact]
    public async Task HasloIPytanie_NieTrafiajaDoDziennikowAniPlikow()
    {
        var started = DateTime.Now.AddSeconds(-1);
        var console = new StringWriter();
        var (stdout, stderr) = (Console.Out, Console.Error);
        Console.SetOut(console);
        Console.SetError(console);
        var activity = new ConcurrentBag<string>();
        try
        {
            var ok = new FakeBackend(Step.Answer("Nie wiem."));
            var refused = new FakeBackend { Check = c => new CdeDatabaseCheck(false, "odmowa dla " + c.Password) };
            var crash = new FakeBackend { LlmError = new InvalidOperationException("Boom: " + SecretQuestion + " " + Secret) };
            foreach (var backend in new[] { ok, refused, crash })
            {
                await using var fixture = await Fixture.StartAsync(backend);
                fixture.Server.Activity += (_, a) => activity.Add(a.ToString() + " " + a.Outcome + " " + a.Asker + " " + a.Model + " " + a.Error);
                var (_, json, _) = await fixture.AskAsync(Body(question: SecretQuestion, person: Person, asker: "login-testowy"));
                var text = json.ToJsonString();
                if (backend != ok)
                {
                    Assert.DoesNotContain(SecretQuestion, text, StringComparison.Ordinal);
                }

                Assert.DoesNotContain(Secret, text, StringComparison.Ordinal);
            }
        }
        finally
        {
            Console.SetOut(stdout);
            Console.SetError(stderr);
        }

        Assert.Equal(3, activity.Count);
        foreach (var line in activity.Append(console.ToString()))
        {
            Assert.DoesNotContain(Secret, line, StringComparison.Ordinal);
            Assert.DoesNotContain("Xq9-znacznik-pytania", line, StringComparison.Ordinal);
            Assert.DoesNotContain(Person, line, StringComparison.OrdinalIgnoreCase);
        }

        foreach (var folder in new[]
                 {
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "LokalneAI"),
                     Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LokalneAI"),
                     Path.GetTempPath(),
                 }.Where(Directory.Exists))
        {
            var options = new EnumerationOptions { RecurseSubdirectories = folder != Path.GetTempPath(), IgnoreInaccessible = true };
            foreach (var file in Directory.EnumerateFiles(folder, "*", options))
            {
                try
                {
                    var info = new FileInfo(file);
                    if (info.LastWriteTime < started || info.Length > 2_000_000)
                    {
                        continue;
                    }

                    var content = File.ReadAllText(file);
                    Assert.DoesNotContain(Secret, content, StringComparison.Ordinal);
                    Assert.DoesNotContain("Xq9-znacznik-pytania", content, StringComparison.Ordinal);
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // plik zajęty przez inny program — nie nasz
                }
            }
        }
    }

    [Fact]
    public void Polaczenie_ZbudowaneBuilderemBezWstrzykniecIBezHaslaWOpisie()
    {
        var connection = new CdeConnection("serwer", 5432, "cde;Host=zly", "u;Host=zly;Password=x", "ab;Host=zly;Password=x");
        var parsed = new NpgsqlConnectionStringBuilder(connection.BuildConnectionString(TimeSpan.FromSeconds(7)));
        Assert.Equal("serwer", parsed.Host);
        Assert.Equal("cde;Host=zly", parsed.Database);
        Assert.Equal("u;Host=zly;Password=x", parsed.Username);
        Assert.Equal("ab;Host=zly;Password=x", parsed.Password);
        Assert.False(parsed.Pooling);
        Assert.Equal(7, parsed.Timeout);
        Assert.DoesNotContain("ab;Host", connection.ToString(), StringComparison.Ordinal);
    }

    /// <summary>
    /// Strażnik W1: <c>new NpgsqlConnection(tekst)</c> zapisuje tekst połączenia (z hasłem) w statycznym słowniku
    /// <c>Npgsql.PoolManager.Pools</c> do końca procesu, także bez puli. Obsługa CDE łączy się przez źródło na jedno pytanie —
    /// słownik się nie zmienia ani przy sprawdzeniu bazy, ani przy wykonaniu SQL.
    /// </summary>
    [Fact]
    public async Task Npgsql_HasloNieZostajeWStatycznymSlownikuPul()
    {
        var port = FreePort(); // nic tam nie słucha: połączenie odrzucone od razu, bez prawdziwej bazy
        var password = "W1-" + Guid.NewGuid().ToString("N");
        int Pools() => PoolEntries().Count;
        bool PasswordInPools() => PoolEntries().Any(k => k.Contains(password, StringComparison.Ordinal));

        // Kontrola: zwykłe połączenie z tekstu zostawia wpis (inaczej test niczego by nie dowodził).
        var control = new NpgsqlConnectionStringBuilder
        {
            Host = "127.0.0.1", Port = port, Database = "x", Username = "u", Password = "kontrola-" + Guid.NewGuid().ToString("N"), Pooling = false, Timeout = 2,
        }.ConnectionString;
        var before = Pools();
        await Assert.ThrowsAnyAsync<Exception>(async () => { await using var c = new NpgsqlConnection(control); await c.OpenAsync(); });
        Assert.True(Pools() > before);

        before = Pools();
        using var backend = new CdeBackend(() => "http://127.0.0.1:1") { ConnectTimeout = TimeSpan.FromSeconds(2) };
        var connection = new CdeConnection("127.0.0.1", port, "cde", "u", password);
        Assert.False((await backend.CheckDatabaseAsync(connection, CancellationToken.None)).Ok);

        var executor = backend.CreateExecutor(connection);
        var definition = new ToolDefinition("zapytanie_sql", "x", """{"type":"object","properties":{"sql":{"type":"string"}},"additionalProperties":false}""");
        var result = await executor.ExecuteAsync(new ToolCall(definition, JsonDocument.Parse("{\"sql\":\"SELECT 1\"}").RootElement, 1, 1), CancellationToken.None);
        Assert.False(result.Success);
        Assert.DoesNotContain(password, result.Text, StringComparison.Ordinal);
        ((IDisposable)executor).Dispose();

        Assert.Equal(before, Pools());
        Assert.False(PasswordInPools());
    }

    [Fact]
    public async Task Baza_SerwerNieOdpowiada_RozroznionyIBezHasla()
    {
        using var backend = new CdeBackend(() => "http://127.0.0.1:1") { ConnectTimeout = TimeSpan.FromSeconds(3) };
        var check = await backend.CheckDatabaseAsync(new CdeConnection("127.0.0.1", FreePort(), "cde", "u", Secret), CancellationToken.None);
        Assert.False(check.Ok);
        Assert.True(check.ServerUnreachable);
        Assert.Contains("nie odpowiada", check.Error, StringComparison.Ordinal);
        Assert.DoesNotContain(Secret, check.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ListaModeli_ZBramyAlbo503()
    {
        var gateway = new FakeHandler(_ => FakeHandler.Json("""{"models":[{"name":"qwen-test:9b"},{"name":"bielik:11b"}]}"""));
        using (var backend = new CdeBackend(() => "http://127.0.0.1:11435", gateway))
        {
            Assert.Equal(["qwen-test:9b", "bielik:11b"], await backend.ListModelsAsync(CancellationToken.None));
            Assert.Equal("/api/tags", gateway.Requests.Single().Path);
        }

        var down = new FakeHandler(_ => throw new HttpRequestException("odmowa"));
        using (var backend = new CdeBackend(() => "http://127.0.0.1:11435", down))
        {
            await Assert.ThrowsAsync<LlmUnavailableException>(() => backend.ListModelsAsync(CancellationToken.None));
        }
    }

    [Fact]
    public void Wywolanie_BladBezHaslaIWierszeZOstatniegoDopasowania()
    {
        var sql = new HashSet<string> { "zapytanie_sql" };
        var ok = new ExecutedCall { Tool = "zapytanie_sql", Success = true, ArgumentsJson = "{\"sql\":\"SELECT 1\",\"cel\":\"x\"}",
            Result = "kolumny: opis\n(3 wierszy)\n(5 wierszy)" };
        Assert.Equal(5, (int?)CdeServer.DescribeCall(ok, sql, CdeQuestion.NoPerson, t => t ?? "")["wiersze"]);

        var failed = new ExecutedCall { Tool = "zapytanie_sql", Success = false, ArgumentsJson = "{}", Result = "Brak połączenia: " + Secret };
        var json = CdeServer.DescribeCall(failed, sql, CdeQuestion.NoPerson, t => (t ?? "").Replace(Secret, "***", StringComparison.Ordinal));
        Assert.DoesNotContain(Secret, (string?)json["blad"], StringComparison.Ordinal);
    }

    // ---------- Pomocnicze ----------

    private static List<string> PoolEntries()
    {
        var type = typeof(NpgsqlConnection).Assembly.GetType("Npgsql.PoolManager", throwOnError: true)!;
        var pools = (IDictionary)type.GetProperty("Pools", BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)!.GetValue(null)!;
        return pools.Keys.Cast<string>().ToList();
    }

    private static int FreePort()
    {
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        return port;
    }

    private static JsonObject Body(string question = "Ile projektów jest w fazie R?", string? person = Person, string asker = "test")
        => new()
        {
            ["pytanie"] = question,
            ["polaczenie"] = new JsonObject { ["host"] = "serwer", ["port"] = 5432, ["baza"] = "cde", ["uzytkownik"] = "u", ["haslo"] = Secret },
            ["osoba"] = person,
            ["historia"] = new JsonArray(),
            ["pytajacy"] = asker,
        };

    private static string FindProfile(string name)
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            var candidate = Path.Combine(dir.FullName, "profile", name);
            if (File.Exists(Path.Combine(candidate, "profil.json")))
            {
                return candidate;
            }

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Nie ma folderu profile\\" + name);
    }

    private static void CopyFolder(string from, string to)
    {
        Directory.CreateDirectory(to);
        foreach (var file in Directory.GetFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, file));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(file, target);
        }
    }

    /// <summary>Kroki modelu w formacie harnessu.</summary>
    private static class Step
    {
        public static string Sql(string sql, string goal)
            => new JsonObject
            {
                ["krok"] = "wywolania",
                ["wywolania"] = new JsonArray(new JsonObject { ["narzedzie"] = "zapytanie_sql", ["argumenty"] = new JsonObject { ["sql"] = sql, ["cel"] = goal } }),
            }.ToJsonString();

        public static string Answer(string text) => new JsonObject { ["krok"] = "odpowiedz", ["tekst"] = text }.ToJsonString();

        public static string Question(string text) => new JsonObject { ["krok"] = "pytanie", ["tekst"] = text }.ToJsonString();
    }

    /// <summary>Atrapa zaplecza: lista modeli, sprawdzenie bazy, wykonawca SQL i model z przygotowanymi krokami.</summary>
    private sealed class FakeBackend(params string[] steps) : ICdeBackend
    {
        private readonly ConcurrentQueue<string> _steps = new(steps);
        private int _llmCalls;
        private int _checks;
        private int _lists;
        private int _llmsCreated;
        private int _executorsCreated;
        private int _executorsDisposed;

        public IReadOnlyList<string> Models { get; init; } = ["qwen-test:9b"];

        public Exception? ListError { get; init; }

        public Exception? LlmError { get; init; }

        public string? CloudProvider { get; init; }

        public Func<CdeConnection, CdeDatabaseCheck> Check { get; init; } = _ => CdeDatabaseCheck.Success;

        public string SqlResult { get; init; } = "kolumny: n\n1\n(1 wiersz)";

        public Func<CancellationToken, Task>? Wait { get; init; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConcurrentQueue<string> ExecutedSql { get; } = new();

        public List<LlmRequest> Requests { get; } = [];

        public List<CdeLlmSettings> LlmSettings { get; } = [];

        public int LlmCalls => Volatile.Read(ref _llmCalls);

        public int DatabaseChecks => Volatile.Read(ref _checks);

        public int ExecutorsDisposed => Volatile.Read(ref _executorsDisposed);

        /// <summary>Wszystkie wołania zaplecza (także lista modeli z <c>/info</c>).</summary>
        public int TotalCalls => Volatile.Read(ref _lists) + WorkCalls;

        /// <summary>Praca dla pytania: sprawdzenie bazy, klient modelu, wykonawca, wołania modelu.</summary>
        public int WorkCalls => DatabaseChecks + Volatile.Read(ref _llmsCreated) + Volatile.Read(ref _executorsCreated) + LlmCalls;

        public bool LlmDisposed { get; private set; }

        public void Enqueue(string step) => _steps.Enqueue(step);

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _lists);
            return ListError is null ? Task.FromResult(Models) : Task.FromException<IReadOnlyList<string>>(ListError);
        }

        public Task<CdeDatabaseCheck> CheckDatabaseAsync(CdeConnection connection, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _checks);
            return Task.FromResult(Check(connection));
        }

        public IToolExecutor CreateExecutor(CdeConnection connection)
        {
            Interlocked.Increment(ref _executorsCreated);
            return new Executor(this);
        }

        public ILlmClient CreateLlm(CdeLlmSettings settings)
        {
            Interlocked.Increment(ref _llmsCreated);
            lock (LlmSettings)
            {
                LlmSettings.Add(settings);
            }

            return new Llm(this, settings);
        }

        private sealed class Executor(FakeBackend owner) : IToolExecutor, IDisposable
        {
            public Task<ToolResult> ExecuteAsync(ToolCall call, CancellationToken cancellationToken)
            {
                owner.ExecutedSql.Enqueue(call.GetString("sql"));
                return Task.FromResult(ToolResult.Ok(owner.SqlResult));
            }

            public void Dispose() => Interlocked.Increment(ref owner._executorsDisposed);
        }

        private sealed class Llm(FakeBackend owner, CdeLlmSettings settings) : ILlmClient, ICloudAwareLlmClient, IDisposable
        {
            public string ModelName => settings.Model;

            public int ContextLength => settings.ContextLength;

            public string? CloudProviderId => owner.CloudProvider;

            public async Task<LlmResponse> CompleteAsync(LlmRequest request, CancellationToken cancellationToken)
            {
                Interlocked.Increment(ref owner._llmCalls);
                lock (owner.Requests)
                {
                    owner.Requests.Add(request);
                }

                owner.Started.TrySetResult();
                if (owner.LlmError is not null)
                {
                    throw owner.LlmError;
                }

                if (owner.Wait is not null)
                {
                    await owner.Wait(cancellationToken);
                }

                cancellationToken.ThrowIfCancellationRequested();
                return new LlmResponse { Content = owner._steps.TryDequeue(out var step) ? step : Step.Answer("Koniec kroków."), PromptTokens = 1000, OutputTokens = 50 };
            }

            public void Dispose() => owner.LlmDisposed = true;
        }
    }

    /// <summary>Serwer na wolnym porcie 127.0.0.1 z kluczem parowania i klient mówiący kontraktem wersja 2.</summary>
    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(CdeServer server, byte[] key)
        {
            Server = server;
            Key = key;
            Http = NewClient(server);
        }

        public CdeServer Server { get; }

        public byte[] Key { get; }

        public HttpClient Http { get; private set; }

        public static async Task<Fixture> StartAsync(ICdeBackend backend, Func<CdeServiceOptions, CdeServiceOptions>? configure = null, Func<DateTimeOffset>? clock = null)
        {
            var key = CdePairing.GenerateKey();
            var options = new CdeServiceOptions
            {
                Port = 0,
                ProfileFolder = ProfileFolder,
                DefaultModel = () => "qwen-test:9b",
                ComputerName = () => "PC-TEST",
                Version = "test",
                Today = () => new DateTime(2026, 11, 18),
                PairingKey = () => key,
            };
            var server = new CdeServer(configure?.Invoke(options) ?? options, backend, clock);
            await server.StartAsync();
            return new Fixture(server, key);
        }

        /// <summary>Po zmianie portu: klient na nowy adres.</summary>
        public void Rebase()
        {
            Http.Dispose();
            Http = NewClient(Server);
        }

        private static HttpClient NewClient(CdeServer server) => new() { BaseAddress = new Uri(server.LocalUrl), Timeout = TimeSpan.FromSeconds(60) };

        public async Task<(HttpStatusCode Status, JsonObject Json)> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken = default)
        {
            using var response = await Http.SendAsync(request, cancellationToken);
            var text = await response.Content.ReadAsStringAsync(cancellationToken);
            Assert.StartsWith("application/json", response.Content.Headers.ContentType?.MediaType, StringComparison.Ordinal);
            return (response.StatusCode, (JsonObject)JsonNode.Parse(text)!);
        }

        public async Task<JsonObject> GetJsonAsync(string path, HttpStatusCode expected)
        {
            using var request = new HttpRequestMessage(HttpMethod.Get, path);
            request.Headers.Add("X-LokalneAI-Program", "CDE");
            var (status, json) = await SendAsync(request);
            Assert.Equal(expected, status);
            return json;
        }

        /// <summary>Krok 1–3 kontraktu: wyzwanie klienta, wyzwanie serwera i sprawdzenie podpisu.</summary>
        public async Task<(string Nc, string Ns)> HandshakeAsync(byte[]? key = null, bool verifySignature = true)
        {
            var nc = CdePairing.NewChallenge();
            var info = await GetJsonAsync(CdeServer.InfoPath + "?wyzwanie=" + nc, HttpStatusCode.OK);
            var ns = (string)info["wyzwanie"]!;
            if (verifySignature)
            {
                Assert.True(CdePairing.SameSignature(CdePairing.Sign(key ?? Key, nc, ns), (string?)info["podpis"]));
            }

            return (nc, ns);
        }

        /// <summary>Pytanie kontraktem wersja 2: wyzwanie, szyfrowanie, odpowiedź odszyfrowana (gdy przyszła zaszyfrowana).</summary>
        public async Task<(HttpStatusCode Status, JsonObject Json, bool Sealed)> AskAsync(JsonObject body, byte[]? key = null, bool verifySignature = true,
            CancellationToken cancellationToken = default)
        {
            var (nc, ns) = await HandshakeAsync(key, verifySignature);
            return await PostSealedAsync(body.ToJsonString(), nc, ns, key, cancellationToken);
        }

        public async Task<(HttpStatusCode Status, JsonObject Json, bool Sealed)> PostSealedAsync(string plaintext, string nc, string ns, byte[]? key = null,
            CancellationToken cancellationToken = default)
        {
            var session = CdePairing.SessionKey(key ?? Key, nc, ns);
            var cipher = CdePairing.Encrypt(session, Encoding.UTF8.GetBytes(plaintext), CdePairing.QuestionAad);
            using var request = new HttpRequestMessage(HttpMethod.Post, CdeServer.QuestionPath)
            {
                Content = new StringContent(new JsonObject { ["szyfr"] = cipher }.ToJsonString(), Encoding.UTF8, "application/json"),
            };
            request.Headers.Add("X-LokalneAI-Program", "CDE");
            request.Headers.Add(CdeServer.ChallengeHeader, ns);
            var (status, json) = await SendAsync(request, cancellationToken);
            if (json["szyfr"] is not JsonValue sealedValue)
            {
                return (status, json, false);
            }

            var plain = CdePairing.Decrypt(session, (string?)sealedValue, CdePairing.AnswerAad);
            Assert.NotNull(plain);
            return (status, (JsonObject)JsonNode.Parse(plain!)!, true);
        }

        public Task<(HttpStatusCode Status, JsonObject Json)> PostRawAsync(string body, string contentType, CancellationToken cancellationToken = default)
        {
            var request = new HttpRequestMessage(HttpMethod.Post, CdeServer.QuestionPath)
            {
                Content = new StringContent(body, Encoding.UTF8, contentType),
            };
            request.Headers.Add("X-LokalneAI-Program", "CDE");
            return SendAsync(request, cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            Http.Dispose();
            await Server.DisposeAsync();
        }
    }
}
