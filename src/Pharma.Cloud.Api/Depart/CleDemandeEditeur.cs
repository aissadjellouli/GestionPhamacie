using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.DataProtection;

namespace Pharma.Cloud.Api.Depart;

/// <summary>
/// Version légère, sous-lot 1f (2026-12-10) : paire de clés P-256 de l'ÉDITEUR qui chiffre la photo de l'agrément des premières demandes.
/// La clé publique va en base (cloud_admin_demande_cle_enregistrer, script 113) et part au service patient avec chaque lien ; la clé PRIVÉE
/// n'est jamais en base ni dans un dépôt : fichier « demande-&lt;cle_id&gt;.cle » du dossier des clés des écrans (cles-protection, comme le
/// mot de passe SMTP), protégé par la protection des données (DPAPI machine sous Windows), avec un usage propre. Fichier jamais remplacé.
/// Compilé aussi dans les écrans du central (lien de fichier), qui seuls déchiffrent la pièce, en mémoire.
/// Audit 1e (décision du titulaire du 2026-12-10) : **Windows seulement** (hors Windows, les clés de la protection des données seraient
/// écrites en clair à côté du fichier : génération refusée, chargement impossible) ; le fichier est créé avec des droits réservés au
/// compte qui le crée (héritage coupé) : la console doit tourner sous le compte de service des écrans.
/// </summary>
public sealed partial class CleDemandeEditeur
{
    private const string NomApplication = "PharmaOfficine.Central";
    private const string Usage = "PharmaOfficine.Central.Demandes.CleAgrement.v1";

    [GeneratedRegex("^[0-9a-f]{16}$")] private static partial Regex CleId();

    private readonly string dossier;

    private CleDemandeEditeur(string dossier) => this.dossier = Path.GetFullPath(dossier);

    /// <summary>Clés du dossier donné, ou null si le dossier n'est pas donné ou se trouve dans un dépôt de sources (même règle que ProtectionSmtpCentral).</summary>
    public static CleDemandeEditeur? Depuis(string? dossierCles) =>
        ProtectionSmtpCentral.Depuis(dossierCles) is { } p ? new CleDemandeEditeur(p.DossierCles) : null;

    public string Dossier => dossier;

    private IDataProtector Protecteur(bool ecriture)
    {
        if (ecriture) Directory.CreateDirectory(dossier);
        var fournisseur = DataProtectionProvider.Create(new DirectoryInfo(dossier), b =>
        {
            b.SetApplicationName(NomApplication);
            if (OperatingSystem.IsWindows()) b.ProtectKeysWithDpapi(protectToLocalMachine: true);
        });
        return fournisseur.CreateProtector(Usage);
    }

    private string Fichier(string cleId) => Path.Combine(dossier, "demande-" + cleId + ".cle");

    /// <summary>Identifiant d'une clé : 16 premiers hexadécimaux du SHA-256 du point non compressé (même règle que l'enveloppe v1).</summary>
    public static string Identifiant(ReadOnlySpan<byte> point65) => Convert.ToHexStringLower(SHA256.HashData(point65))[..16];

    public static byte[] Point(ECDiffieHellman cle)
    {
        var p = cle.ExportParameters(false);
        var q = new byte[65];
        q[0] = 4;
        p.Q.X!.CopyTo(q, 1);
        p.Q.Y!.CopyTo(q, 33);
        return q;
    }

    public static string Base64Url(ReadOnlySpan<byte> octets) => Convert.ToBase64String(octets).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    /// <summary>Nouvelle paire : la clé privée est écrite protégée (jamais remplacée) ; rend l'identifiant et la clé publique (base64url, 87 caractères).</summary>
    public (string CleId, string Publique) Generer()
    {
        if (!OperatingSystem.IsWindows())
            throw new PlatformNotSupportedException("Clé de l'éditeur : Windows seulement (protection DPAPI) ; à revoir avant un central hors Windows.");
        using var cle = ECDiffieHellman.Create(ECCurve.NamedCurves.nistP256);
        var point = Point(cle);
        var id = Identifiant(point);
        var chemin = Fichier(id);
        if (File.Exists(chemin)) throw new InvalidOperationException("Une clé de même identifiant existe déjà : rien n'est remplacé.");
        var prive = cle.ExportPkcs8PrivateKey();
        try
        {
            var protege = Protecteur(ecriture: true).Protect(prive);
            using (var f = new FileInfo(chemin).Create(FileMode.CreateNew, FileSystemRights.Write | FileSystemRights.ReadPermissions, FileShare.None, 4096,
                       FileOptions.None, DroitsDuSeulCompte()))
                f.Write(protege);
        }
        finally { CryptographicOperations.ZeroMemory(prive); }
        return (id, Base64Url(point));
    }

    /// <summary>Droits du fichier de clé : le compte courant seul (contrôle total), héritage du dossier coupé.</summary>
    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static FileSecurity DroitsDuSeulCompte()
    {
        var securite = new FileSecurity();
        securite.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        securite.AddAccessRule(new FileSystemAccessRule(WindowsIdentity.GetCurrent().User!, FileSystemRights.FullControl, AccessControlType.Allow));
        return securite;
    }

    /// <summary>Clé privée de l'identifiant donné, ou null (fichier absent, illisible, autre dossier de clés, clé qui ne correspond pas). Jamais d'exception.</summary>
    public ECDiffieHellman? Charger(string cleId)
    {
        if (!OperatingSystem.IsWindows() || !CleId().IsMatch(cleId ?? "")) return null;
        byte[]? prive = null;
        try
        {
            var chemin = Fichier(cleId!);
            if (!File.Exists(chemin)) return null;
            prive = Protecteur(ecriture: false).Unprotect(File.ReadAllBytes(chemin));
            var cle = ECDiffieHellman.Create();
            cle.ImportPkcs8PrivateKey(prive, out _);
            if (Identifiant(Point(cle)) != cleId) { cle.Dispose(); return null; }
            return cle;
        }
        catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException or System.Security.SecurityException or FormatException)
        {
            return null;
        }
        finally { if (prive is not null) CryptographicOperations.ZeroMemory(prive); }
    }
}
