using System.Net;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.Json.Nodes;
using LokalneAI.Gateway;

namespace LokalneAI.Core.Tests;

/// <summary>
/// Zabezpieczenia sieci z 2026-11-27: limity gości (opcje modelu, długość odpowiedzi, czas liczenia, połączenia, pełna kolejka),
/// tylko TLS 1.2/1.3, potwierdzanie odcisku przed pierwszym połączeniem, Ollama widoczna w sieci, „kto liczył” i losowane hasło gościa.
/// Inne komputery grają bramy na 127.0.0.1 (<see cref="GatewayOptions.LoopbackCountsAsLan"/>) — w sieci nic się nie otwiera.
/// </summary>
public sealed class GatewaySecurityTests
{
    private const string Haslo = "zielony-most-7";

    private static GatewayOptions Sharing(HttpMessageHandler ollama, string name = "PC-A") => new()
    {
        Port = 0, DiscoveryPort = 0, MachineName = name, UpstreamHandler = ollama, LoopbackCountsAsLan = true, ShareOnLan = true, GuestPassword = Haslo,
    };

    // ---------------------------------------------------------------- opcje modelu i długość odpowiedzi

    [Fact]
    public void Limity_GoscTylkoDozwoloneOpcje_NumPredictPrzyciety()
    {
        var options = new GatewayOptions { MachineName = "PC-A", MaxContextForOthers = 16384, MaxPredictForOthers = 4096 };
        var body = JsonNode.Parse("""
            {"model":"m","options":{"num_gpu":0,"num_thread":512,"num_batch":9000000,"main_gpu":1,"use_mmap":false,"use_mlock":true,
             "numa":true,"low_vram":true,"NUM_GPU":0,"temperature":0.3,"top_k":20,"seed":7,"stop":["x"],"num_predict":-1}}
            """)!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(body, "/api/chat", options));
        var kept = body["options"]!.AsObject().Select(p => p.Key).OrderBy(k => k, StringComparer.Ordinal).ToList();
        Assert.Equal(["num_ctx", "num_predict", "seed", "stop", "temperature", "top_k"], kept);
        Assert.Equal(4096, (int?)body["options"]!["num_predict"]); // -1 = „bez końca” → limit tego PC
        Assert.Equal(16384, (int?)body["options"]!["num_ctx"]);

        foreach (var (asked, expected) in new[] { ("100", 100), ("4096", 4096), ("99999", 4096), ("0", 4096), ("\"500\"", 4096) })
        {
            var generate = JsonNode.Parse($$$"""{"model":"m","options":{"num_predict":{{{asked}}}}}""")!.AsObject();
            Assert.Null(GatewayServer.ApplyLimitsForOthers(generate, "/api/generate", options));
            Assert.Equal(expected, (int?)generate["options"]!["num_predict"]);
        }

        // Bez num_predict: gość dostaje limit; embeddingi długości odpowiedzi nie mają, ale opcje też są czyszczone.
        var missing = JsonNode.Parse("""{"model":"m"}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(missing, "/api/chat", options));
        Assert.Equal(4096, (int?)missing["options"]!["num_predict"]);
        var embed = JsonNode.Parse("""{"model":"m","input":"x","options":{"num_gpu":0,"num_ctx":2048}}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(embed, "/api/embed", options));
        Assert.Null(embed["options"]!["num_gpu"]);
        Assert.Null(embed["options"]!["num_predict"]);
        Assert.Equal(2048, (int?)embed["options"]!["num_ctx"]);

        // 0 = bez limitu długości (opcje dalej czyszczone).
        var unlimited = JsonNode.Parse("""{"model":"m","options":{"num_predict":-1,"num_gpu":0}}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(unlimited, "/api/chat", options with { MaxPredictForOthers = 0 }));
        Assert.Equal(-1, (int?)unlimited["options"]!["num_predict"]);
        Assert.Null(unlimited["options"]!["num_gpu"]);
    }

    [Fact]
    public void Limity_ApiOpenAI_MaxTokensPrzyciete()
    {
        var options = new GatewayOptions { MachineName = "PC-A", MaxContextForOthers = 16384, MaxPredictForOthers = 4096 };
        var none = JsonNode.Parse("""{"model":"m","messages":[]}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(none, "/v1/chat/completions", options));
        Assert.Equal(4096, (int?)none["max_tokens"]);
        Assert.Null(none["options"]);
        Assert.Null(none["keep_alive"]);

