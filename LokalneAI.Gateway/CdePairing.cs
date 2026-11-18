using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace LokalneAI.Gateway;

/// <summary>
/// Kontrakt CDE wersja 2: klucz parowania, podpis wyzwania, klucz sesji i szyfrowanie treści (AES-256-GCM).
/// Strona CDE robi to samo w Pythonie; obie strony mają test na wektor z <c>docs/obsluga-cde.md</c>.
/// </summary>
public static class CdePairing
{
    /// <summary>Długość klucza parowania w bajtach.</summary>
    public const int KeyBytes = 32;

    private const int NonceBytes = 12;
    private const int TagBytes = 16;

    /// <summary>Dane dodatkowe (AAD) szyfrogramu pytania.</summary>
    public const string QuestionAad = "pytanie";

    /// <summary>Dane dodatkowe (AAD) szyfrogramu odpowiedzi.</summary>
    public const string AnswerAad = "odpowiedz";

    /// <summary>Nowy losowy klucz parowania (32 bajty).</summary>
    public static byte[] GenerateKey() => RandomNumberGenerator.GetBytes(KeyBytes);

    /// <summary>Klucz jako tekst: base64url bez dopełnienia (43 znaki).</summary>
    public static string EncodeKey(byte[] key)
    {
        ArgumentNullException.ThrowIfNull(key);
        return Convert.ToBase64String(key).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    }

    /// <summary>Klucz z tekstu (base64url bez dopełnienia); null, gdy to nie jest 32-bajtowy klucz.</summary>
    public static byte[]? DecodeKey(string? text)
    {
        var value = (text ?? "").Trim();
        if (value.Length != 43 || value.Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '-' || c == '_')))
        {
            return null;
        }

        try
        {
            var bytes = Convert.FromBase64String(value.Replace('-', '+').Replace('_', '/') + "=");
            return bytes.Length == KeyBytes ? bytes : null;
        }
        catch (FormatException)
        {
            return null;
        }
    }

    /// <summary>Nowe wyzwanie serwera: 16 losowych bajtów jako 32 znaki szesnastkowe małymi literami.</summary>
    public static string NewChallenge() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));

    /// <summary>Czy to poprawne wyzwanie klienta: 32–64 znaki <c>[0-9a-f]</c>.</summary>
    public static bool IsValidChallenge(string? text)
        => text is { Length: >= 32 and <= 64 } && text.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f'));

    /// <summary>Podpis serwera: <c>hex(HMAC(K, "LokalneAI-CDE-2|serwer|" + nc + "|" + ns))</c>.</summary>
    public static string Sign(byte[] key, string clientChallenge, string serverChallenge)
        => Convert.ToHexStringLower(HMACSHA256.HashData(key, Encoding.UTF8.GetBytes("LokalneAI-CDE-2|serwer|" + clientChallenge + "|" + serverChallenge)));

    /// <summary>Klucz sesji (32 bajty): <c>HMAC(K, "LokalneAI-CDE-2|sesja|" + nc + "|" + ns)</c>.</summary>
    public static byte[] SessionKey(byte[] key, string clientChallenge, string serverChallenge)
        => HMACSHA256.HashData(key, Encoding.UTF8.GetBytes("LokalneAI-CDE-2|sesja|" + clientChallenge + "|" + serverChallenge));

    /// <summary>Porównanie podpisów w stałym czasie (wielkość liter bez znaczenia).</summary>
    public static bool SameSignature(string? expected, string? actual)
    {
        if (expected is null || actual is null)
        {
            return false;
        }

        return CryptographicOperations.FixedTimeEquals(
            Encoding.ASCII.GetBytes(expected.ToLower(CultureInfo.InvariantCulture)),
            Encoding.ASCII.GetBytes(actual.ToLower(CultureInfo.InvariantCulture)));
    }

    /// <summary>
    /// Szyfruje tekst jawny: base64( n (12 B) ‖ szyfrogram ‖ znacznik (16 B) ), AES-256-GCM kluczem sesji,
    /// AAD = <paramref name="aad"/>. <paramref name="nonce"/> tylko w testach (wektor); null = losowy.
    /// </summary>
    public static string Encrypt(byte[] sessionKey, byte[] plaintext, string aad, byte[]? nonce = null)
    {
        ArgumentNullException.ThrowIfNull(plaintext);
        var n = nonce ?? RandomNumberGenerator.GetBytes(NonceBytes);
        var output = new byte[NonceBytes + plaintext.Length + TagBytes];
        n.CopyTo(output, 0);
        using var aes = new AesGcm(sessionKey, TagBytes);
        aes.Encrypt(n, plaintext, output.AsSpan(NonceBytes, plaintext.Length), output.AsSpan(NonceBytes + plaintext.Length, TagBytes),
            Encoding.UTF8.GetBytes(aad));
        return Convert.ToBase64String(output);
    }

    /// <summary>Odszyfrowuje <see cref="Encrypt"/>; null, gdy tekst jest uszkodzony albo znacznik się nie zgadza (zły klucz).</summary>
    public static byte[]? Decrypt(byte[] sessionKey, string? cipherText, string aad)
    {
        byte[] data;
        try
        {
            data = Convert.FromBase64String(cipherText ?? "");
        }
        catch (FormatException)
        {
            return null;
        }

        if (data.Length < NonceBytes + TagBytes)
        {
            return null;
        }

        var length = data.Length - NonceBytes - TagBytes;
        var plain = new byte[length];
        try
        {
            using var aes = new AesGcm(sessionKey, TagBytes);
            aes.Decrypt(data.AsSpan(0, NonceBytes), data.AsSpan(NonceBytes, length), data.AsSpan(NonceBytes + length, TagBytes), plain,
                Encoding.UTF8.GetBytes(aad));
            return plain;
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(plain);
            return null;
        }
    }
}

