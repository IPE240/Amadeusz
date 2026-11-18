using System.Collections.Concurrent;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using LokalneAI.Gateway;
using LokalneAI.Harness.Llm;
using LokalneAI.Harness.Session;
using LokalneAI.Harness.Tools;
using Npgsql;

namespace LokalneAI.Core.Tests;

/// <summary>
/// Wejście „obsługa CDE” (<see cref="CdeServer"/>): kontrakt HTTP, bezpieczeństwo i bezstanowość — na 127.0.0.1,
/// z atrapą modelu i bazy (bez Ollamy i PostgreSQL).
/// </summary>
public sealed class CdeServerTests
{
    private const string Person = "0b0c0d0e-1111-4222-8333-944455556666";
    private const string Secret = "TajneHaslo-7f3a91";
    private const string SecretQuestion = "Ile godzin ma projekt Xq9-znacznik-pytania?";
    private static readonly string ProfileFolder = FindProfile("cde");

    [Fact]
    public async Task Info_OpisujeWejscie()
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        var json = await fixture.GetJsonAsync(CdeServer.InfoPath, HttpStatusCode.OK);
        Assert.Equal("LokalneAI", (string?)json["program"]);
        Assert.Equal("cde", (string?)json["usluga"]);
        Assert.Equal(fixture.Server.Port, (int?)json["port"]);
        Assert.Equal("qwen-test:9b", (string?)json["model"]);
        Assert.Equal("cde", (string?)json["umiejetnosci"]![0]);
        Assert.Equal(0, (int?)json["w_toku"]);
        Assert.Equal(4, (int?)json["limit_rownoleglych"]);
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

    [Theory]
    [InlineData("GET", CdeServer.InfoPath)]
    [InlineData("POST", CdeServer.QuestionPath)]
    public async Task Origin_403(string method, string path)
    {
        var backend = new FakeBackend();
        await using var fixture = await Fixture.StartAsync(backend);
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Add("Origin", "http://strona.example");
        request.Headers.Add("X-LokalneAI-Program", "CDE");
        if (method == "POST")
        {
            request.Content = new StringContent(Body().ToJsonString(), Encoding.UTF8, "application/json");
        }

        var (status, json) = await fixture.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("zabronione", (string?)json["kod"]);
        Assert.Equal(0, backend.LlmCalls);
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

    [Fact]
    public async Task ObcyNaglowekHost_403()
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        using var request = new HttpRequestMessage(HttpMethod.Get, CdeServer.InfoPath);
        request.Headers.Add("X-LokalneAI-Program", "CDE");
        request.Headers.Host = "zly.example:" + fixture.Server.Port;
        var (status, json) = await fixture.SendAsync(request);
        Assert.Equal(HttpStatusCode.Forbidden, status);
        Assert.Equal("zabronione", (string?)json["kod"]);
    }

