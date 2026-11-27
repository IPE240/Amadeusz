using System.ComponentModel;
using System.Net.Http;
using System.Windows;
using LokalneAI.Core.Storage;
using LokalneAI.Gateway;

namespace LokalneAI.App;

/// <summary>
/// Połączenia okna z bramami innych komputerów: jeden <see cref="GatewayTrust"/> dla „Gdzie liczyć”, podagentów, listy
/// komputerów i wykresu temperatury. Odciski certyfikatów są w ustawieniach (<see cref="AppSettings.GatewayPins"/>),
/// hasła gościa innych komputerów — w Menedżerze poświadczeń Windows (rodzaj <see cref="CredentialKind.Gateway"/>, nazwa =
/// adres komputera). Hasło, na które ten komputer wpuszcza gości, to osobny wpis <see cref="CredentialKind.GatewayGuest"/>.
/// </summary>
internal static class RemoteGateways
{
    private static readonly object Lock = new();
    private static readonly Dictionary<string, string> ComputerByHost = new(StringComparer.OrdinalIgnoreCase);
    private static CredentialVault? _vault;
    private static AppSettings? _settings;
    private static Action? _save;
    private static string? _trialPassword;
    private static bool _memoryPins;
    private static List<StoredCredential>? _cache;
    private static DateTime _cacheRead;

    /// <summary>Wspólny klient bram innych komputerów (przed <see cref="Initialize"/> — odciski w pamięci, bez haseł).</summary>
    public static GatewayTrust Trust { get; private set; } = new();

    /// <summary>
    /// Jeden łańcuch HTTP z <see cref="Trust"/> na cały program — dla <c>OllamaClient</c> i <c>OllamaLlmClient</c> liczących na innym
    /// komputerze (oba nie zwalniają podanego łańcucha).
    /// </summary>
    public static HttpMessageHandler Handler => Trust.SharedHandler;

    /// <summary>
    /// Ustawia źródła odcisków i haseł. Okno nie zapamiętuje odcisku samo (decyzja z 2026-11-27): z adresem bez potwierdzonego
    /// odcisku nie łączy się wcale (ani zapytania, ani hasło), dopóki użytkownik nie porówna odcisku i nie potwierdzi go
    /// (<see cref="AgentMachinesViewModel.ConfirmMachineAsync"/> → <see cref="GatewayTrust.Accept"/>). W kontroli bez klikania
    /// (<paramref name="trial"/>) odciski zostają w pamięci i zapamiętują się przy pierwszym połączeniu (nikt nie kliknie „Tak”),
    /// a hasło gościa z <c>--haslo</c> (<paramref name="trialPassword"/>) ma pierwszeństwo przed Menedżerem poświadczeń.
    /// </summary>
    public static void Initialize(CredentialVault vault, AppSettings settings, Action save, bool trial, string? trialPassword)
    {
        _vault = vault;
        _settings = settings;
        _save = save;
        _memoryPins = trial;
        _trialPassword = string.IsNullOrEmpty(trialPassword) ? null : trialPassword;
        Trust = trial ? new GatewayTrust(passwordFor: PasswordFor) : new GatewayTrust(GetPin, SetPin, PasswordFor, pinOnFirstContact: false);
    }

    /// <summary>Zapamiętuje, jaki komputer odpowiada pod adresem (hasło wpisane pod nazwą komputera działa też dla jego IP).</summary>
    public static void Remember(string host, string computer)
    {
        if (string.IsNullOrWhiteSpace(host) || string.IsNullOrWhiteSpace(computer))
        {
            return;
        }

        lock (Lock)
        {
            ComputerByHost[host.Trim()] = computer.Trim();
        }
    }

