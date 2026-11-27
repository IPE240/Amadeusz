using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace LokalneAI.Gateway;

/// <summary>
/// Czy Ollama tego komputera jest dostępna z sieci z pominięciem bramy (zasada: Ollama słucha tylko na 127.0.0.1, inne komputery
/// wchodzą wyłącznie przez bramę — z hasłem gościa i szyfrowaniem). Dwa sprawdzenia:
/// <list type="bullet">
/// <item>zmienna <c>OLLAMA_HOST</c> (procesu, użytkownika i komputera) jest pusta albo wskazuje 127.0.0.1 / localhost / ::1;</item>
/// <item>próba połączenia TCP z portem Ollamy na adresach kart sieciowych tego PC się nie udaje. To tylko próba połączenia:
/// niczego nie otwiera, nie wysyła danych i od razu się rozłącza.</item>
/// </list>
/// </summary>
public static class OllamaExposure
{
    /// <summary>Zmienna, którą Ollama czyta przy starcie: adres i port, na którym słucha.</summary>
    public const string HostVariable = "OLLAMA_HOST";

    /// <summary>Port Ollamy, gdy nic innego go nie mówi.</summary>
    public const int DefaultOllamaPort = 11434;

    /// <summary>Ostrzeżenie dla użytkownika (decyzja właściciela z 2026-11-27: liczenie tylko przez Amadeusza).</summary>
    public const string Warning = "Ollama jest dostępna w sieci z pominięciem Amadeusza — bez hasła i szyfrowania; usuń zmienną OLLAMA_HOST i uruchom Ollamę ponownie";

    /// <summary>Jak długo czekać na połączenie z jednym adresem (z tym samym komputerem odmowa przychodzi od razu).</summary>
    internal static readonly TimeSpan ConnectTimeout = TimeSpan.FromMilliseconds(700);

    /// <summary>
    /// Sprawdza Ollamę tego PC na prawdziwym środowisku: <c>OLLAMA_HOST</c> z trzech miejsc i połączenie z portem z
    /// <paramref name="ollamaUrl"/> (oraz z <c>OLLAMA_HOST</c>) na adresach kart sieciowych. Zwraca opis problemu albo null.
    /// </summary>
    public static Task<string?> CheckAsync(string? ollamaUrl, CancellationToken cancellationToken = default)
        => CheckAsync(ReadVariable, LocalAddresses(), PortOf(ollamaUrl), CanConnectAsync, cancellationToken);

    /// <summary>
    /// Sprawdzenie z podanym środowiskiem (testy): <paramref name="readHost"/> czyta <c>OLLAMA_HOST</c> z danego miejsca,
    /// <paramref name="canConnect"/> próbuje połączenia TCP z adresem i portem. Zwraca opis problemu albo null.
    /// </summary>
    public static async Task<string?> CheckAsync(
        Func<EnvironmentVariableTarget, string?> readHost, IEnumerable<IPAddress> addresses, int port,
        Func<IPAddress, int, CancellationToken, Task<bool>> canConnect, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(readHost);
        ArgumentNullException.ThrowIfNull(canConnect);
        var findings = new List<string>();
        var ports = new List<int> { port is > 0 and <= 65535 ? port : DefaultOllamaPort };
        var machineLevel = false;
        foreach (var (target, where) in new[]
        {
            (EnvironmentVariableTarget.Process, "w tym programie"),
            (EnvironmentVariableTarget.User, "dla konta użytkownika"),
            (EnvironmentVariableTarget.Machine, "dla całego komputera"),
        })
        {
            string? value;
            try
            {
                value = readHost(target);
            }
            catch (System.Security.SecurityException)
            {
                continue;
            }

            var (loopback, hostPort) = ParseHost(value);
            if (hostPort is int listening && !ports.Contains(listening))
            {
                ports.Add(listening);
            }

            if (!loopback)
            {
                findings.Add($"{HostVariable}={Clean(value)} {where}");
                machineLevel |= target == EnvironmentVariableTarget.Machine;
            }
        }

        var targets = (addresses ?? [])
            .Select(LanAccess.Normalize)
            .Where(a => !IPAddress.IsLoopback(a) && !a.Equals(IPAddress.Any) && !a.Equals(IPAddress.IPv6Any)
                && (a.AddressFamily == AddressFamily.InterNetwork || (a.AddressFamily == AddressFamily.InterNetworkV6 && !a.IsIPv6LinkLocal)))
            .Distinct()
            .Take(16)
            .ToList();
        var attempts = targets.SelectMany(a => ports.Select(p => (Address: a, Port: p))).ToList();
        var results = await Task.WhenAll(attempts.Select(async t =>
        {
            try
            {
                return (t.Address, t.Port, Open: await canConnect(t.Address, t.Port, cancellationToken).ConfigureAwait(false));
            }
            catch (Exception e) when (e is SocketException or IOException or ObjectDisposedException
                || (e is OperationCanceledException && !cancellationToken.IsCancellationRequested))
            {
                return (t.Address, t.Port, Open: false);
            }
        })).ConfigureAwait(false);

        foreach (var open in results.Where(r => r.Open).GroupBy(r => r.Port))
        {
            findings.Add($"port {open.Key.ToString(CultureInfo.InvariantCulture)} odpowiada na adresie {string.Join(", ", open.Select(r => r.Address))}");
        }

        return findings.Count == 0
            ? null
            : Warning + " (" + string.Join("; ", findings) + ")." + (machineLevel ? " Zmienną ustawioną dla całego komputera usuwa administrator." : "");
    }