/// <summary>
/// Wyzwania serwera (<c>ns</c>) wydane w <c>GET /info?wyzwanie=nc</c>: ważne 60 s, jednorazowe, najwyżej 256 naraz
/// (najstarsze wypadają). Bezpieczne dla wielu wątków.
/// </summary>
public sealed class CdeChallenges
{
    /// <summary>Ile wyzwań serwer pamięta naraz.</summary>
    public const int Capacity = 256;

    /// <summary>Jak długo wyzwanie jest ważne.</summary>
    public static readonly TimeSpan Lifetime = TimeSpan.FromSeconds(60);

    private readonly object _gate = new();
    private readonly Dictionary<string, (string Client, DateTimeOffset Issued)> _issued = new(StringComparer.Ordinal);
    private readonly LinkedList<string> _order = new();
    private readonly Func<DateTimeOffset> _now;

    /// <summary>Tworzy magazyn wyzwań; <paramref name="now"/> podmienia zegar w testach.</summary>
    public CdeChallenges(Func<DateTimeOffset>? now = null) => _now = now ?? (() => DateTimeOffset.UtcNow);

    /// <summary>Ile wyzwań czeka (do testów).</summary>
    public int Count
    {
        get
        {
            lock (_gate)
            {
                return _issued.Count;
            }
        }
    }

    /// <summary>Wydaje nowe wyzwanie serwera dla wyzwania klienta.</summary>
    public string Issue(string clientChallenge)
    {
        var server = CdePairing.NewChallenge();
        lock (_gate)
        {
            _issued[server] = (clientChallenge, _now());
            _order.AddLast(server);
            while (_order.Count > Capacity)
            {
                _issued.Remove(_order.First!.Value);
                _order.RemoveFirst();
            }
        }

        return server;
    }

    /// <summary>
    /// Zużywa wyzwanie: zwraca wyzwanie klienta, z którym je wydano, albo null (nieznane, zużyte, przeterminowane).
    /// Każda próba zużywa wyzwanie — także nieudana dalej (zła treść), więc jednego <c>ns</c> nie da się zgadywać wielokrotnie.
    /// </summary>
    public string? Take(string? serverChallenge)
    {
        if (string.IsNullOrEmpty(serverChallenge))
        {
            return null;
        }

        lock (_gate)
        {
            if (!_issued.Remove(serverChallenge, out var entry))
            {
                return null;
            }

            _order.Remove(serverChallenge);
            return _now() - entry.Issued <= Lifetime ? entry.Client : null;
        }
    }
}
