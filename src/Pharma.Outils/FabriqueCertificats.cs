using System.Net;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;

namespace Pharma.Outils;

/// <summary>
/// Fabrication des certificats de la pharmacie, en mémoire seulement (aucun magasin, aucun fichier). Une seule autorité pour toute la pharmacie
/// (PC serveur principal, 2e serveur, PC de secours) : elle signe le certificat de chaque PC qui sert l'API.
/// </summary>
public static class FabriqueCertificats
{
    /// <summary>
    /// NOMS DE CERTIFICATS : ne pas renommer en Tracodex (décision du 2026-11-29). Les certificats déjà créés portent ces sujets, lus par Kestrel et
    /// retrouvés dans les magasins Windows ; les renommer ferait perdre l'autorité installée sur les postes.
    /// </summary>
    public const string SujetAutorite = "CN=PharmaOfficine Autorite pharmacie";
    /// <summary>Version « une autorité par PC » : détectée, jamais supprimée.</summary>
    public const string SujetAutoriteAncienne = "CN=PharmaOfficine Autorite locale";
    /// <summary>Le sujet lu par Kestrel (appsettings.Https.json).</summary>
    public const string SujetServeur = "CN=PharmaOfficine Mobile";
    public const int JoursServeur = 825;

    public static bool EstAdresseIp(string texte) => IPAddress.TryParse(texte, out _);

    /// <summary>Empreinte SHA-256 en hexadécimal majuscule, octets séparés par « : ».</summary>
    public static string Empreinte(X509Certificate2 certificat) =>
        string.Join(":", SHA256.HashData(certificat.RawData).Select(o => o.ToString("X2", System.Globalization.CultureInfo.InvariantCulture)));

    private static byte[] NouveauNumeroSerie()
    {
        var serie = RandomNumberGenerator.GetBytes(16);
        serie[0] = (byte)((serie[0] & 0x7F) | 0x01);   // positif, jamais nul
        return serie;
    }

    /// <summary>Autorité : RSA 3072, CA racine limitée à un niveau (elle ne signe que des certificats de serveur), 10 ans.</summary>
    public static X509Certificate2 NouvelleAutorite(string sujet)
    {
        var rsa = RSA.Create(3072);
        var req = new CertificateRequest(sujet, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign | X509KeyUsageFlags.DigitalSignature, true));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        return req.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-5), DateTimeOffset.UtcNow.AddYears(10));
    }

    /// <summary>Certificat de serveur signé par l'autorité : RSA 2048, usage « authentification du serveur », noms et adresses en SAN.</summary>
    public static X509Certificate2 NouveauServeur(X509Certificate2 autorite, IEnumerable<string> noms, string sujet, int jours)
    {
        var rsa = RSA.Create(2048);
        var req = new CertificateRequest(sujet, rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
        req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.1")], false));
        var san = new SubjectAlternativeNameBuilder();
        foreach (var n in noms)
        {
            if (IPAddress.TryParse(n, out var ip)) san.AddIpAddress(ip); else san.AddDnsName(n);
        }
        req.CertificateExtensions.Add(san.Build(false));
        req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
        var fin = DateTimeOffset.UtcNow.AddDays(jours);
        if (fin > new DateTimeOffset(autorite.NotAfter))
            throw new ExceptionOutil($"L'autorité expire avant la fin de validité demandée du certificat ({autorite.NotAfter.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)}) : renouveler l'autorité (docs/mise-en-production.md).");
        var signe = req.Create(autorite, DateTimeOffset.UtcNow.AddMinutes(-5), fin, NouveauNumeroSerie());
        return signe.CopyWithPrivateKey(rsa);
    }

    /// <summary>Phrase interne, éphémère, pour passer un certificat de la mémoire au magasin : jamais affichée ni écrite.</summary>
    public static string PhraseAleatoire() => new(RandomNumberGenerator.GetBytes(48).Select(o => (char)(33 + (o % 90))).ToArray());

    public static bool EstAutorite(X509Certificate2 certificat) =>
        certificat.Extensions.OfType<X509BasicConstraintsExtension>().Any(e => e.CertificateAuthority);

    /// <summary>Noms et adresses du certificat, tels que Windows les formate (extension « autre nom de l'objet »).</summary>
    public static string Noms(X509Certificate2 certificat)
    {
        var ext = certificat.Extensions.Cast<X509Extension>().FirstOrDefault(e => e.Oid?.Value == "2.5.29.17");
        return ext is null ? "(aucun)" : ext.Format(false);
    }

    /// <summary>Certificat issu d'un PFX, sans rien écrire dans le magasin (clé gardée en mémoire seulement).</summary>
    public static X509Certificate2 LirePfx(string chemin, string phrase)
    {
        try { return X509CertificateLoader.LoadPkcs12FromFile(chemin, phrase, X509KeyStorageFlags.EphemeralKeySet); }
        catch (CryptographicException) { throw new ExceptionOutil($"Fichier illisible ou phrase de passe incorrecte : {chemin}"); }
    }
}