    /// <summary>Poświadczenia się zmieniły — następne zapytanie czyta Menedżer od nowa.</summary>
    public static void Invalidate()
    {
        lock (Lock)
        {
            _cache = null;
        }

        Changed?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Hasła gościa innych komputerów się zmieniły — brama sprawdza od nowa komputery, które wcześniej odrzuciły hasło.</summary>
    public static event EventHandler? Changed;

    /// <summary>Czy dla adresu jest zapisane hasło gościa.</summary>
    public static bool HasPassword(Uri uri) => !string.IsNullOrEmpty(PasswordFor(uri));

    /// <summary>Zapisuje hasło gościa innego komputera (okno „wpisz hasło” po odmowie tamtego komputera).</summary>
    public static string? SavePassword(Uri uri, string password)
    {
        if (_vault is null)
        {
            return "Menedżer poświadczeń nie jest dostępny.";
        }

        try
        {
            _vault.Save(new StoredCredential
            {
                Kind = CredentialKind.Gateway,
                Name = uri.Host,
                Host = uri.Host,
                Port = uri.Port == GatewayOptions.DefaultPort ? null : uri.Port,
                Password = password,
            });
            Invalidate();
            return null;
        }
        catch (Exception e) when (e is Win32Exception or ArgumentException)
        {
            return "Nie zapisałem hasła: " + e.Message;
        }
    }

    /// <summary>Hasło, na które ten komputer wpuszcza gości; null = nie ustawione.</summary>
    public static string? ReadGuestPassword()
    {
        try
        {
            return _vault?.Find(CredentialKind.GatewayGuest, Environment.MachineName)?.Password is { Length: > 0 } password ? password : null;
        }
        catch (Win32Exception)
        {
            return null;
        }
    }

    /// <summary>Zapisuje (albo z pustym — usuwa) hasło gości tego komputera; zwraca błąd albo null.</summary>
    public static string? SaveGuestPassword(string? password)
    {
        if (_vault is null)
        {
            return "Menedżer poświadczeń nie jest dostępny.";
        }

        try
        {
            if (string.IsNullOrEmpty(password))
            {
                _vault.Delete(CredentialKind.GatewayGuest, Environment.MachineName);
            }
            else
            {
                _vault.Save(new StoredCredential
                {
                    Kind = CredentialKind.GatewayGuest,
                    Name = Environment.MachineName,
                    Host = Environment.MachineName,
                    User = "gosc",
                    Password = password,
                });
            }

            return null;
        }
        catch (Exception e) when (e is Win32Exception or ArgumentException)
        {
            return "Nie zapisałem hasła: " + e.Message;
        }
    }

    private static string? GetPin(string key)
    {
        var pins = _settings?.GatewayPins;
        return pins is not null && pins.TryGetValue(key, out var pin) ? pin : null;
    }

    private static void SetPin(string key, string? pin)
    {
        if (_settings is null || _memoryPins)
        {
            return;
        }

        lock (Lock)
        {
            // Nowy słownik zamiast zmiany w miejscu: ustawienia zapisuje wątek okna, a odciski czytają wątki w tle.
            var pins = new Dictionary<string, string>(_settings.GatewayPins, StringComparer.OrdinalIgnoreCase);
            if (pin is null)
            {
                pins.Remove(key);
            }
            else
            {
                pins[key] = pin;
            }

            _settings.GatewayPins = pins;
        }

        if (_save is { } save)
        {
            Application.Current?.Dispatcher.InvokeAsync(save);
        }
    }

    private static string? PasswordFor(Uri uri)
    {
        if (_trialPassword is not null)
        {
            return _trialPassword;
        }

        var credentials = Credentials();
        var host = uri.Host;
        var found = credentials.FirstOrDefault(c => Matches(c, host, uri.Port));
        if (found is null)
        {
            string? computer;
            lock (Lock)
            {
                computer = ComputerByHost.GetValueOrDefault(host);
            }

            computer ??= KnownName(host);
            if (computer is not null)
            {
                // Nazwę komputera podaje on sam (bez hasła), więc sama nazwa nie wystarcza: hasło zapisane pod nazwą idzie pod inny
                // adres tylko wtedy, gdy ten adres pokazał ten sam certyfikat co adres, pod którym hasło zapisano.
                found = credentials.FirstOrDefault(c => Matches(c, computer, null) && SameCertificate(uri, c));
            }
        }

        return found?.Password is { Length: > 0 } password ? password : null;
    }

    /// <summary>
    /// Czy adres <paramref name="uri"/> i adres, pod którym zapisano <paramref name="credential"/>, to ten sam komputer: oba mają
    /// zapamiętany odcisk certyfikatu i jest to ten sam odcisk (np. hasło zapisane pod „PC-ODS12”, a połączenie po adresie IP).
    /// Bez zapamiętanego odcisku po którejkolwiek stronie — nie (pierwsze połączenie z nowym adresem idzie bez hasła spod nazwy).
    /// </summary>
    private static bool SameCertificate(Uri uri, StoredCredential credential)
    {
        var pin = Trust.PinFor(GatewayTrust.Key(uri));
        if (string.IsNullOrEmpty(pin))
        {
            return false;
        }

        var port = (credential.Port ?? GatewayOptions.DefaultPort).ToString(System.Globalization.CultureInfo.InvariantCulture);
        foreach (var savedHost in new[] { credential.Host, credential.Name })
        {
            var saved = string.IsNullOrWhiteSpace(savedHost) ? null : Trust.PinFor(savedHost.Trim().ToLowerInvariant() + ":" + port);
            if (!string.IsNullOrEmpty(saved) && string.Equals(saved, pin, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static bool Matches(StoredCredential credential, string host, int? port)
        => (string.Equals(credential.Host, host, StringComparison.OrdinalIgnoreCase) || string.Equals(credential.Name, host, StringComparison.OrdinalIgnoreCase))
            && (port is null || credential.Port is null || credential.Port == port);

    /// <summary>Nazwa komputera z ustawień dla adresu (lista komputerów podagentów, „Gdzie liczyć”).</summary>
    private static string? KnownName(string host)
    {
        var settings = _settings;
        if (settings is null)
        {
            return null;
        }

        foreach (var machine in settings.AgentMachines.ToList())
        {
            if (machine.Name is { Length: > 0 } name && HostOf(machine.Address) == host)
            {
                return name;
            }
        }

        return settings.ComputeOnName is { Length: > 0 } computeName && (HostOf(settings.ComputeOn) == host || HostOf(settings.RemoteAddress) == host)
            ? computeName
            : null;
    }

    private static string? HostOf(string? address)
    {
        try
        {
            return string.IsNullOrWhiteSpace(address) ? null : new Uri(GatewayServer.NormalizeUrl(address)).Host;
        }
        catch (ArgumentException)
        {
            return null;
        }
    }

    private static List<StoredCredential> Credentials()
    {
        lock (Lock)
        {
            if (_cache is not null && DateTime.UtcNow - _cacheRead < TimeSpan.FromSeconds(30))
            {
                return _cache;
            }
        }

        List<StoredCredential> list;
        try
        {
            list = _vault?.List().Where(c => c.Kind == CredentialKind.Gateway).ToList() ?? [];
        }
        catch (Win32Exception)
        {
            list = [];
        }

        lock (Lock)
        {
            _cache = list;
            _cacheRead = DateTime.UtcNow;
        }

        return list;
    }
}
