using System.Net;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json.Nodes;
using LokalneAI.Gateway;

namespace LokalneAI.Core.Tests;

/// <summary>Brama: kolejka, podsieć, adresy, limity dla innych komputerów i przekazywanie zapytań (na 127.0.0.1, bez Ollamy).</summary>
public sealed class GatewayTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 7, 12, 0, 0, TimeSpan.Zero);

    /// <summary>Hasło gościa w próbach (z polskimi literami — idzie zakodowane w nagłówku).</summary>
    private const string Haslo = "próba-gościa-1";

    /// <summary>Hasło do prób z <c>Authorization: Bearer</c> — nagłówki HTTP przyjmują tylko ASCII.</summary>
    private const string HasloAscii = "zielony-most-7";

    [Fact]
    public async Task Kolejka_ZapytaniaTegoPcIdaPrzedInnymiKomputerami()
    {
        var now = T0;
        var queue = new RequestQueue(() => now) { OthersYieldSeconds = 60 };
        var first = await queue.EnterAsync(Item(RequestOrigin.ThisComputer, "A", now), CancellationToken.None);

        now = T0.AddSeconds(1);
        var other = queue.EnterAsync(Item(RequestOrigin.OtherComputer, "B", now), CancellationToken.None);
        now = T0.AddSeconds(2);
        var mine = queue.EnterAsync(Item(RequestOrigin.ThisComputer, "C", now), CancellationToken.None);

        Assert.Equal(["A", "C", "B"], queue.Snapshot().Select(i => i.Computer));
        first.Dispose();
        (await mine).Dispose();
        (await other).Dispose();
        Assert.Empty(queue.Snapshot());
        Assert.Equal(1, queue.ServedForOthers);
    }

    [Fact]
    public async Task Kolejka_InnyKomputerPoMinucieCzekaniaJuzNieUstepuje()
    {
        var now = T0;
        var queue = new RequestQueue(() => now) { OthersYieldSeconds = 60 };
        var running = await queue.EnterAsync(Item(RequestOrigin.ThisComputer, "A", now), CancellationToken.None);
        var other = queue.EnterAsync(Item(RequestOrigin.OtherComputer, "B", now), CancellationToken.None);

        now = T0.AddSeconds(61);
        var mine = queue.EnterAsync(Item(RequestOrigin.ThisComputer, "C", now), CancellationToken.None);
        Assert.Equal(["A", "B", "C"], queue.Snapshot().Select(i => i.Computer));

        running.Dispose();
        var next = queue.Snapshot();
        Assert.Equal(("B", QueueState.Running), (next[0].Computer, next[0].State));
        Assert.Equal(("C", QueueState.Waiting), (next[1].Computer, next[1].State));
        (await other).Dispose();
        (await mine).Dispose();
    }

    [Fact]
    public async Task Kolejka_RozlaczonyKlientIOdrzucenieZnikajaZKolejki()
    {
        var queue = new RequestQueue();
        var running = await queue.EnterAsync(Item(RequestOrigin.ThisComputer, "A", T0), CancellationToken.None);
        using var gone = new CancellationTokenSource();
        var leaving = queue.EnterAsync(Item(RequestOrigin.ThisComputer, "B", T0), gone.Token);
        var rejectedItem = Item(RequestOrigin.OtherComputer, "C", T0);
        var rejected = queue.EnterAsync(rejectedItem, CancellationToken.None);

        gone.Cancel();
        Assert.True(queue.Reject(rejectedItem.Id));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => leaving);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => rejected);
        Assert.Equal(["A"], queue.Snapshot().Select(i => i.Computer));
        Assert.False(queue.Reject(queue.Snapshot()[0].Id)); // zapytań z tego PC się nie odrzuca
        running.Dispose();
    }

    [Fact]
    public async Task Kolejka_DwaMiejscaNarazGdyOllamaLiczyRownolegle()
    {
        var queue = new RequestQueue { Parallel = 2 };
        var a = await queue.EnterAsync(Item(RequestOrigin.ThisComputer, "A", T0), CancellationToken.None);
        var b = queue.EnterAsync(Item(RequestOrigin.OtherComputer, "B", T0), CancellationToken.None);
        var c = queue.EnterAsync(Item(RequestOrigin.OtherComputer, "C", T0), CancellationToken.None);
        Assert.True(b.IsCompleted);
        Assert.False(c.IsCompleted);
        a.Dispose();
        (await b).Dispose();
        (await c).Dispose();
    }

    [Theory]
    [InlineData("10.0.0.17", true)]
    [InlineData("10.0.0.254", true)]
    [InlineData("10.0.1.17", false)]
    [InlineData("192.168.1.5", false)]
    [InlineData("::ffff:10.0.0.9", true)]
    [InlineData("fe80::1234:5678", true)]
    [InlineData("2001:db8::1", false)]
    public void Podsiec_PrzepuszczaTylkoAdresyZSieciTegoKomputera(string address, bool expected)
    {
        var networks = new[] { new LocalNetwork(IPAddress.Parse("10.0.0.20"), 24) };
        Assert.Equal(expected, LanAccess.IsInLocalSubnet(IPAddress.Parse(address), networks));
    }

    [Fact]
    public void Podsiec_OpisIAdresRozgloszeniowy()
    {
        var networks = new[] { new LocalNetwork(IPAddress.Parse("10.0.0.20"), 24), new LocalNetwork(IPAddress.Parse("172.16.5.9"), 20) };
        Assert.Equal("10.0.0.0/24, 172.16.0.0/20", LanAccess.Describe(networks));
        Assert.Equal(["10.0.0.255", "172.16.15.255"], LanAccess.BroadcastAddresses(networks).Select(a => a.ToString()));
        Assert.True(LanAccess.IsLoopback(IPAddress.Parse("::ffff:127.0.0.1")));
    }

    [Theory]
    [InlineData("PC-ODS12", "https://pc-ods12:11435")]
    [InlineData("10.0.0.50", "https://10.0.0.50:11435")]
    [InlineData(" 10.0.0.50:12000/ ", "https://10.0.0.50:12000")]
    [InlineData("http://10.0.0.50", "https://10.0.0.50:11435")] // dawny adres z ustawień: inne komputery tylko szyfrowanie
    [InlineData("http://10.0.0.50:80", "https://10.0.0.50:80")]
    [InlineData("https://PC-ODS12:443", "https://pc-ods12:443")]
    [InlineData("http://127.0.0.1:11435", "http://127.0.0.1:11435")] // brama na tym komputerze zostaje bez TLS
    public void Adres_UzupelniaSchematIPort(string text, string expected)
        => Assert.Equal(expected, GatewayServer.NormalizeUrl(text));

    [Theory]
    [InlineData("")]
    [InlineData("ftp://10.0.0.5")]
    [InlineData("10.0.0.5/api/chat")]
    public void Adres_NiepoprawnyDajeCzytelnyBlad(string text)
        => Assert.Contains("komputer", Assert.Throws<ArgumentException>(() => GatewayServer.NormalizeUrl(text)).Message);

    [Fact]
    public void Limity_ZaDlugiKontekstToBladANieObciecie()
    {
        var options = new GatewayOptions { MachineName = "PC-A", MaxContextForOthers = 16384, KeepAliveForOthers = "5m" };
        var big = JsonNode.Parse("""{"model":"m","options":{"num_ctx":32768},"keep_alive":-1}""")!.AsObject();
        Assert.Contains("do 16384 tokenów", GatewayServer.ApplyLimitsForOthers(big, "/api/chat", options));

        var ok = JsonNode.Parse("""{"model":"m","options":{"num_ctx":16384},"keep_alive":-1}""")!.AsObject();
        Assert.Null(GatewayServer.ApplyLimitsForOthers(ok, "/api/chat", options));
        Assert.Equal("5m", (string?)ok["keep_alive"]);
    }

    [Fact]
    public async Task Brama_PrzepuszczaCzatIListeModeliAleNiePobieranieModeli()
    {
        var ollama = new RecordingOllama();
        await using var gateway = new GatewayServer(new GatewayOptions { Port = 0, DiscoveryPort = 0, MachineName = "PC-A", UpstreamHandler = ollama });
        await gateway.StartAsync();
        using var http = new HttpClient();

        var tags = await http.GetStringAsync(gateway.LocalUrl + "/api/tags");
        Assert.Contains("bielik", tags);

        using var chat = Post(gateway.LocalUrl + "/api/chat", """{"model":"bielik","messages":[{"role":"user","content":"Cześć"}],"stream":true}""", program: "Czat");
        using var answer = await http.SendAsync(chat);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);
        Assert.Contains("\"done\":true", await answer.Content.ReadAsStringAsync());
        var sent = ollama.Requests.Single(r => r.Path == "/api/chat");
        Assert.Contains("Cześć", sent.Body);
        Assert.Equal("Czat", GatewayHeaders.Decode(sent.Program));

        using var pull = await http.PostAsync(gateway.LocalUrl + "/api/pull", new StringContent("""{"model":"x"}"""));
        Assert.Equal(HttpStatusCode.NotFound, pull.StatusCode);
        Assert.DoesNotContain(ollama.Requests, r => r.Path == "/api/pull");
    }

    [Fact]
    public async Task Brama_OdrzucaStronyInternetoweIKomputeryGdyNieUdostepnia()
    {
        var ollama = new RecordingOllama();
        await using var gateway = new GatewayServer(new GatewayOptions
        {
            Port = 0, DiscoveryPort = 0, MachineName = "PC-A", UpstreamHandler = ollama, LoopbackCountsAsLan = true, ShareOnLan = true, GuestPassword = Haslo,
        });
        await gateway.StartAsync();
        var lan = gateway.LanUrl!;
        using var guest = new HttpClient(new GatewayTrust(passwordFor: _ => Haslo).CreateHandler());
        using var shared = await guest.GetAsync(lan + "/api/tags");
        Assert.Equal(HttpStatusCode.OK, shared.StatusCode);

        // Wyłączone udostępnianie = port dla innych komputerów zamknięty (nie tylko odmowa).
        await gateway.ApplyAsync(gateway.Options with { ShareOnLan = false });
        Assert.Null(gateway.LanUrl);
        await Assert.ThrowsAsync<HttpRequestException>(() => guest.GetAsync(lan + "/api/tags"));

        await gateway.ApplyAsync(gateway.Options with { ShareOnLan = true });
        using var http = new HttpClient();
        using var browser = new HttpRequestMessage(HttpMethod.Get, gateway.LocalUrl + "/api/tags");
        browser.Headers.Add("Origin", "https://strona.example");
        using var fromBrowser = await http.SendAsync(browser);
        Assert.Equal(HttpStatusCode.Forbidden, fromBrowser.StatusCode);
        Assert.Single(ollama.Requests);
    }

    [Fact]
    public async Task Brama_BezHaslaGosciaNieUdostepnia()
    {
        await using var gateway = new GatewayServer(new GatewayOptions
        {
            Port = 0, DiscoveryPort = 0, MachineName = "PC-A", UpstreamHandler = new RecordingOllama(), LoopbackCountsAsLan = true, ShareOnLan = true,
        });
        await gateway.StartAsync();
        Assert.False(gateway.IsListeningOnLan);
        Assert.Null(gateway.LanUrl);
        Assert.Contains("hasło dla gości", gateway.LanError);
        Assert.False(gateway.DescribeSelf().Sharing);

        await gateway.ApplyAsync(gateway.Options with { GuestPassword = Haslo });
        Assert.True(gateway.IsListeningOnLan);
        Assert.StartsWith("https://127.0.0.1:", gateway.LanUrl);
    }

    [Fact]
    public async Task Brama_InnyKomputerTylkoZHaslemGoscia_PoPieciuZlychPrzerwa()
    {
        var ollama = new RecordingOllama();
        await using var gateway = new GatewayServer(new GatewayOptions
        {
            Port = 0, DiscoveryPort = 0, MachineName = "PC-A", UpstreamHandler = ollama, LoopbackCountsAsLan = true, ShareOnLan = true, GuestPassword = HasloAscii,
        });
        await gateway.StartAsync();
        var lan = gateway.LanUrl!;
        using var good = new HttpClient(new GatewayTrust(passwordFor: _ => HasloAscii).CreateHandler());
        using var none = new HttpClient(new GatewayTrust().CreateHandler());
        using var wrong = new HttpClient(new GatewayTrust(passwordFor: _ => "zgadywane").CreateHandler());

        // Opis komputera (nazwa, karta) widać w podsieci bez hasła; liczenie i lista modeli — tylko z hasłem.
        Assert.Contains("PC-A", await none.GetStringAsync(lan + "/lokalneai/info"));
        using (var noPassword = await none.GetAsync(lan + "/api/tags"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, noPassword.StatusCode);
            Assert.Contains("hasłem gościa", await noPassword.Content.ReadAsStringAsync());
        }

        using (var ok = await good.GetAsync(lan + "/api/tags"))
        {
            Assert.Equal(HttpStatusCode.OK, ok.StatusCode);
        }

        // Hasło nie idzie dalej do Ollamy.
        Assert.All(ollama.Requests, r => Assert.False(r.HasPassword));

        // Programy zgodne z API OpenAI: klucz API = hasło gościa.
        using (var bearer = new HttpRequestMessage(HttpMethod.Get, lan + "/v1/models"))
        {
            bearer.Headers.Authorization = new AuthenticationHeaderValue("Bearer", HasloAscii);
            using var withBearer = await none.SendAsync(bearer);
            Assert.Equal(HttpStatusCode.OK, withBearer.StatusCode);
        }

        for (var i = 0; i < GuestLockout.MaxFailures - 1; i++)
        {
            using var refused = await wrong.GetAsync(lan + "/api/tags");
            Assert.Equal(HttpStatusCode.Unauthorized, refused.StatusCode);
            Assert.Contains("Złe hasło", await refused.Content.ReadAsStringAsync());
        }

        using (var fifth = await wrong.GetAsync(lan + "/api/tags"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, fifth.StatusCode);
        }

        using var locked = await good.GetAsync(lan + "/api/tags");
        Assert.Equal(HttpStatusCode.TooManyRequests, locked.StatusCode);
        Assert.Contains("Za dużo błędnych haseł", await locked.Content.ReadAsStringAsync());

        // Programy na tym komputerze (HTTP na 127.0.0.1) hasła nie potrzebują.
        using var local = new HttpClient();
        using var fromThisPc = await local.GetAsync(gateway.LocalUrl + "/api/tags");
        Assert.Equal(HttpStatusCode.OK, fromThisPc.StatusCode);
    }

    [Fact]
    public async Task Certyfikat_ZapamietanyPrzyPierwszymPolaczeniu_InnyOdrzucaBezWysylaniaHasla()
    {
        var ollama = new RecordingOllama();
        await using var gateway = new GatewayServer(new GatewayOptions
        {
            Port = 0, DiscoveryPort = 0, MachineName = "PC-A", UpstreamHandler = ollama, LoopbackCountsAsLan = true, ShareOnLan = true, GuestPassword = Haslo,
        });
        await gateway.StartAsync();
        var pins = new Dictionary<string, string?>();
        var trust = new GatewayTrust(key => pins.GetValueOrDefault(key), (key, pin) => pins[key] = pin, _ => Haslo);

        var first = await GatewayServer.ProbeAsync(gateway.LanUrl!, TimeSpan.FromSeconds(5), trust, checkPassword: true);
        Assert.Null(first.Error);
        Assert.True(first.FirstContact);
        Assert.Equal(gateway.CertificateFingerprint, first.Fingerprint);
        Assert.Equal(gateway.CertificateFingerprint, first.Info!.Fingerprint);
        var key = GatewayTrust.Key(new Uri(gateway.LanUrl!));
        Assert.Equal(gateway.CertificateFingerprint, pins[key]);

        var again = await GatewayServer.ProbeAsync(gateway.LanUrl!, TimeSpan.FromSeconds(5), trust, checkPassword: true);
        Assert.Null(again.Error);
        Assert.False(again.FirstContact);

        // Inny certyfikat pod tym samym adresem (np. ktoś podszywa się pod komputer — to zawsze nowe połączenie, sprawdzane od nowa;
        // tu: zapamiętany odcisk jest inny, a klient nie ma jeszcze otwartych połączeń): połączenie przerwane, hasło nie wychodzi.
        var before = ollama.Requests.Count;
        pins[key] = new string('A', 64);
        trust = new GatewayTrust(k => pins.GetValueOrDefault(k), (k, pin) => pins[k] = pin, _ => Haslo);
        var changed = await GatewayServer.ProbeAsync(gateway.LanUrl!, TimeSpan.FromSeconds(5), trust, checkPassword: true);
        Assert.True(changed.CertificateChanged);
        Assert.Contains("inny niż przy pierwszym połączeniu", changed.Error);
        using var http = new HttpClient(trust.CreateHandler());
        await Assert.ThrowsAsync<HttpRequestException>(() => http.GetAsync(gateway.LanUrl + "/api/tags"));
        Assert.Equal(before, ollama.Requests.Count); // po zmianie certyfikatu nic nie doszło do bramy

        // Świadoma zgoda na nowy certyfikat.
        trust.Accept(key, changed.Fingerprint!);
        Assert.Null((await GatewayServer.ProbeAsync(gateway.LanUrl!, TimeSpan.FromSeconds(5), trust, checkPassword: true)).Error);

        var badPassword = new GatewayTrust(key => pins.GetValueOrDefault(key), (k, pin) => pins[k] = pin, _ => "zle");
        var rejected = await GatewayServer.ProbeAsync(gateway.LanUrl!, TimeSpan.FromSeconds(5), badPassword, checkPassword: true);
        Assert.True(rejected.PasswordRejected);
        Assert.Contains("Złe hasło gościa dla PC-A", rejected.Error);
    }

    [Fact]
    public async Task Brama_ZmianaAdresuSieciowegoWylaczaUdostepnianie()
    {
        await using var gateway = new GatewayServer(new GatewayOptions
        {
            Port = 0, DiscoveryPort = 0, MachineName = "PC-A", UpstreamHandler = new RecordingOllama(), LoopbackCountsAsLan = true, ShareOnLan = true, GuestPassword = Haslo,
        });
        await gateway.StartAsync();
        string? stopped = null;
        gateway.SharingStopped += (_, reason) => stopped = reason;

        Assert.False(await gateway.StopSharingIfNetworksChangedAsync([])); // te same sieci — bez zmian
        Assert.True(gateway.IsListeningOnLan);

        Assert.True(await gateway.StopSharingIfNetworksChangedAsync([new LocalNetwork(IPAddress.Parse("192.168.0.10"), 24)]));
        Assert.False(gateway.IsListeningOnLan);
        Assert.False(gateway.Options.ShareOnLan);
        Assert.Null(gateway.LanUrl);
        Assert.Contains("włącz je ponownie świadomie", stopped);
        Assert.Contains("192.168.0.10/24", gateway.LanError);

        using var http = new HttpClient();
        using var local = await http.GetAsync(gateway.LocalUrl + "/api/tags"); // ten komputer dalej liczy
        Assert.Equal(HttpStatusCode.OK, local.StatusCode);
    }

    [Fact]
    public void Haslo_NaglowekAmadeuszaBearerIBasic_PolskieLitery()
    {
        const string password = "Żółw-łódź 7";
        Assert.True(GuestPassword.Matches(GuestPassword.Candidates(Uri.EscapeDataString(password), null), password));
        Assert.True(GuestPassword.Matches(GuestPassword.Candidates(null, "Bearer abc123"), "abc123"));
        var basic = Convert.ToBase64String(Encoding.UTF8.GetBytes("gosc:" + password));
        Assert.True(GuestPassword.Matches(GuestPassword.Candidates(null, "Basic " + basic), password));
        Assert.False(GuestPassword.Matches(GuestPassword.Candidates("inne", "Bearer abc"), password));
        Assert.False(GuestPassword.Matches([], password));
        Assert.Empty(GuestPassword.Candidates(null, "Basic !!!"));
    }

    [Fact]
    public void Haslo_PrzerwaPoPieciuBledachMijaPoDziesieciuMinutach()
    {
        var now = T0;
        var lockout = new GuestLockout(() => now);
        for (var i = 1; i < GuestLockout.MaxFailures; i++)
        {
            Assert.False(lockout.Fail("10.0.0.7"));
        }

        Assert.True(lockout.Fail("10.0.0.7"));
        Assert.True(lockout.IsLocked("10.0.0.7", out var left));
        Assert.Equal(GuestLockout.Window, left);
        Assert.False(lockout.IsLocked("10.0.0.8", out _)); // inny komputer bez przerwy

        now = T0 + GuestLockout.Window;
        Assert.False(lockout.IsLocked("10.0.0.7", out _));

        // Błędy rozłożone na dłużej niż 10 minut nie sumują się.
        for (var i = 0; i < GuestLockout.MaxFailures - 1; i++)
        {
            lockout.Fail("10.0.0.9");
        }

        now += GuestLockout.Window;
        Assert.False(lockout.Fail("10.0.0.9"));
        lockout.Succeed("10.0.0.9");
        Assert.False(lockout.IsLocked("10.0.0.9", out _));
    }

    [Theory]
    [InlineData("10.0.0.20", true)]
    [InlineData("172.16.5.9", true)]
    [InlineData("172.31.255.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.168.1.7", true)]
    [InlineData("100.64.0.5", false)] // CGNAT, np. Tailscale
    [InlineData("169.254.10.1", false)] // APIPA — brak DHCP
    [InlineData("8.8.8.8", false)]
    [InlineData("fe80::1", false)]
    public void Podsiec_UdostepnianieTylkoNaPrywatnymIPv4(string address, bool expected)
        => Assert.Equal(expected, LanAccess.IsPrivateIPv4(IPAddress.Parse(address)));

    [Theory]
    [InlineData("Ethernet", "Intel(R) Ethernet Connection I219-V", false, false)]
    [InlineData("Wi-Fi", "Intel(R) Wi-Fi 6 AX201 160MHz", false, false)]
    [InlineData("OpenVPN TAP", "TAP-Windows Adapter V9", true, false)]
    [InlineData("biuro", "WireGuard Tunnel", true, false)]
    [InlineData("Ethernet 3", "Fortinet SSL VPN Virtual Ethernet Adapter", true, true)]
    [InlineData("Ethernet 4", "Cisco AnyConnect Secure Mobility Client Virtual Miniport Adapter for Windows x64", true, true)]
    [InlineData("Ethernet 5", "PANGP Virtual Ethernet Adapter Secure", true, true)]
    [InlineData("Połączenie sieciowe Bluetooth", "Bluetooth Device (Personal Area Network)", true, false)]
    [InlineData("vEthernet (Default Switch)", "Hyper-V Virtual Ethernet Adapter", false, true)]
    [InlineData("vEthernet (WSL)", "Hyper-V Virtual Ethernet Adapter #2", false, true)]
    [InlineData("VirtualBox Host-Only Network", "VirtualBox Host-Only Ethernet Adapter", false, true)]
    public void Podsiec_KartyVpnIWirtualneRozpoznanePoNazwie(string name, string description, bool vpn, bool virtualCard)
    {
        Assert.Equal(vpn, LanAccess.IsVpnCard(name, description));
        Assert.Equal(virtualCard, LanAccess.IsVirtualCard(name, description));
    }

    [Fact]
    public void Podsiec_PorownanieSieciBezKolejnosci()
    {
        var a = new[] { new LocalNetwork(IPAddress.Parse("10.0.0.20"), 24), new LocalNetwork(IPAddress.Parse("192.168.1.7"), 24) };
        var b = new[] { new LocalNetwork(IPAddress.Parse("192.168.1.7"), 24), new LocalNetwork(IPAddress.Parse("10.0.0.20"), 24) };
        Assert.True(LanAccess.SameNetworks(a, b));
        Assert.False(LanAccess.SameNetworks(a, [new LocalNetwork(IPAddress.Parse("10.0.0.21"), 24)]));
        Assert.False(LanAccess.SameNetworks(a, [new LocalNetwork(IPAddress.Parse("10.0.0.20"), 16), new LocalNetwork(IPAddress.Parse("192.168.1.7"), 24)]));
        Assert.Equal(["10.0.0.20/24", "192.168.1.7/24"], LanAccess.Addresses(b));
    }

    [Fact]
    public void Certyfikat_OdciskSha256IOpisDlaCzlowieka()
    {
        using var certificate = GatewayCertificate.CreateTemporary("PC-ODS12");
        var fingerprint = GatewayCertificate.Fingerprint(certificate);
        Assert.Matches("^[0-9A-F]{64}$", fingerprint);
        Assert.Equal("CN=Amadeusz brama PC-ODS12", certificate.Subject);
        Assert.True(certificate.HasPrivateKey);
        Assert.Equal(16, GatewayCertificate.Describe(fingerprint).Split(' ').Length);
    }

    [Fact]
    public async Task Brama_PrzekazujeZapytanieDoInnegoKomputeraKtoryWidziNazweITrzymaLimity()
    {
        var ollamaOnA = new RecordingOllama();
        await using var a = new GatewayServer(new GatewayOptions
        {
            Port = 0, DiscoveryPort = 0, MachineName = "PC-A", GpuDescription = "RTX 4090, 24 GB",
            UpstreamHandler = ollamaOnA, LoopbackCountsAsLan = true, ShareOnLan = true, MaxContextForOthers = 16384, GuestPassword = Haslo,
        });
        await a.StartAsync();
        var trust = new GatewayTrust(passwordFor: _ => Haslo);
        await using var b = new GatewayServer(new GatewayOptions
        {
            Port = 0, DiscoveryPort = 0, MachineName = "PC-B", RemoteUrl = a.LanUrl, RemoteName = "PC-A", Trust = trust,
        });
        await b.StartAsync();
        var seenOnA = new List<QueueItem>();
        a.Queue.Changed += (_, _) => seenOnA.AddRange(a.Queue.Snapshot());
        using var http = new HttpClient();

        using var chat = Post(b.LocalUrl + "/api/chat", """{"model":"bielik","messages":[],"options":{"num_ctx":8192},"keep_alive":-1}""", program: "Code: tekla");
        using var answer = await http.SendAsync(chat);
        Assert.Equal(HttpStatusCode.OK, answer.StatusCode);

        var sent = ollamaOnA.Requests.Single(r => r.Path == "/api/chat");
        Assert.Contains("\"keep_alive\":\"5m\"", sent.Body);
        Assert.False(sent.HasPassword); // hasło gościa A zostaje na bramie A
        var item = Assert.Single(seenOnA.DistinctBy(i => i.Id));
        Assert.Equal(RequestOrigin.OtherComputer, item.Origin);
        Assert.Equal("PC-B", item.Computer);
        Assert.Equal("Code: tekla", item.Program);
        Assert.Equal(1, a.Queue.ServedForOthers);
        var tokens = Assert.Single(a.Tokens.Snapshot());
        Assert.Equal(("PC-B", false, 1L, 12L, 3L), (tokens.Computer, tokens.IsThisComputer, tokens.Requests, tokens.PromptTokens, tokens.OutputTokens));
        Assert.Empty(b.Tokens.Snapshot()); // B tylko przekazał — liczył A

        using var tooBig = Post(b.LocalUrl + "/api/chat", """{"model":"bielik","messages":[],"options":{"num_ctx":32768}}""", program: "Czat");
        using var refused = await http.SendAsync(tooBig);
        Assert.Equal(HttpStatusCode.BadRequest, refused.StatusCode);
        Assert.Contains("PC-A przyjmuje", await refused.Content.ReadAsStringAsync());

        var probe = await GatewayServer.ProbeAsync(a.LanUrl!, TimeSpan.FromSeconds(5), trust, checkPassword: true);
        Assert.Null(probe.Error);
        Assert.Equal("PC-A", probe.Info!.Computer);
        Assert.Equal("RTX 4090, 24 GB", probe.Info.Gpu);
        Assert.True(probe.Info.Sharing);
        Assert.True(probe.Info.Secure);
        Assert.True(probe.Info.PasswordRequired);

        // B bez hasła do A: czytelny błąd od A, nie cicha odmowa.
        await using var c = new GatewayServer(new GatewayOptions { Port = 0, DiscoveryPort = 0, MachineName = "PC-C", RemoteUrl = a.LanUrl, RemoteName = "PC-A" });
        await c.StartAsync();
        using var noPassword = await http.SendAsync(Post(c.LocalUrl + "/api/chat", """{"model":"bielik","messages":[]}""", program: "Czat"));
        Assert.Equal(HttpStatusCode.Unauthorized, noPassword.StatusCode);
        Assert.Contains("hasłem gościa", await noPassword.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Brama_ZrozumialyBladGdyInnyKomputerNieOdpowiada()
    {
        await using var b = new GatewayServer(new GatewayOptions { Port = 0, DiscoveryPort = 0, MachineName = "PC-B", RemoteUrl = "http://127.0.0.1:1", RemoteName = "PC-X" });
        await b.StartAsync();
        using var http = new HttpClient();
        using var answer = await http.SendAsync(Post(b.LocalUrl + "/api/chat", """{"model":"m","messages":[]}""", program: "Czat"));
        Assert.Equal(HttpStatusCode.BadGateway, answer.StatusCode);
        Assert.Contains("Nie ma połączenia z PC-X", await answer.Content.ReadAsStringAsync());

        var probe = await GatewayServer.ProbeAsync("127.0.0.1:1", TimeSpan.FromSeconds(5));
        Assert.Null(probe.Info);
        Assert.Contains("Nie ma połączenia", probe.Error);
    }

    [Fact]
    public async Task Wyszukiwanie_ZnajdujeBrameKtoraUdostepnia()
    {
        const int port = 41436;
        await using var a = new GatewayServer(new GatewayOptions
        {
            Port = 0, DiscoveryPort = port, MachineName = "PC-A", UpstreamHandler = new RecordingOllama(), LoopbackCountsAsLan = true, ShareOnLan = true,
            GuestPassword = Haslo,
        });
        await a.StartAsync();
        var found = await PeerDiscovery.FindAsync(TimeSpan.FromSeconds(1), port);
        var peer = Assert.Single(found, p => p.Computer == "PC-A");
        Assert.Equal(a.LanPort, peer.Port);
        Assert.Equal("https://127.0.0.1:" + a.LanPort, peer.Url);
        Assert.Equal(a.CertificateFingerprint, peer.Fingerprint);
        Assert.True(peer.PasswordRequired);
    }

    [Fact]
    public void KoniecOdpowiedzi_LiczbyTokenowZOllamyIOpenAI_NieZTresci()
    {
        var tail = new ResponseTail();
        tail.Append(Encoding.UTF8.GetBytes("{\"message\":{\"content\":\"pole \\\"eval_count\\\": 99\"},\"done\":false}\n"));
        tail.Append(Encoding.UTF8.GetBytes(new string('x', 20_000))); // długa odpowiedź: zostaje tylko koniec
        tail.Append(Encoding.UTF8.GetBytes("{\"done\":true,\"prompt_eval_count\":3462,\"eval_count\":33}\n"));
        Assert.Equal((3462, 33), tail.Read());

        var content = new ResponseTail();
        content.Append(Encoding.UTF8.GetBytes("{\"message\":{\"content\":\"\\\"eval_count\\\": 99\"}}"));
        Assert.Equal((0, 0), content.Read());

        var openAi = new ResponseTail();
        openAi.Append(Encoding.UTF8.GetBytes("{\"choices\":[],\"usage\":{\"prompt_tokens\":120,\"completion_tokens\":7,\"total_tokens\":127}}"));
        Assert.Equal((120, 7), openAi.Read());
    }

    [Fact]
    public void Liczniki_SumujaPoKomputerze_ResetZeruje()
    {
        var tally = new TokenTally();
        tally.Add("PC-B", "10.0.0.5", false, 100, 10, DateTimeOffset.Now);
        tally.Add("pc-b", "10.0.0.6", false, 50, 5, DateTimeOffset.Now);
        tally.Add("PC-A", null, true, 7, 1, DateTimeOffset.Now);
        var rows = tally.Snapshot();
        Assert.Equal(2, rows.Count);
        Assert.True(rows[0].IsThisComputer); // ten komputer pierwszy
        Assert.Equal((2L, 150L, 15L, "10.0.0.6"), (rows[1].Requests, rows[1].PromptTokens, rows[1].OutputTokens, rows[1].Address));

        tally.Load(rows, new DateTimeOffset(2026, 11, 1, 8, 0, 0, TimeSpan.Zero));
        Assert.Equal(2, tally.Snapshot().Count);
        tally.Reset();
        Assert.Empty(tally.Snapshot());
        Assert.True(tally.Since > DateTimeOffset.Now.AddMinutes(-1));
    }

    private static QueueItem Item(RequestOrigin origin, string computer, DateTimeOffset arrived)
        => new(origin, computer, "127.0.0.1", "test", "m", arrived);

    private static HttpRequestMessage Post(string url, string json, string program)
    {
        var message = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent(json, Encoding.UTF8) };
        message.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        message.Headers.Add(GatewayHeaders.Program, GatewayHeaders.Encode(program));
        return message;
    }

    /// <summary>Udaje Ollamę za bramą: zapisuje ścieżkę, treść, nagłówek programu i czy doszło jakieś hasło.</summary>
    private sealed class RecordingOllama : HttpMessageHandler
    {
        public List<(string Path, string? Body, string? Program, bool HasPassword)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            var program = request.Headers.TryGetValues(GatewayHeaders.Program, out var values) ? values.FirstOrDefault() : null;
            var hasPassword = request.Headers.Authorization is not null || request.Headers.Contains(GatewayHeaders.Password);
            lock (Requests)
            {
                Requests.Add((request.RequestUri!.AbsolutePath, body, program, hasPassword));
            }

            var json = request.RequestUri!.AbsolutePath switch
            {
                "/api/tags" => """{"models":[{"name":"bielik"}]}""",
                "/api/chat" => "{\"message\":{\"content\":\"Dzień\"},\"done\":false}\n{\"message\":{\"content\":\" dobry\"},\"done\":true,\"prompt_eval_count\":12,\"eval_count\":3}\n",
                _ => "{}",
            };
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(json, Encoding.UTF8, "application/x-ndjson") };
        }
    }
}
