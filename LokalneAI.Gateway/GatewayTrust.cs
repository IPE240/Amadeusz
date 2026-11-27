using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Net.Security;
using System.Security.Cryptography.X509Certificates;

namespace LokalneAI.Gateway;

/// <summary>
/// Klient bram innych komputerów: szyfrowane połączenie (HTTPS, tylko TLS 1.2 i 1.3) z przypiętym certyfikatem i hasło gościa.
/// <list type="bullet">
/// <item><b>Certyfikat:</b> połączenie z adresem (np. <c>pc-ods12:11435</c>) przechodzi tylko z certyfikatem o zapamiętanym
/// odcisku SHA-256 (<see cref="GatewayCertificate"/>); inny odcisk = połączenie przerwane, zanim cokolwiek, także hasło, wyjdzie
/// z tego komputera. Pierwszy odcisk adresu: domyślnie zapamiętywany przy pierwszym połączeniu; z <c>pinOnFirstContact: false</c>
/// (okno Amadeusza, decyzja z 2026-11-27) — nigdy sam: adres bez odcisku jest odrzucany jak zmieniony, dopóki użytkownik nie
/// porówna odcisku z tamtym komputerem i nie potwierdzi go (<see cref="Accept"/>). Tak samo zmianę certyfikatu.</item>
/// <item><b>Hasło gościa:</b> każde zapytanie HTTPS dostaje nagłówek <see cref="GatewayHeaders.Password"/> z hasłem
/// tamtego komputera (z <c>passwordFor</c>, np. z Menedżera poświadczeń). Po zwykłym HTTP hasło nie idzie nigdy.</item>
/// </list>
/// Jeden obiekt na cały program (pamięta problemy z certyfikatami do komunikatów).
/// </summary>
public sealed class GatewayTrust
{
    /// <summary>
    /// Wersje TLS po obu stronach (brama i klient): 1.2 i 1.3. Szyfry wybiera Windows (SChannel); z certyfikatem ECDSA P-256 to
    /// AES-GCM, liczone sprzętowo przez procesor (AES-NI), więc szyfrowanie nie spowalnia liczenia.
    /// </summary>
    public const System.Security.Authentication.SslProtocols TlsProtocols
        = System.Security.Authentication.SslProtocols.Tls12 | System.Security.Authentication.SslProtocols.Tls13;

    private readonly Func<string, string?> _getPin;
    private readonly Action<string, string?> _setPin;
    private readonly Func<Uri, string?> _passwordFor;
    private readonly ConcurrentDictionary<string, string> _memoryPins = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _problems = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, string> _seen = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, bool> _pinnedNow = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, (string Password, DateTime At)> _rejected = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _sharedLock = new();
    private HttpMessageHandler? _shared;

    /// <summary>
    /// <paramref name="getPin"/> i <paramref name="setPin"/>: gdzie trzymać odciski (klucz = <c>host:port</c> małymi literami,
    /// wartość null = zapomnij); null = tylko w pamięci. <paramref name="passwordFor"/>: hasło gościa dla adresu bramy; null = bez hasła.
    /// <paramref name="pinOnFirstContact"/>: true = pierwszy certyfikat adresu zapamiętywany sam (testy, kontrola bez klikania);
    /// false = adres bez zapamiętanego odcisku jest odrzucany, dopóki ktoś nie wywoła <see cref="Accept"/> (okno Amadeusza).
    /// Funkcje są wołane z wątków w tle.
    /// </summary>
    public GatewayTrust(Func<string, string?>? getPin = null, Action<string, string?>? setPin = null, Func<Uri, string?>? passwordFor = null,
        bool pinOnFirstContact = true)
    {
        PinsOnFirstContact = pinOnFirstContact;
        _getPin = getPin ?? (key => _memoryPins.TryGetValue(key, out var pin) ? pin : null);
        _setPin = setPin ?? ((key, pin) =>
        {
            if (pin is null)
            {
                _memoryPins.TryRemove(key, out _);
            }
            else
            {
                _memoryPins[key] = pin;
            }
        });
        _passwordFor = passwordFor ?? (_ => null);
    }