        var small = JsonNode.Parse("""{"model":"m","prompt":"x","max_tokens":10}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(small, "/v1/completions", options));
        Assert.Equal(10, (int?)small["max_tokens"]);

        var big = JsonNode.Parse("""{"model":"m","messages":[],"max_tokens":1000000,"max_completion_tokens":-1}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(big, "/v1/chat/completions", options));
        Assert.Equal(4096, (int?)big["max_tokens"]);
        Assert.Equal(4096, (int?)big["max_completion_tokens"]);

        // „options”, gdyby przyszło w API OpenAI, przechodzi te same ograniczenia.
        var smuggled = JsonNode.Parse("""{"model":"m","messages":[],"options":{"num_gpu":0,"num_ctx":65536}}""")!.AsObject();
        Assert.Contains("do 16384 tokenów", GatewayServer.ApplyLimitsForOthers(smuggled, "/v1/chat/completions", options));
        var tidy = JsonNode.Parse("""{"model":"m","messages":[],"options":{"num_gpu":0,"num_predict":-1}}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(tidy, "/v1/chat/completions", options));
        Assert.Null(tidy["options"]!["num_gpu"]);
        Assert.Equal(4096, (int?)tidy["options"]!["num_predict"]);

        var vectors = JsonNode.Parse("""{"model":"m","input":"x"}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(vectors, "/v1/embeddings", options));
        Assert.Null(vectors["max_tokens"]);
    }

    [Fact]
    public async Task Brama_GoscDostajeOczyszczoneZapytanie_ProgramZTegoPcBezZmian()
    {
        var ollama = new SlowOllama(TimeSpan.Zero);
        await using var gateway = new GatewayServer(Sharing(ollama));
        await gateway.StartAsync();
        using var guest = new HttpClient(new GatewayTrust(passwordFor: _ => Haslo).CreateHandler());
        using var local = new HttpClient();

        const string chat = """{"model":"bielik","messages":[],"options":{"num_gpu":0,"num_thread":64,"temperature":0.2}}""";
        using (var answer = await guest.SendAsync(Post(gateway.LanUrl + "/api/chat", chat)))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        var sent = JsonNode.Parse(ollama.Bodies.Last())!["options"]!.AsObject();
        Assert.Null(sent["num_gpu"]);
        Assert.Null(sent["num_thread"]);
        Assert.Equal(0.2, (double?)sent["temperature"]);
        Assert.Equal(4096, (int?)sent["num_predict"]);

        using (var answer = await guest.SendAsync(Post(gateway.LanUrl + "/v1/chat/completions", """{"model":"bielik","messages":[]}""")))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        Assert.Equal(4096, (int?)JsonNode.Parse(ollama.Bodies.Last())!["max_tokens"]);

        // Program z tego komputera ustawia, co chce (to jego karta).
        using (var answer = await local.SendAsync(Post(gateway.LocalUrl + "/api/chat", chat)))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        Assert.Equal(0, (int?)JsonNode.Parse(ollama.Bodies.Last())!["options"]!["num_gpu"]);
    }

    // ---------------------------------------------------------------- czas liczenia, pełna kolejka, połączenia

    [Fact]
    public async Task Brama_ZapytanieGosciaPrzerwanePoLimicieCzasu_ZTegoPcNie()
    {
        var ollama = new SlowOllama(TimeSpan.FromSeconds(1.5));
        var activity = new List<string>();
        await using var gateway = new GatewayServer(Sharing(ollama) with { GuestRequestTimeout = TimeSpan.FromMilliseconds(400) });
        gateway.Activity += (_, text) =>
        {
            lock (activity)
            {
                activity.Add(text);
            }
        };
        await gateway.StartAsync();
        using var guest = new HttpClient(new GatewayTrust(passwordFor: _ => Haslo).CreateHandler());
        using var local = new HttpClient();

        using (var answer = await guest.SendAsync(Post(gateway.LanUrl + "/api/chat", """{"model":"bielik","messages":[]}""")))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
            Assert.Contains("liczyło się dłużej niż", await answer.Content.ReadAsStringAsync());
        }

        Assert.True(ollama.Cancelled >= 1); // Ollama dostała przerwanie, nie liczy dalej
        lock (activity)
        {
            Assert.Contains(activity, a => a.Contains("przerwane po", StringComparison.Ordinal));
        }

        using var mine = await local.SendAsync(Post(gateway.LocalUrl + "/api/chat", """{"model":"bielik","messages":[]}"""));
        Assert.Equal(HttpStatusCode.OK, mine.StatusCode);
        Assert.Empty(gateway.Queue.Snapshot());
    }

    [Fact]
    public async Task Brama_PelnaKolejkaGosci_OdmowaPrzedCzytaniemTresci()
    {
        var ollama = new SlowOllama(TimeSpan.Zero);
        await using var gateway = new GatewayServer(Sharing(ollama) with { MaxWaitingFromOthers = 0 });
        await gateway.StartAsync();
        using var guest = new HttpClient(new GatewayTrust(passwordFor: _ => Haslo).CreateHandler());

        // Treść nie jest nawet JSON-em — przy pełnej kolejce brama jej nie czyta, więc odpowiada 503, nie 400.
        using var answer = await guest.SendAsync(Post(gateway.LanUrl + "/api/chat", "to nie jest json"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, answer.StatusCode);
        Assert.Contains("Kolejka na PC-A jest pełna", await answer.Content.ReadAsStringAsync());
        Assert.Empty(ollama.Bodies);
    }

    [Fact]
    public async Task Brama_LimitPolaczenGosci_NadmiaroweZamykane()
    {
        await using var gateway = new GatewayServer(Sharing(new SlowOllama(TimeSpan.Zero)) with { MaxGuestConnections = 2 });
        await gateway.StartAsync();
        var port = gateway.LanPort;
        using var first = new TcpClient();
        using var second = new TcpClient();
        await first.ConnectAsync(IPAddress.Loopback, port);
        await second.ConnectAsync(IPAddress.Loopback, port);
        Assert.True(await Until(() => gateway.GuestConnections == 2), "Brama nie przyjęła dwóch połączeń");

        using (var guest = new HttpClient(new GatewayTrust(passwordFor: _ => Haslo).CreateHandler()))
        {
            await Assert.ThrowsAsync<HttpRequestException>(() => guest.GetAsync(gateway.LanUrl + "/lokalneai/info"));
        }

        first.Dispose();
        second.Dispose();
        Assert.True(await Until(() => gateway.GuestConnections == 0), "Brama nie zwolniła połączeń");
        using (var guest = new HttpClient(new GatewayTrust(passwordFor: _ => Haslo).CreateHandler()))
        {
            Assert.Contains("PC-A", await guest.GetStringAsync(gateway.LanUrl + "/lokalneai/info"));
        }

        // Port dla programów z tego PC limitu nie ma.
        using var local = new HttpClient();
        Assert.Contains("PC-A", await local.GetStringAsync(gateway.LocalUrl + "/lokalneai/info"));
    }

    // ---------------------------------------------------------------- szyfrowanie

    [Fact]
    public async Task Szyfrowanie_TylkoTls12I13()
    {
        await using var gateway = new GatewayServer(Sharing(new SlowOllama(TimeSpan.Zero)));
        await gateway.StartAsync();

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, gateway.LanPort);
            using var tls = new SslStream(client.GetStream(), false, (_, _, _, _) => true);
            await tls.AuthenticateAsClientAsync(new SslClientAuthenticationOptions { TargetHost = "PC-A" });
            Assert.True(tls.SslProtocol is SslProtocols.Tls12 or SslProtocols.Tls13, "Wynegocjowano " + tls.SslProtocol);
        }

        using (var client = new TcpClient())
        {
            await client.ConnectAsync(IPAddress.Loopback, gateway.LanPort);
            using var tls = new SslStream(client.GetStream(), false, (_, _, _, _) => true);
#pragma warning disable SYSLIB0039 // celowo stara wersja TLS: brama ma jej nie przyjąć
            var old = new SslClientAuthenticationOptions { TargetHost = "PC-A", EnabledSslProtocols = SslProtocols.Tls11 };
#pragma warning restore SYSLIB0039
            await Assert.ThrowsAnyAsync<Exception>(() => tls.AuthenticateAsClientAsync(old));
        }

        Assert.Equal(SslProtocols.Tls12 | SslProtocols.Tls13, GatewayTrust.TlsProtocols);
    }

    // ---------------------------------------------------------------- potwierdzanie odcisku

    [Fact]
    public async Task Potwierdzenie_BezZapamietanegoOdciskuNicNieWychodzi_PoAcceptLiczy()
    {
        var ollama = new SlowOllama(TimeSpan.Zero);
        await using var gateway = new GatewayServer(Sharing(ollama));
        await gateway.StartAsync();
        var pins = new Dictionary<string, string?>();
        var trust = new GatewayTrust(k => pins.GetValueOrDefault(k), (k, pin) => pins[k] = pin, _ => Haslo, pinOnFirstContact: false);
        var key = GatewayTrust.Key(new Uri(gateway.LanUrl!));

        var probe = await GatewayServer.ProbeAsync(gateway.LanUrl!, TimeSpan.FromSeconds(5), trust, checkPassword: true);
        Assert.Null(probe.Info);
        Assert.True(probe.Unconfirmed);
        Assert.False(probe.CertificateChanged);
        Assert.Equal(gateway.CertificateFingerprint, probe.Fingerprint); // odcisk do pokazania w oknie potwierdzenia
        Assert.Contains("nie jest jeszcze potwierdzony", probe.Error);
        Assert.Empty(pins); // nic nie zapamiętane samo

        using var http = new HttpClient(trust.CreateHandler());
        await Assert.ThrowsAsync<HttpRequestException>(() => http.SendAsync(Post(gateway.LanUrl + "/api/chat", """{"model":"bielik","messages":[]}""")));
        Assert.Empty(ollama.Bodies); // zapytanie nie doszło

        trust.Accept(key, probe.Fingerprint!);
        var confirmed = await GatewayServer.ProbeAsync(gateway.LanUrl!, TimeSpan.FromSeconds(5), trust, checkPassword: true);
        Assert.Null(confirmed.Error);
        Assert.False(confirmed.FirstContact);
        using var answer = await http.SendAsync(Post(gateway.LanUrl + "/api/chat", """{"model":"bielik","messages":[]}"""));
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);

        // Zmieniony certyfikat po potwierdzeniu: znów odmowa (CertificateChanged), nie ciche przyjęcie.
        pins[key] = new string('A', 64);
        var fresh = new GatewayTrust(k => pins.GetValueOrDefault(k), (k, pin) => pins[k] = pin, _ => Haslo, pinOnFirstContact: false);
        var changed = await GatewayServer.ProbeAsync(gateway.LanUrl!, TimeSpan.FromSeconds(5), fresh, checkPassword: true);
        Assert.True(changed.CertificateChanged);
        Assert.False(changed.Unconfirmed);
    }

    // ---------------------------------------------------------------- Ollama widoczna w sieci

    [Theory]
    [InlineData(null, true, null)]
    [InlineData("", true, null)]
    [InlineData("127.0.0.1", true, null)]
    [InlineData("127.0.0.1:11500", true, 11500)]
    [InlineData("localhost:11434", true, 11434)]
    [InlineData("\"http://127.0.0.1:11434\"", true, 11434)]
    [InlineData("[::1]:11434", true, 11434)]
    [InlineData("::1", true, null)]
    [InlineData("0.0.0.0", false, null)]
    [InlineData("0.0.0.0:11434", false, 11434)]
    [InlineData(":11434", false, 11434)]
    [InlineData("http://0.0.0.0", false, 80)]
    [InlineData("[::]:11434", false, 11434)]
    [InlineData("10.0.0.5", false, null)]
    [InlineData("PC-ODS12:11434", false, 11434)]
    public void Ollama_ZmiennaOllamaHost(string? value, bool loopback, int? port)
        => Assert.Equal((loopback, port), OllamaExposure.ParseHost(value));

    [Fact]
    public async Task Ollama_WidocznaWSieci_ZmiennaAlboPortNaAdresieKarty()
    {
        var card = IPAddress.Parse("10.0.0.5");
        Task<bool> Closed(IPAddress a, int p, CancellationToken c) => Task.FromResult(false);

        Assert.Null(await OllamaExposure.CheckAsync(_ => null, [card], 11434, Closed));
        Assert.Null(await OllamaExposure.CheckAsync(t => t == EnvironmentVariableTarget.User ? "127.0.0.1:11434" : null, [card], 11434, Closed));

        var variable = await OllamaExposure.CheckAsync(t => t == EnvironmentVariableTarget.User ? "0.0.0.0" : null, [card], 11434, Closed);
        Assert.StartsWith(OllamaExposure.Warning, variable);
        Assert.Contains("OLLAMA_HOST=0.0.0.0 dla konta użytkownika", variable);

        var machine = await OllamaExposure.CheckAsync(t => t == EnvironmentVariableTarget.Machine ? ":11434" : null, [card], 11434, Closed);
        Assert.Contains("administrator", machine);

        // Zmienna w porządku, ale port Ollamy odpowiada na adresie karty (np. przekierowanie portu) — też problem.
        var tried = new List<(IPAddress, int)>();
        Task<bool> OpenOn11500(IPAddress a, int p, CancellationToken c)
        {
            lock (tried)
            {
                tried.Add((a, p));
            }

            return Task.FromResult(p == 11500);
        }

        var port = await OllamaExposure.CheckAsync(t => t == EnvironmentVariableTarget.Process ? "127.0.0.1:11500" : null,
            [card, IPAddress.Loopback, IPAddress.Parse("fe80::1")], 11434, OpenOn11500);
        Assert.Contains("port 11500 odpowiada na adresie 10.0.0.5", port);
        Assert.DoesNotContain(tried, t => IPAddress.IsLoopback(t.Item1)); // pętli zwrotnej się nie sprawdza
        Assert.Contains((card, 11434), tried);
        Assert.Contains((card, 11500), tried);

        // Prawdziwe sprawdzenie na tym komputerze kończy się bez wyjątku (wynik zależy od Ollamy tego PC).
        _ = await OllamaExposure.CheckAsync("http://127.0.0.1:11434");
    }

    [Fact]
    public async Task Ollama_WidocznaWSieci_BramaNieUdostepnia()
    {
        var problem = OllamaExposure.Warning + " (OLLAMA_HOST=0.0.0.0 dla konta użytkownika).";
        var exposed = true;
        await using var gateway = new GatewayServer(Sharing(new SlowOllama(TimeSpan.Zero)) with
        {
            OllamaExposureCheck = _ => Task.FromResult(exposed ? problem : null),
        });
        await gateway.StartAsync();
        Assert.False(gateway.IsListeningOnLan);
        Assert.Null(gateway.LanUrl);
        Assert.Equal(problem, gateway.OllamaExposureProblem);
        Assert.Contains("Nie udostępniam: Ollama jest dostępna w sieci", gateway.LanError);

        exposed = false; // usunięta zmienna, Ollama uruchomiona ponownie
        await gateway.StopAsync();
        await gateway.StartAsync();
        Assert.True(gateway.IsListeningOnLan);
        Assert.Null(gateway.OllamaExposureProblem);
    }

    // ---------------------------------------------------------------- kto liczył

    [Fact]
    public async Task KtoLiczyl_ZdarzeniaDlaZapytanZTegoPc()
    {
        await using var a = new GatewayServer(Sharing(new SlowOllama(TimeSpan.Zero)));
        await a.StartAsync();
        await using var b = new GatewayServer(new GatewayOptions
        {
            Port = 0, DiscoveryPort = 0, MachineName = "PC-B", RemoteUrl = a.LanUrl, RemoteName = "PC-A", Trust = new GatewayTrust(passwordFor: _ => Haslo),
        });
        await b.StartAsync();
        var onA = new List<ComputedRequest>();
        var onB = new List<ComputedRequest>();
        a.Computed += (_, r) =>
        {
            lock (onA)
            {
                onA.Add(r);
            }
        };
        b.Computed += (_, r) =>
        {
            lock (onB)
            {
                onB.Add(r);
            }
        };
        using var http = new HttpClient();

        using (var answer = await http.SendAsync(Post(b.LocalUrl + "/api/chat", """{"model":"bielik","messages":[]}""", "Code: tekla")))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        var remote = Assert.Single(onB);
        Assert.Equal(("Code: tekla", "PC-A", false), (remote.Program, remote.Computer, remote.ThisComputer));
        Assert.Equal(new Uri(a.LanUrl!).Authority, remote.Address);
        lock (onA)
        {
            Assert.Empty(onA); // A liczył dla innego komputera — to nie jego zapytanie
        }

        using (var answer = await http.SendAsync(Post(a.LocalUrl + "/api/chat", """{"model":"bielik","messages":[]}""", "Czat")))
        {
            Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        }

        var local = Assert.Single(onA);
        Assert.Equal(("Czat", "PC-A", true, (string?)null), (local.Program, local.Computer, local.ThisComputer, local.Address));
    }

    // ---------------------------------------------------------------- hasło gościa

    [Fact]
    public void HasloGoscia_LosowaneCzytelneIMocne()
    {
        var passwords = Enumerable.Range(0, 200).Select(_ => GuestPasswordGenerator.Generate()).ToList();
        Assert.Equal(200, passwords.Distinct(StringComparer.Ordinal).Count());
        foreach (var password in passwords)
        {
            Assert.Equal(24, password.Length); // 20 znaków + 4 myślniki
            Assert.Matches("^[^-]{4}(-[^-]{4}){4}$", password);
            Assert.All(password.Replace("-", "", StringComparison.Ordinal), c => Assert.Contains(c, GuestPasswordGenerator.Alphabet));
        }

        Assert.DoesNotContain(GuestPasswordGenerator.Alphabet, c => c is '0' or 'O' or 'o' or '1' or 'l' or 'I' or 'i');
        Assert.True(Math.Log2(GuestPasswordGenerator.Alphabet.Length) * 20 > 110);
        Assert.Throws<ArgumentOutOfRangeException>(() => GuestPasswordGenerator.Generate(6));
    }

    // ---------------------------------------------------------------- pomocnicze

    private static async Task<bool> Until(Func<bool> condition)
    {
        for (var i = 0; i < 60; i++)
        {
            if (condition())
            {
                return true;
            }

            await Task.Delay(50);
        }

        return condition();
    }

    private static HttpRequestMessage Post(string url, string json, string program = "test")
    {
        var message = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        message.Headers.Add(GatewayHeaders.Program, GatewayHeaders.Encode(program));
        return message;
    }

    /// <summary>Udaje Ollamę, która liczy <c>delay</c> (i przerywa, gdy zapytanie zostanie anulowane); zapisuje treści zapytań.</summary>
    private sealed class SlowOllama(TimeSpan delay) : HttpMessageHandler
    {
        private int _cancelled;

        public List<string> Bodies { get; } = [];

        public int Cancelled => Volatile.Read(ref _cancelled);

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            if (body is not null)
            {
                lock (Bodies)
                {
                    Bodies.Add(body);
                }
            }

            if (delay > TimeSpan.Zero && request.RequestUri!.AbsolutePath != "/api/tags")
            {
                try
                {
                    await Task.Delay(delay, cancellationToken);
                }
                catch (OperationCanceledException)
                {
                    Interlocked.Increment(ref _cancelled);
                    throw;
                }
            }

            var json = request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => """{"models":[{"name":"bielik"}]}""",
                "/api/chat" => "{\"message\":{\"content\":\"Dzień dobry\"},\"done\":true,\"prompt_eval_count\":12,\"eval_count\":3}\n",
                _ => """{"choices":[],"usage":{"prompt_tokens":1,"completion_tokens":1}}""",
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/x-ndjson") };
        }
    }
}