    /// <summary>
    /// Czyta wartość <c>OLLAMA_HOST</c> tak jak Ollama: <c>[schemat://]host[:port][/ścieżka]</c>. Zwraca, czy to tylko ten komputer
    /// (pusta, 127.x, localhost, ::1), i port, gdy podany (albo domyślny dla http/https). Pusty host z portem (<c>:11434</c>),
    /// <c>0.0.0.0</c>, <c>::</c>, adres karty albo nazwa komputera = słucha w sieci.
    /// </summary>
    internal static (bool Loopback, int? Port) ParseHost(string? value)
    {
        var text = (value ?? "").Trim().Trim('"', '\'').Trim();
        if (text.Length == 0)
        {
            return (true, null);
        }

        int? defaultPort = null;
        var schemeEnd = text.IndexOf("://", StringComparison.Ordinal);
        if (schemeEnd >= 0)
        {
            var scheme = text[..schemeEnd].ToLowerInvariant();
            defaultPort = scheme == "http" ? 80 : scheme == "https" ? 443 : null;
            text = text[(schemeEnd + 3)..];
        }

        var slash = text.IndexOf('/');
        if (slash >= 0)
        {
            text = text[..slash];
        }

        string host;
        int? port = defaultPort;
        if (text.StartsWith('['))
        {
            var close = text.IndexOf(']');
            host = close > 0 ? text[1..close] : text.Trim('[', ']');
            if (close > 0 && close + 1 < text.Length && text[close + 1] == ':' && int.TryParse(text[(close + 2)..], NumberStyles.None, CultureInfo.InvariantCulture, out var p6))
            {
                port = p6;
            }
        }
        else if (text.Count(c => c == ':') == 1)
        {
            var colon = text.IndexOf(':');
            host = text[..colon];
            if (int.TryParse(text[(colon + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var p4))
            {
                port = p4;
            }
        }
        else
        {
            host = text; // bez portu albo IPv6 bez nawiasów
        }

        port = port is > 0 and <= 65535 ? port : null;
        if (host.Length == 0)
        {
            return (false, port); // „:11434” — Ollama słucha na wszystkich kartach
        }

        if (host.Equals("localhost", StringComparison.OrdinalIgnoreCase))
        {
            return (true, port);
        }

        return (IPAddress.TryParse(host, out var address) && IPAddress.IsLoopback(address), port);
    }

    /// <summary>Port z adresu Ollamy (np. <c>http://127.0.0.1:11434</c>); bez adresu — 11434.</summary>
    internal static int PortOf(string? ollamaUrl)
        => Uri.TryCreate((ollamaUrl ?? "").Trim(), UriKind.Absolute, out var uri) && uri.Port > 0 ? uri.Port : DefaultOllamaPort;

    private static string? ReadVariable(EnvironmentVariableTarget target) => Environment.GetEnvironmentVariable(HostVariable, target);

    /// <summary>Adresy kart sieciowych tego PC (bez pętli zwrotnej): na nich nie może odpowiadać port Ollamy.</summary>
    private static IEnumerable<IPAddress> LocalAddresses() => LanAccess.LocalNetworks().Select(n => n.Address);

    /// <summary>Sama próba połączenia TCP (bez danych) z krótkim limitem czasu; true = ktoś na tym porcie przyjął połączenie.</summary>
    private static async Task<bool> CanConnectAsync(IPAddress address, int port, CancellationToken cancellationToken)
    {
        using var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        limit.CancelAfter(ConnectTimeout);
        try
        {
            await socket.ConnectAsync(new IPEndPoint(address, port), limit.Token).ConfigureAwait(false);
            return true;
        }
        catch (SocketException)
        {
            return false;
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return false;
        }
    }

    private static string Clean(string? value)
    {
        var text = new string((value ?? "").Where(c => !char.IsControl(c)).ToArray()).Trim();
        return text.Length > 80 ? text[..80] + "…" : text;
    }
}