    /// <summary>Pierwszy certyfikat adresu jest zapamiętywany sam (false = tylko po <see cref="Accept"/>).</summary>
    public bool PinsOnFirstContact { get; }

    /// <summary>Klucz odcisku dla adresu: <c>host:port</c> małymi literami.</summary>
    public static string Key(Uri uri)
    {
        ArgumentNullException.ThrowIfNull(uri);
        return uri.Authority.ToLowerInvariant();
    }

    /// <summary>
    /// Nowy łańcuch HTTP dla bram innych komputerów (HttpClient z nim nie używa serwera proxy). Wywołujący zwalnia go razem z HttpClient.
    /// </summary>
    public HttpMessageHandler CreateHandler() => new TrustedHandler(this);

    /// <summary>
    /// Jeden wspólny łańcuch tego obiektu (połączenia TLS wielokrotnego użytku) — dla <c>HttpClient</c> z <c>disposeHandler: false</c>;
    /// nie zwalniać. Używa go <see cref="GatewayServer.ProbeAsync(string, TimeSpan, GatewayTrust, bool, CancellationToken)"/>.
    /// </summary>
    public HttpMessageHandler SharedHandler
    {
        get
        {
            lock (_sharedLock)
            {
                return _shared ??= CreateHandler();
            }
        }
    }

    /// <summary>Połączenia z jednym adresem: sprawdzanie certyfikatu wie, czyj odcisk porównuje (SocketsHttpHandler nie podaje zapytania).</summary>
    private SocketsHttpHandler CreateSockets(Uri uri)
    {
        var sockets = new SocketsHttpHandler
        {
            UseProxy = false,
            AllowAutoRedirect = false, // przekierowanie niosłoby treść i hasło gościa pod inny adres
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            // Krócej niż brama trzyma bezczynne połączenie (30 s) — klient zamyka pierwszy, bez wyścigu o zamknięte połączenie.
            PooledConnectionIdleTimeout = TimeSpan.FromSeconds(15),
        };
        sockets.SslOptions.EnabledSslProtocols = TlsProtocols;
        sockets.SslOptions.RemoteCertificateValidationCallback = (_, certificate, _, _) => Validate(uri, certificate);
        return sockets;
    }

    /// <summary>Opis problemu z certyfikatem tego adresu z ostatniej próby (null = bez problemu).</summary>
    public string? ProblemFor(string key) => _problems.TryGetValue(key.ToLowerInvariant(), out var problem) ? problem : null;

    /// <summary>Odcisk certyfikatu, który ten adres pokazał ostatnio (null = jeszcze nie łączono).</summary>
    public string? SeenFingerprint(string key) => _seen.TryGetValue(key.ToLowerInvariant(), out var fingerprint) ? fingerprint : null;

    /// <summary>Zapamiętany odcisk adresu (null = brak).</summary>
    public string? PinFor(string key) => _getPin(key.ToLowerInvariant());

    /// <summary>Czy odcisk tego adresu został zapamiętany przy ostatnim połączeniu (pierwsze połączenie). Odczyt kasuje znacznik.</summary>
    public bool TakeFirstContact(string key) => _pinnedNow.TryRemove(key.ToLowerInvariant(), out _);

    /// <summary>Świadoma zgoda użytkownika na nowy certyfikat adresu (po „certyfikat się zmienił”).</summary>
    public void Accept(string key, string fingerprint)
    {
        key = key.ToLowerInvariant();
        _setPin(key, fingerprint.Trim().ToUpperInvariant());
        _problems.TryRemove(key, out _);
    }

    /// <summary>Hasło gościa dla adresu (z funkcji podanej w konstruktorze).</summary>
    internal string? PasswordFor(Uri uri) => _passwordFor(uri);