    [Theory]
    [InlineData("GET", "/api/chat")]
    [InlineData("GET", CdeServer.QuestionPath)]
    [InlineData("POST", CdeServer.InfoPath)]
    [InlineData("GET", "/")]
    public async Task InnaSciezka_404(string method, string path)
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        using var request = new HttpRequestMessage(new HttpMethod(method), path);
        request.Headers.Add("X-LokalneAI-Program", "CDE");
        var (status, json) = await fixture.SendAsync(request);
        Assert.Equal(HttpStatusCode.NotFound, status);
        Assert.Equal("nie_ma", (string?)json["kod"]);
    }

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
        var (status, json) = await fixture.AskAsync(Body(question: "Ile godzin przepracowałem w 2025 roku?", person: Person, asker: "login-testowy"));

        Assert.Equal(HttpStatusCode.OK, status);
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
        Assert.Contains("h.person_id = '{{ja}}'", (string?)call["sql"], StringComparison.Ordinal); // bez identyfikatora osoby
        Assert.Equal(1, (int?)call["wiersze"]);
        Assert.Null(call["blad"]);
        Assert.DoesNotContain("1234.5", json["wywolania"]!.ToJsonString(), StringComparison.Ordinal); // wyniki z bazy nie wracają
        Assert.DoesNotContain(Person, json.ToJsonString(), StringComparison.OrdinalIgnoreCase);

        // Wykonawca dostał SQL z podstawionym identyfikatorem osoby (zmienna {{ja}}).
        Assert.Contains("h.person_id = '" + Person + "'", backend.ExecutedSql.Single(), StringComparison.Ordinal);
        // Model: przez bramę z etykietą pytającego, kontekst co najmniej 16 384, notatka z datą.
        Assert.Equal("CDE: login-testowy", backend.LlmSettings.Single().ClientName);
        Assert.True(backend.LlmSettings.Single().ContextLength >= 16384);
        var system = backend.Requests[0].Messages[0].Content;
        Assert.Contains("Dziś jest 2026-11-18.", system, StringComparison.Ordinal);
        Assert.Contains("identyfikator osoby {{ja}}", system, StringComparison.Ordinal);
        Assert.Equal(1, backend.DatabaseChecks);
        Assert.True(backend.LlmDisposed);
    }

    [Fact]
    public async Task Pytanie_BezOsobyUuidZerowyINotatka()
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
        var (status, json) = await fixture.AskAsync(body);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Contains("'00000000-0000-0000-0000-000000000000'", backend.ExecutedSql.Single(), StringComparison.Ordinal);
        Assert.Contains("nie ma osoby w bazie", backend.Requests[0].Messages[0].Content, StringComparison.Ordinal);
        Assert.Null(json["liczby_sprawdzone"]); // odpowiedź bez liczb — „nie dotyczy”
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
        var (status, json) = await fixture.AskAsync(body);
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True((bool?)json["liczby_sprawdzone"]);
        Assert.Contains("nie ma osoby w bazie", backend.Requests[0].Messages[0].Content, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Rozmowa_BezstanowaHistoriaWracaUzupelniona()
    {
        // Tura 1: model dopytuje.
        var backend = new FakeBackend(Step.Question("O który projekt chodzi? Podaj numer."));
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, first) = await fixture.AskAsync(Body(question: "Ile godzin jest na projekcie?", person: Person));
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("pytanie", (string?)first["rodzaj"]);
        Assert.Null(first["liczby_sprawdzone"]);
        var history = first["historia"]!.AsArray();
        Assert.Equal(["user", "assistant"], history.Select(m => (string?)m!["rola"]));
        Assert.Equal("Ile godzin jest na projekcie?", (string?)history[0]!["tresc"]);
        Assert.Equal("O który projekt chodzi? Podaj numer.", (string?)history[1]!["tresc"]);

        // Tura 2: nowa sesja (serwer nic nie pamięta) z historią z odpowiedzi.
        backend.Enqueue(Step.Answer("Dobrze, projekt 1063."));
        var body = Body(question: "1063", person: Person);
        body["historia"] = JsonNode.Parse(history.ToJsonString());
        var (status2, second) = await fixture.AskAsync(body);
        Assert.Equal(HttpStatusCode.OK, status2);
        Assert.Equal("odpowiedz", (string?)second["rodzaj"]);
        Assert.Equal(4, second["historia"]!.AsArray().Count);
        Assert.Equal("1063", (string?)second["historia"]![2]!["tresc"]);

        // Model drugiej tury widział pierwszą wymianę; odpowiedź asystenta w kształcie jego kroku JSON.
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
    public async Task ZleZapytanie_400(string template)
    {
        var json = template
            .Replace("A{{4001}}", new string('A', 4001), StringComparison.Ordinal)
            .Replace("{{21}}", "[" + string.Join(",", Enumerable.Range(0, 21).Select(i => $$"""{"rola":"{{(i % 2 == 0 ? "user" : "assistant")}}","tresc":"x"}""")) + "]", StringComparison.Ordinal)
            .Replace("{{dluga}}", $$"""[{"rola":"user","tresc":"{{new string('x', 20001)}}"}]""", StringComparison.Ordinal);
        var backend = new FakeBackend();
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, body) = await fixture.PostRawAsync(json, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("zle_zapytanie", (string?)body["kod"]);
        Assert.False(string.IsNullOrWhiteSpace((string?)body["blad"]));
        Assert.Equal(0, backend.DatabaseChecks);
        Assert.Equal(0, backend.LlmCalls);
    }

    [Fact]
    public async Task ZlyContentType_400()
    {
        await using var fixture = await Fixture.StartAsync(new FakeBackend());
        var (status, body) = await fixture.PostRawAsync(Body().ToJsonString(), "text/plain");
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("zle_zapytanie", (string?)body["kod"]);
    }

    [Theory]
    [InlineData("nie-ma-takiego:7b")]
    [InlineData("deepseek-v3.1:671b-cloud")]   // model „-cloud” liczy ollama.com — nawet gdy jest na liście
    [InlineData("claude-sonnet-5-5")]
    public async Task ModelSpozaListyAlboWChmurze_400(string model)
    {
        var backend = new FakeBackend { Models = ["qwen-test:9b", "deepseek-v3.1:671b-cloud"] };
        await using var fixture = await Fixture.StartAsync(backend);
        var body = Body();
        body["model"] = model;
        var (status, json) = await fixture.AskAsync(body);
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("zle_zapytanie", (string?)json["kod"]);
        Assert.Equal(0, backend.DatabaseChecks);
        Assert.Equal(0, backend.LlmCalls);
    }

    [Fact]
    public async Task KlientModeluWChmurze_Odrzucony()
    {
        var backend = new FakeBackend(Step.Answer("x")) { CloudProvider = "anthropic" };
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, json) = await fixture.AskAsync(Body());
        Assert.Equal(HttpStatusCode.BadRequest, status);
        Assert.Equal("zle_zapytanie", (string?)json["kod"]);
        Assert.Equal(0, backend.LlmCalls);
    }

    [Fact]
    public async Task WOknieModelWChmurze_UzywaModeluZapasowegoAlbo503()
    {
        var backend = new FakeBackend(Step.Answer("Gotowe."));
        await using (var fixture = await Fixture.StartAsync(backend, o => o with { DefaultModel = () => null, FallbackModel = "qwen-test:9b" }))
        {
            var (status, json) = await fixture.AskAsync(Body());
            Assert.Equal(HttpStatusCode.OK, status);
            Assert.Equal("qwen-test:9b", (string?)json["model"]);
        }

        await using (var fixture = await Fixture.StartAsync(backend, o => o with { DefaultModel = () => null, FallbackModel = "bielik:11b" }))
        {
            var (status, json) = await fixture.AskAsync(Body());
            Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
            Assert.Equal("model_niedostepny", (string?)json["kod"]);
            Assert.Contains("chmurze", (string?)json["blad"], StringComparison.Ordinal);
        }
    }

    [Fact]
    public async Task BazaOdmawia_422PrzedModelemIBezHasla()
    {
        var backend = new FakeBackend(Step.Answer("x"))
        {
            Check = c => new CdeDatabaseCheck(false, "Baza odmówiła logowania użytkownikowi „u” (hasło " + c.Password + ")."),
        };
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, json) = await fixture.AskAsync(Body());
        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Equal("baza_odmowa", (string?)json["kod"]);
        Assert.DoesNotContain(Secret, json.ToJsonString(), StringComparison.Ordinal);
        Assert.Equal(0, backend.LlmCalls);
    }

    [Fact]
    public async Task ModelNiedostepny_503()
    {
        var noModels = new FakeBackend { ListError = new LlmUnavailableException("http://127.0.0.1:11435") };
        await using (var fixture = await Fixture.StartAsync(noModels))
        {
            var (status, json) = await fixture.AskAsync(Body());
            Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
            Assert.Equal("model_niedostepny", (string?)json["kod"]);
        }

        var modelDown = new FakeBackend { LlmError = new LlmUnavailableException("http://127.0.0.1:11435") };
        await using (var fixture = await Fixture.StartAsync(modelDown))
        {
            var (status, json) = await fixture.AskAsync(Body());
            Assert.Equal(HttpStatusCode.ServiceUnavailable, status);
            Assert.Equal("model_niedostepny", (string?)json["kod"]);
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

        var (status, json) = await fixture.AskAsync(Body());
        Assert.Equal((HttpStatusCode)429, status);
        Assert.Equal("zajete", (string?)json["kod"]);
        Assert.Equal(1, (int?)(await fixture.GetJsonAsync(CdeServer.InfoPath, HttpStatusCode.OK))["w_toku"]);

        gate.SetResult();
        Assert.Equal(HttpStatusCode.OK, (await first).Status);
        Assert.Equal(HttpStatusCode.OK, (await fixture.AskAsync(Body())).Status); // miejsce się zwolniło
        Assert.Equal(0, fixture.Server.InProgress);
    }

    [Fact]
    public async Task LimitCzasu_504()
    {
        var backend = new FakeBackend(Step.Answer("Za późno.")) { Wait = ct => Task.Delay(Timeout.Infinite, ct) };
        await using var fixture = await Fixture.StartAsync(backend);
        var body = Body();
        body["limit_czasu_s"] = 1;
        var (status, json) = await fixture.AskAsync(body);
        Assert.Equal(HttpStatusCode.GatewayTimeout, status);
        Assert.Equal("limit_czasu", (string?)json["kod"]);
        Assert.Equal(0, fixture.Server.InProgress);
    }

    [Fact]
    public async Task RozlaczenieKlienta_PrzerywaModel()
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
        var request = fixture.AskAsync(Body(), stop.Token);
        await backend.Started.Task.WaitAsync(TimeSpan.FromSeconds(10));
        stop.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);
        await cancelled.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task ZapytanieZmieniajaceDane_NieDocieraDoBazy()
    {
        var backend = new FakeBackend(
            Step.Sql("DELETE FROM project.project p WHERE p.code = '1063'", "Usuń projekt."),
            Step.Answer("Nie mogę zmieniać danych."));
        await using var fixture = await Fixture.StartAsync(backend);
        var (status, json) = await fixture.AskAsync(Body());
        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Empty(backend.ExecutedSql);
        var call = json["wywolania"]!.AsArray().Single()!;
        Assert.False((bool?)call["ok"]);
        Assert.NotNull((string?)call["blad"]);
    }

    [Fact]
    public async Task ProfilZPoleceniemZmieniajacym_Odrzucony()
    {
        var folder = Path.Combine(Path.GetTempPath(), "LokalneAI_cde_test_" + Guid.NewGuid().ToString("N"));
        CopyFolder(ProfileFolder, folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "narzedzia.json"), """
                {"narzedzia":[{"nazwa":"zapytanie_sql","opis":"SQL","zmienia_model":true,
                  "parametry":{"type":"object","properties":{"sql":{"type":"string"},"cel":{"type":"string"}},"required":["sql","cel"],"additionalProperties":false}}]}
                """);
            var backend = new FakeBackend(Step.Answer("x"));
            await using var fixture = await Fixture.StartAsync(backend, o => o with { ProfileFolder = folder });
            var (status, json) = await fixture.AskAsync(Body());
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
            // Odpowiedź, odmowa bazy z hasłem w komunikacie i wyjątek z treścią pytania i hasłem w komunikacie.
            var ok = new FakeBackend(Step.Answer("Nie wiem."));
            var refused = new FakeBackend { Check = c => new CdeDatabaseCheck(false, "odmowa dla " + c.Password) };
            var crash = new FakeBackend { LlmError = new InvalidOperationException("Boom: " + SecretQuestion + " " + Secret) };
            foreach (var backend in new[] { ok, refused, crash })
            {
                await using var fixture = await Fixture.StartAsync(backend);
                fixture.Server.Activity += (_, a) => activity.Add(a.ToString() + " " + a.Outcome + " " + a.Asker + " " + a.Model);
                var (_, json) = await fixture.AskAsync(Body(question: SecretQuestion, person: Person, asker: "login-testowy"));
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

        // Pliki programu (ustawienia, historia, bledy.log) i katalog tymczasowy: nic nowego z hasłem ani pytaniem.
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
                FileInfo info;
                try
                {
                    info = new FileInfo(file);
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
    public void Polaczenie_ZbudowaneBuilderemBezPuliIBezHaslaWOpisie()
    {
        var connection = new CdeConnection("serwer", 5432, "cde", "u", "ab;Host=zly;Password=x");
        var parsed = new NpgsqlConnectionStringBuilder(connection.BuildConnectionString(TimeSpan.FromSeconds(7)));
        Assert.Equal("serwer", parsed.Host);
        Assert.Equal("ab;Host=zly;Password=x", parsed.Password);
        Assert.False(parsed.Pooling);
        Assert.Equal(7, parsed.Timeout);
        Assert.DoesNotContain("ab;Host", connection.ToString(), StringComparison.Ordinal);
        Assert.Equal("u@serwer:5432/cde", connection.ToString());
    }

    [Fact]
    public async Task Baza_SerwerNieOdpowiada_RozroznionyIBezHasla()
    {
        // Wolny port na 127.0.0.1, na którym nic nie słucha: połączenie odrzucone od razu, bez prawdziwej bazy.
        var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        using var backend = new CdeBackend(() => "http://127.0.0.1:1") { ConnectTimeout = TimeSpan.FromSeconds(3) };
        var check = await backend.CheckDatabaseAsync(new CdeConnection("127.0.0.1", port, "cde", "u", Secret), CancellationToken.None);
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

        public IReadOnlyList<string> Models { get; init; } = ["qwen-test:9b"];

        public Exception? ListError { get; init; }

        public Exception? LlmError { get; init; }

        public string? CloudProvider { get; init; }

        public Func<CdeConnection, CdeDatabaseCheck> Check { get; init; } = _ => CdeDatabaseCheck.Success;

        public string SqlResult { get; init; } = "kolumny: n\n1\n(1 wiersz)";

        /// <summary>Czekanie modelu przed odpowiedzią (limit czasu, równoległość, rozłączenie).</summary>
        public Func<CancellationToken, Task>? Wait { get; init; }

        public TaskCompletionSource Started { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public ConcurrentQueue<string> ExecutedSql { get; } = new();

        public List<LlmRequest> Requests { get; } = [];

        public List<CdeLlmSettings> LlmSettings { get; } = [];

        public int LlmCalls => Volatile.Read(ref _llmCalls);

        public int DatabaseChecks => Volatile.Read(ref _checks);

        public bool LlmDisposed { get; private set; }

        public void Enqueue(string step) => _steps.Enqueue(step);

        public Task<IReadOnlyList<string>> ListModelsAsync(CancellationToken cancellationToken)
            => ListError is null ? Task.FromResult(Models) : Task.FromException<IReadOnlyList<string>>(ListError);

        public Task<CdeDatabaseCheck> CheckDatabaseAsync(CdeConnection connection, CancellationToken cancellationToken)
        {
            Interlocked.Increment(ref _checks);
            return Task.FromResult(Check(connection));
        }

        public IToolExecutor CreateExecutor(CdeConnection connection)
            => new DelegateExecutor((call, _) =>
            {
                ExecutedSql.Enqueue(call.GetString("sql"));
                return Task.FromResult(ToolResult.Ok(SqlResult));
            });

        public ILlmClient CreateLlm(CdeLlmSettings settings)
        {
            lock (LlmSettings)
            {
                LlmSettings.Add(settings);
            }

            return new Llm(this, settings);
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

    /// <summary>Serwer na wolnym porcie 127.0.0.1 i klient HTTP z nagłówkiem programu.</summary>
    private sealed class Fixture : IAsyncDisposable
    {
        private Fixture(CdeServer server)
        {
            Server = server;
            Http = new HttpClient { BaseAddress = new Uri(server.LocalUrl), Timeout = TimeSpan.FromSeconds(60) };
        }

        public CdeServer Server { get; }

        public HttpClient Http { get; }

        public static async Task<Fixture> StartAsync(ICdeBackend backend, Func<CdeServiceOptions, CdeServiceOptions>? configure = null)
        {
            var options = new CdeServiceOptions
            {
                Port = 0,
                ProfileFolder = ProfileFolder,
                DefaultModel = () => "qwen-test:9b",
                ComputerName = () => "PC-TEST",
                Version = "test",
                Today = () => new DateTime(2026, 11, 18),
            };
            var server = new CdeServer(configure?.Invoke(options) ?? options, backend);
            await server.StartAsync();
            return new Fixture(server);
        }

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

        public Task<(HttpStatusCode Status, JsonObject Json)> AskAsync(JsonObject body, CancellationToken cancellationToken = default)
            => PostRawAsync(body.ToJsonString(), "application/json", cancellationToken);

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
