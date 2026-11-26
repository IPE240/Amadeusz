using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace LokalneAI.Gateway;

/// <summary>
/// Certyfikat bramy do szyfrowania połączeń z innymi komputerami (HTTPS). Każdy komputer ma własny, samopodpisany
/// (ECDSA P-256, ważny 10 lat), trzymany w magazynie certyfikatów użytkownika Windows (certmgr.msc → Osobisty, „Amadeusz brama …”);
/// klucz prywatny chroni konto Windows. Nikt go nie podpisuje — klient zapamiętuje odcisk przy pierwszym połączeniu
/// (<see cref="GatewayTrust"/>) i odrzuca połączenie, gdy odcisk się zmieni.
/// </summary>
public static class GatewayCertificate
{
    private const string SubjectPrefix = "CN=Amadeusz brama ";
    private const string ServerAuthOid = "1.3.6.1.5.5.7.3.1";

    /// <summary>
    /// Certyfikat tego komputera z magazynu użytkownika; gdy go nie ma albo kończy się ważność — tworzy nowy i zapisuje.
    /// </summary>
    public static X509Certificate2 LoadOrCreate(string machineName)
    {
        var subject = SubjectPrefix + Clean(machineName);
        using var store = new X509Store(StoreName.My, StoreLocation.CurrentUser);
        store.Open(OpenFlags.ReadWrite);
        var now = DateTime.Now;
        var existing = store.Certificates
            .Where(c => c.Subject == subject && c.HasPrivateKey && c.NotBefore <= now && c.NotAfter > now.AddDays(30))
            .OrderByDescending(c => c.NotAfter)
            .FirstOrDefault();
        if (existing is not null)
        {
            return existing;
        }

        using var created = Create(subject, TimeSpan.FromDays(3650));
        var persisted = X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pkcs12), null,
            X509KeyStorageFlags.PersistKeySet | X509KeyStorageFlags.UserKeySet);
        if (OperatingSystem.IsWindows())
        {
            persisted.FriendlyName = "Amadeusz brama";
        }

        store.Add(persisted);
        return persisted;
    }

    /// <summary>Certyfikat tylko w pamięci (testy, kontrola bez klikania): nie trafia do magazynu Windows.</summary>
    public static X509Certificate2 CreateTemporary(string machineName)
    {
        using var created = Create(SubjectPrefix + Clean(machineName), TimeSpan.FromDays(2));
        // Klucz z CreateSelfSigned jest „ulotny” i Windows (SChannel) nie użyje go do TLS — stąd przejście przez PKCS#12.
        return X509CertificateLoader.LoadPkcs12(created.Export(X509ContentType.Pkcs12), null);
    }

    /// <summary>Odcisk SHA-256 certyfikatu: 64 znaki szesnastkowe, wielkie litery.</summary>
    public static string Fingerprint(X509Certificate certificate)
    {
        ArgumentNullException.ThrowIfNull(certificate);
        return Convert.ToHexString(SHA256.HashData(certificate.GetRawCertData()));
    }

    /// <summary>Odcisk do pokazania człowiekowi: grupy po 4 znaki, np. „3F2A 9C01 …” (do porównania na obu komputerach).</summary>
    public static string Describe(string? fingerprint)
    {
        var text = (fingerprint ?? "").Trim().ToUpperInvariant();
        if (text.Length == 0)
        {
            return "";
        }

        var groups = new List<string>();
        for (var i = 0; i < text.Length; i += 4)
        {
            groups.Add(text.Substring(i, Math.Min(4, text.Length - i)));
        }

        return string.Join(' ', groups);
    }

    private static X509Certificate2 Create(string subject, TimeSpan lifetime)
    {
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var request = new CertificateRequest(subject, key, HashAlgorithmName.SHA256);
        request.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid(ServerAuthOid)], false));
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName(subject[SubjectPrefix.Length..]);
        request.CertificateExtensions.Add(names.Build());
        var start = DateTimeOffset.UtcNow.AddMinutes(-5);
        return request.CreateSelfSigned(start, start + lifetime);
    }

    /// <summary>Nazwa komputera bezpieczna w nazwie certyfikatu i w DNS (litery, cyfry, myślnik).</summary>
    private static string Clean(string machineName)
    {
        var name = new string((machineName ?? "").Where(c => char.IsAsciiLetterOrDigit(c) || c == '-').ToArray());
        return name.Length == 0 ? "komputer" : name;
    }
}