    /// <summary>
    /// Jak długo pamiętać, że adres odrzucił hasło. Przez ten czas to samo hasło nie idzie z pytaniem o opis bramy
    /// (<c>/lokalneai/info</c>, odpytywane co kilka sekund) — inaczej samo odświeżanie listy komputerów zużyłoby 5 prób i tamta brama
    /// zrobiłaby 10 minut przerwy. Zapytania o liczenie dalej niosą hasło (i dostają czytelną odmowę).
    /// </summary>
    internal static readonly TimeSpan RejectedMemory = TimeSpan.FromMinutes(5);

    /// <summary>Czy adres niedawno odrzucił właśnie to hasło (nowe hasło z Menedżera poświadczeń idzie od razu).</summary>
    public bool WasRejected(string key, string password)
        => _rejected.TryGetValue(key.ToLowerInvariant(), out var entry) && entry.Password == password && DateTime.UtcNow - entry.At < RejectedMemory;

    internal void NoteRejected(string key, string password) => _rejected[key.ToLowerInvariant()] = (password, DateTime.UtcNow);

    internal void NoteAccepted(string key) => _rejected.TryRemove(key.ToLowerInvariant(), out _);

    private bool Validate(Uri uri, X509Certificate? certificate)
    {
        var key = Key(uri);
        if (certificate is null)
        {
            _problems[key] = $"{uri.Host} nie pokazał certyfikatu.";
            return false;
        }

        var fingerprint = GatewayCertificate.Fingerprint(certificate);
        _seen[key] = fingerprint;
        var pin = _getPin(key);
        if (pin is null && !PinsOnFirstContact)
        {
            _problems[key] = $"{uri.Host} nie jest jeszcze potwierdzony: odcisk jego certyfikatu ({Short(fingerprint)}…) nikt nie porównał "
                + "z tamtym komputerem. Połączenie przerwane, ani zapytanie, ani hasło nie zostały wysłane. W Ustawieniach → Gdzie liczyć "
                + "zaznacz przy nim „licz” albo wybierz go jako główny — program pokaże pełny odcisk do porównania z jego Ustawieniami → Udostępnianie.";
            return false;
        }

        if (pin is null)
        {
            _setPin(key, fingerprint);
            _pinnedNow[key] = true;
            _problems.TryRemove(key, out _);
            return true;
        }

        if (string.Equals(pin, fingerprint, StringComparison.OrdinalIgnoreCase))
        {
            _problems.TryRemove(key, out _);
            return true;
        }

        _problems[key] = $"Certyfikat {uri.Host} jest inny niż przy pierwszym połączeniu "
            + $"(był {Short(pin)}…, jest {Short(fingerprint)}…). Połączenie przerwane, hasło nie zostało wysłane. "
            + "Jeśli na tamtym komputerze przeinstalowano Amadeusza albo system, w Ustawieniach → Gdzie liczyć zaznacz go jeszcze raz "
            + "(„licz” albo „główny”) i porównaj pełny odcisk z jego Ustawieniami → Udostępnianie, żeby zaufać nowemu.";
        return false;
    }

    private static string Short(string fingerprint) => GatewayCertificate.Describe(fingerprint.Length > 16 ? fingerprint[..16] : fingerprint);

    /// <summary>Kieruje zapytanie do połączeń jego adresu i dokłada hasło gościa do zapytań HTTPS.</summary>
    private sealed class TrustedHandler(GatewayTrust trust) : HttpMessageHandler
    {
        private readonly Dictionary<string, HttpMessageInvoker> _byAddress = new(StringComparer.OrdinalIgnoreCase);
        private bool _disposed;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var uri = request.RequestUri ?? throw new InvalidOperationException("Zapytanie bez adresu.");
            var key = Key(uri);
            HttpMessageInvoker invoker;
            lock (_byAddress)
            {
                ObjectDisposedException.ThrowIf(_disposed, this);
                var address = uri.Scheme + "://" + key;
                if (!_byAddress.TryGetValue(address, out invoker!))
                {
                    invoker = new HttpMessageInvoker(trust.CreateSockets(uri), disposeHandler: true);
                    _byAddress[address] = invoker;
                }
            }

