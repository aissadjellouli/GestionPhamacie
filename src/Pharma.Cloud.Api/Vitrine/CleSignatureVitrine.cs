using System.Security.Cryptography;
using Pharma.Cloud.Api.Securite;
using Pharma.Shared.Vitrine;

namespace Pharma.Cloud.Api.Vitrine;

/// <summary>
/// Clé de signature des instantanés « vitrine-v1 » (ECDSA P-256). La clé PRIVÉE est un fichier PEM PKCS#8 chiffré par le mot de passe du
/// serveur central (même protection que la clé des jetons), dans un dossier HORS dépôt ; elle n'est jamais en base ni dans un journal. La
/// clé PUBLIQUE (SubjectPublicKeyInfo en base64) est enregistrée en base (cloud_vitrine_cle_enregistrer) et recopiée dans la configuration
/// de la vitrine ; son identifiant (16 caractères hexadécimaux du SHA-256 de la clé publique) est celui de l'en-tête X-Vitrine-Cle.
/// </summary>
public sealed class CleSignatureVitrine : IDisposable
{
    public const string Fichier = "signature-principale.pem";

    private readonly ECDsa privee;

    private CleSignatureVitrine(ECDsa privee)
    {
        this.privee = privee;
        var spki = privee.ExportSubjectPublicKeyInfo();
        PubliqueBase64 = Convert.ToBase64String(spki);
        Id = SignatureInstantane.IdentifiantCle(spki);
    }

    /// <summary>Identifiant de la clé (en-tête X-Vitrine-Cle).</summary>
    public string Id { get; }

    /// <summary>Clé publique : SubjectPublicKeyInfo en base64 (réglage « ClesPubliques » de la vitrine, fonction de la base).</summary>
    public string PubliqueBase64 { get; }

    /// <summary>Signature en base64 (IEEE P1363) des octets canoniques.</summary>
    public string Signer(ReadOnlySpan<byte> contenu) => SignatureInstantane.Signer(contenu, privee);

    public static string Chemin(string dossierCles) => Path.Combine(dossierCles, Fichier);

    /// <summary>Dossier des clés : réglage, sinon « cles-vitrine » sous le dossier du serveur central.</summary>
    public static string Dossier(string? reglage, string dossierCentral) =>
        string.IsNullOrWhiteSpace(reglage) ? Path.Combine(dossierCentral, OptionsPublicationVitrine.DossierClesParDefaut) : reglage;

    /// <summary>Charge la clé ; null si le fichier n'existe pas encore. Un fichier illisible (mauvais mot de passe, clé autre que P-256) lève une exception.</summary>
    public static CleSignatureVitrine? Charger(string dossierCles, string motDePasse)
    {
        var chemin = Chemin(dossierCles);
        if (!File.Exists(chemin)) return null;
        var ecdsa = ECDsa.Create();
        try
        {
            ecdsa.ImportFromEncryptedPem(File.ReadAllText(chemin), motDePasse);
            var cle = new CleSignatureVitrine(ecdsa);
            // Même contrôle que la vitrine : une clé qui n'est pas P-256 serait refusée par toutes les vérifications
            ClePubliqueVitrine.Depuis(cle.PubliqueBase64, "principale");
            return cle;
        }
        catch
        {
            ecdsa.Dispose();
            throw;
        }
    }

    /// <summary>Crée la paire ; refuse d'écraser une clé existante (une clé n'est jamais remplacée en silence : la vitrine n'accepterait plus rien).</summary>
    public static CleSignatureVitrine Generer(string dossierCles, string motDePasse)
    {
        AutoriteCertification.VerifierHorsDepot(dossierCles);
        AutoriteCertification.VerifierMotDePasse(motDePasse);
        var chemin = Chemin(dossierCles);
        if (File.Exists(chemin)) throw new InvalidOperationException($"Une clé de signature existe déjà dans {dossierCles} : elle n'est jamais remplacée.");
        Directory.CreateDirectory(dossierCles);
        var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            File.WriteAllText(chemin, ecdsa.ExportEncryptedPkcs8PrivateKeyPem(motDePasse, AutoriteCertification.Pbe()));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(chemin, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return new CleSignatureVitrine(ecdsa);
        }
        catch
        {
            ecdsa.Dispose();
            throw;
        }
    }

    public void Dispose() => privee.Dispose();
}
