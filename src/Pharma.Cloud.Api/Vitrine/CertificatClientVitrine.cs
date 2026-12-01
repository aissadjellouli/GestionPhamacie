using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Pharma.Cloud.Api.Securite;

namespace Pharma.Cloud.Api.Vitrine;

/// <summary>
/// Certificat client du serveur central pour le port d'ingestion de la vitrine (--vitrine-cle certificat) : auto-signé, ECDSA P-256, usage
/// « authentification du client » seulement, 3 ans. La vitrine ne fait pas confiance à une autorité : elle épingle son EMPREINTE SHA-256
/// (Vitrine:Ingestion:EmpreintesClients, deux valeurs pour le renouvellement). Le PFX est protégé par le mot de passe du serveur central et
/// écrit hors dépôt ; il n'est jamais remplacé en silence.
/// </summary>
public static class CertificatClientVitrine
{
    public static string Creer(string chemin, string motDePasse, string nom, DateTimeOffset maintenant)
    {
        AutoriteCertification.VerifierHorsDepot(Path.GetDirectoryName(Path.GetFullPath(chemin))!);
        AutoriteCertification.VerifierMotDePasse(motDePasse);
        if (File.Exists(chemin)) throw new InvalidOperationException($"Le fichier {chemin} existe déjà : il n'est jamais remplacé.");
        if (string.IsNullOrWhiteSpace(nom) || nom.Any(c => c is ',' or '=' or '+' or '"' or '\\' or '<' or '>' or ';' || char.IsControl(c)))
            throw new ArgumentException("Nom du certificat : lettres, chiffres, tirets (aucun séparateur de nom distingué).");
        using var cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var demande = new CertificateRequest($"CN={nom}, O=Tracodex", cle, HashAlgorithmName.SHA256);
        demande.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
        demande.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature, true));
        demande.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension([new Oid("1.3.6.1.5.5.7.3.2")], true));
        using var certificat = demande.CreateSelfSigned(maintenant.AddMinutes(-5), maintenant.AddYears(3));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(chemin))!);
        File.WriteAllBytes(chemin, certificat.Export(X509ContentType.Pfx, motDePasse));
        if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(chemin, UnixFileMode.UserRead | UnixFileMode.UserWrite);
        return Convert.ToHexStringLower(SHA256.HashData(certificat.RawData));
    }
}