            // Hasło zawsze tego adresu (nie innego komputera z listy) i tylko po HTTPS. Odrzuconego hasła nie powtarzamy przy opisie bramy.
            var isInfo = request.Method == HttpMethod.Get && uri.AbsolutePath.Equals("/lokalneai/info", StringComparison.OrdinalIgnoreCase);
            string? attached = null;
            if (uri.Scheme == Uri.UriSchemeHttps && !request.Headers.Contains(GatewayHeaders.Password)
                && trust.PasswordFor(uri) is { Length: > 0 } password && !(isInfo && trust.WasRejected(key, password)))
            {
                request.Headers.TryAddWithoutValidation(GatewayHeaders.Password, Uri.EscapeDataString(password));
                attached = password;
            }

            var response = await invoker.SendAsync(request, cancellationToken).ConfigureAwait(false);
            if (attached is not null)
            {
                var refusedInfo = isInfo && response.Headers.TryGetValues(GatewayHeaders.GuestAccepted, out var accepted) && accepted.FirstOrDefault() == "0";
                if (response.StatusCode is System.Net.HttpStatusCode.Unauthorized or System.Net.HttpStatusCode.TooManyRequests || refusedInfo)
                {
                    trust.NoteRejected(key, attached);
                }
                else if (response.IsSuccessStatusCode && !isInfo)
                {
                    // Opis bramy przychodzi także bez hasła, więc o przyjęciu hasła świadczy dopiero inna udana odpowiedź.
                    trust.NoteAccepted(key);
                }
            }

            return response;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                lock (_byAddress)
                {
                    _disposed = true;
                    foreach (var invoker in _byAddress.Values)
                    {
                        invoker.Dispose();
                    }

                    _byAddress.Clear();
                }
            }

            base.Dispose(disposing);
        }
    }
}

/// <summary>Hasło gościa do wylosowania (Ustawienia → Udostępnianie → „Wylosuj hasło”).</summary>
public static class GuestPasswordGenerator
{
    /// <summary>Litery i cyfry bez łatwych do pomylenia (0/o/O, 1/i/l/I): 55 znaków, każdy równie prawdopodobny.</summary>
    public const string Alphabet = "abcdefghjkmnpqrstuvwxyzABCDEFGHJKLMNPQRSTUVWXYZ23456789";

    /// <summary>
    /// Losuje hasło gościa: <paramref name="length"/> znaków z <see cref="Alphabet"/> (domyślnie 20, ok. 115 bitów) w grupach po 4
    /// rozdzielonych myślnikiem, np. <c>k7Rm-2xPq-Tz9a-Hb4n-Wc3s</c> — łatwe do przepisania, trudne do zgadnięcia. Losowanie
    /// kryptograficzne (<see cref="System.Security.Cryptography.RandomNumberGenerator"/>).
    /// </summary>
    public static string Generate(int length = 20)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(length, 8);
        var text = new System.Text.StringBuilder(length + length / 4);
        for (var i = 0; i < length; i++)
        {
            if (i > 0 && i % 4 == 0)
            {
                text.Append('-');
            }

            text.Append(Alphabet[System.Security.Cryptography.RandomNumberGenerator.GetInt32(Alphabet.Length)]);
        }

        return text.ToString();
    }
}

