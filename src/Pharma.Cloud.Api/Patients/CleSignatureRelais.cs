using System.Security.Cryptography;
using Pharma.Cloud.Api.Securite;
using Pharma.Shared.Patient;

namespace Pharma.Cloud.Api.Patients;

/// <summary>
/// Clé de signature des appels du relais « qarib-relais-v1 » (ECDSA P-256). La clé PRIVÉE est un fichier PEM PKCS#8 chiffré par le mot de passe du serveur central
/// (même protection que la clé des jetons), dans un dossier HORS dépôt ; elle n'est jamais en base ni dans un journal. La clé PUBLIQUE (SubjectPublicKeyInfo en
/// base64) est recopiée dans <c>Patient:Relais:ClesPubliques</c> du service patient ; son identifiant (16 caractères hexadécimaux du SHA-256 de la clé publique)
/// est celui de l'en-tête X-Qarib-Cle.
/// </summary>
public sealed class CleSignatureRelais : IDisposable
{
    public const string Fichier = "signature-relais.pem";

    private readonly ECDsa privee;

    private CleSignatureRelais(ECDsa privee)
    {
        this.privee = privee;
        var spki = privee.ExportSubjectPublicKeyInfo();
        PubliqueBase64 = Convert.ToBase64String(spki);
        Id = ClePubliqueRelais.Depuis(PubliqueBase64, "principale").Id;   // refuse une clé qui n'est pas P-256
    }

    /// <summary>Identifiant de la clé (en-tête X-Qarib-Cle).</summary>
    public string Id { get; }

    /// <summary>Clé publique : SubjectPublicKeyInfo en base64 (réglage « ClesPubliques » du service patient).</summary>
    public string PubliqueBase64 { get; }

    /// <summary>Signature (base64, IEEE P1363) de l'appel, selon le contrat du relais.</summary>
    public string Signer(string methode, string chemin, long numero, long dateUnix, ReadOnlySpan<byte> corps) =>
        SignatureRelais.Signer(methode, chemin, numero, dateUnix, corps, privee);

    public static string Chemin(string dossierCles) => Path.Combine(dossierCles, Fichier);

    public static string Dossier(string? reglage, string dossierCentral) =>
        string.IsNullOrWhiteSpace(reglage) ? Path.Combine(dossierCentral, OptionsRelaisPatient.DossierClesParDefaut) : Environment.ExpandEnvironmentVariables(reglage);

    /// <summary>Charge la clé ; null si le fichier n'existe pas encore. Un fichier illisible (mauvais mot de passe, clé autre que P-256) lève une exception.</summary>
    public static CleSignatureRelais? Charger(string dossierCles, string motDePasse)
    {
        var chemin = Chemin(dossierCles);
        if (!File.Exists(chemin)) return null;
        var ecdsa = ECDsa.Create();
        try
        {
            ecdsa.ImportFromEncryptedPem(File.ReadAllText(chemin), motDePasse);
            return new CleSignatureRelais(ecdsa);
        }
        catch
        {
            ecdsa.Dispose();
            throw;
        }
    }

    /// <summary>Crée la paire ; refuse d'écraser une clé existante (le service patient n'accepterait plus rien).</summary>
    public static CleSignatureRelais Generer(string dossierCles, string motDePasse)
    {
        AutoriteCertification.VerifierHorsDepot(dossierCles);
        AutoriteCertification.VerifierMotDePasse(motDePasse);
        var chemin = Chemin(dossierCles);
        if (File.Exists(chemin)) throw new InvalidOperationException($"Une clé de signature du relais existe déjà dans {dossierCles} : elle n'est jamais remplacée.");
        Directory.CreateDirectory(dossierCles);
        var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        try
        {
            File.WriteAllText(chemin, ecdsa.ExportEncryptedPkcs8PrivateKeyPem(motDePasse, AutoriteCertification.Pbe()));
            if (!OperatingSystem.IsWindows()) File.SetUnixFileMode(chemin, UnixFileMode.UserRead | UnixFileMode.UserWrite);
            return new CleSignatureRelais(ecdsa);
        }
        catch
        {
            ecdsa.Dispose();
            throw;
        }
    }

    /// <summary>Clé éphémère pour les tests (jamais écrite).</summary>
    public static CleSignatureRelais Ephemere() => new(ECDsa.Create(ECCurve.NamedCurves.nistP256));

    public void Dispose() => privee.Dispose();
}