/// <summary>Sprawdzanie hasła gościa po stronie bramy-gospodarza.</summary>
internal static class GuestPassword
{
    /// <summary>
    /// Czy zapytanie niesie dobre hasło: nagłówek <see cref="GatewayHeaders.Password"/> (zakodowany jak w adresie),
    /// <c>Authorization: Bearer hasło</c> (programy zgodne z API OpenAI — klucz API = hasło gościa) albo
    /// <c>Authorization: Basic</c> (login dowolny, np. <c>curl -u gosc:hasło</c>). Porównanie w stałym czasie.
    /// </summary>
    public static bool Matches(IEnumerable<string> candidates, string expected)
    {
        var want = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(expected));
        var ok = false;
        foreach (var candidate in candidates)
        {
            var got = System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(candidate));
            ok |= System.Security.Cryptography.CryptographicOperations.FixedTimeEquals(got, want);
        }

        return ok;
    }

    /// <summary>Hasła, które przyniosło zapytanie (z nagłówka Amadeusza i z <c>Authorization</c>).</summary>
    public static List<string> Candidates(string? passwordHeader, string? authorization)
    {
        var result = new List<string>();
        if (!string.IsNullOrWhiteSpace(passwordHeader))
        {
            try
            {
                result.Add(Uri.UnescapeDataString(passwordHeader.Trim()));
            }
            catch (UriFormatException)
            {
                // Uszkodzony nagłówek — jakby go nie było.
            }
        }

        if (!string.IsNullOrWhiteSpace(authorization) && AuthenticationHeaderValue.TryParse(authorization, out var value) && value.Parameter is { Length: > 0 } parameter)
        {
            if (value.Scheme.Equals("Bearer", StringComparison.OrdinalIgnoreCase))
            {
                result.Add(parameter);
            }
            else if (value.Scheme.Equals("Basic", StringComparison.OrdinalIgnoreCase))
            {
                try
                {
                    var pair = System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(parameter));
                    var colon = pair.IndexOf(':');
                    result.Add(colon >= 0 ? pair[(colon + 1)..] : pair);
                }
                catch (FormatException)
                {
                    // To nie Base64 — pomijamy.
                }
            }
        }

        return result;
    }
}

/// <summary>Blokada po błędnych hasłach: 5 złych haseł z jednego adresu w ciągu 10 minut = 10 minut przerwy.</summary>
internal sealed class GuestLockout(Func<DateTimeOffset>? clock = null)
{
    public const int MaxFailures = 5;

    public static readonly TimeSpan Window = TimeSpan.FromMinutes(10);

    private readonly Func<DateTimeOffset> _clock = clock ?? (() => DateTimeOffset.UtcNow);
    private readonly Dictionary<string, (int Failures, DateTimeOffset First, DateTimeOffset? Until)> _state = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Czy adres ma przerwę; <paramref name="left"/> = ile jeszcze.</summary>
    public bool IsLocked(string address, out TimeSpan left)
    {
        lock (_state)
        {
            left = TimeSpan.Zero;
            if (!_state.TryGetValue(address, out var entry) || entry.Until is not { } until)
            {
                return false;
            }

            var now = _clock();
            if (now >= until)
            {
                _state.Remove(address);
                return false;
            }

            left = until - now;
            return true;
        }
    }

    /// <summary>Złe hasło z adresu; zwraca true, gdy właśnie zaczęła się przerwa.</summary>
    public bool Fail(string address)
    {
        lock (_state)
        {
            var now = _clock();
            var entry = _state.TryGetValue(address, out var found) && now - found.First < Window ? found : (0, now, null);
            entry.Failures++;
            if (entry.Failures >= MaxFailures)
            {
                entry.Until = now + Window;
            }

            _state[address] = entry;
            if (_state.Count > 1000)
            {
                // Ochrona pamięci przy zalewie adresów: zostają tylko trwające przerwy.
                foreach (var key in _state.Where(p => p.Value.Until is null).Select(p => p.Key).ToList())
                {
                    _state.Remove(key);
                }
            }

            return entry.Until is not null;
        }
    }

    /// <summary>Dobre hasło: licznik błędów adresu znika.</summary>
    public void Succeed(string address)
    {
        lock (_state)
        {
            _state.Remove(address);
        }
    }
}
