using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using Npgsql;
using Pharma.Application.SuperAdmin;

namespace Pharma.Infrastructure.Securite;

/// <summary>
/// Compte du super admin dans un fichier du PC serveur (par défaut C:\ProgramData\Tracodex\super-admin.dat), chiffré par
/// DPAPI en portée machine : illisible sur un autre PC, et indépendant de la base (il sert aussi quand elle est détruite).
/// Le fichier n'est lisible que par le système, les administrateurs et le compte qui l'a créé.
/// Hors Windows : chiffré par DataProtection (IProtectionDonnees), fichier en lecture et écriture pour le seul compte de l'API.
/// </summary>
public sealed class CompteSuperAdminFichier(string chemin, IProtectionDonnees protection) : ICompteSuperAdmin
{
    private const string Usage = "PharmaOfficine.SuperAdmin";
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly object verrou = new();

    public string Emplacement => chemin;

    public CompteSuperAdmin? Lire()
    {
        lock (verrou)
        {
            if (!File.Exists(chemin)) return null;
            try
            {
                var clair = protection.Deproteger(File.ReadAllBytes(chemin), Usage);
                return JsonSerializer.Deserialize<CompteSuperAdmin>(Encoding.UTF8.GetString(clair), Json);
            }
            catch (CryptographicException)
            {
                throw new InvalidOperationException($"Compte super admin illisible sur ce PC ({chemin}) : recréez-le avec Tracodex.Api.exe --super-admin.");
            }
        }
    }

    public void Enregistrer(CompteSuperAdmin compte)
    {
        var chiffre = protection.Proteger(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(compte, Json)), Usage);
        lock (verrou)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
            // Écrit à côté puis remplace : jamais de fichier à moitié écrit
            var temporaire = chemin + ".partiel";
            // Revue n° 48 : créé directement avec ses droits restreints (jamais ceux hérités du dossier)
            FichiersProteges.CreerProtege(temporaire, chiffre);
            File.Move(temporaire, chemin, overwrite: true);
        }
    }

    // Revue n° 51 : déblocage demandé à la console (Tracodex.Api.exe --debloquer-super-admin), à côté du compte, chiffré comme lui et
    // restreint de même ; relu par l'API à chaque connexion du super admin
    private const string UsageDeblocage = "PharmaOfficine.SuperAdmin.Deblocage";
    private string CheminDeblocage => chemin + ".deblocage";

    public DateTime? DeblocageDemandeUtc()
    {
        lock (verrou)
        {
            if (!File.Exists(CheminDeblocage)) return null;
            try
            {
                var texte = Encoding.UTF8.GetString(protection.Deproteger(File.ReadAllBytes(CheminDeblocage), UsageDeblocage));
                return DateTime.TryParse(texte, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.RoundtripKind, out var d)
                    ? DateTime.SpecifyKind(d, DateTimeKind.Utc) : null;
            }
            catch (Exception e) when (e is CryptographicException or IOException or UnauthorizedAccessException) { return null; }
        }
    }

    public void DemanderDeblocage(DateTime utc)
    {
        var chiffre = protection.Proteger(Encoding.UTF8.GetBytes(DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("o", System.Globalization.CultureInfo.InvariantCulture)), UsageDeblocage);
        lock (verrou)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
            var temporaire = CheminDeblocage + ".partiel";
            FichiersProteges.CreerProtege(temporaire, chiffre);
            File.Move(temporaire, CheminDeblocage, overwrite: true);
        }
    }

    [SupportedOSPlatform("windows")]
    internal static void Restreindre(string fichier, IEnumerable<string>? lecteursSupplementaires = null) =>
        new FileInfo(fichier).SetAccessControl(DroitsRestreints(lecteursSupplementaires));

    /// <summary>SYSTEM, Administrateurs et ce compte : tout ; lecteurs supplémentaires (compte du service) : lecture ; rien d'hérité.</summary>
    [SupportedOSPlatform("windows")]
    internal static FileSecurity DroitsRestreints(IEnumerable<string>? lecteursSupplementaires = null)
    {
        var droits = new FileSecurity();
        droits.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        foreach (var compte in new IdentityReference[]
                 {
                     new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
                     new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null),
                     WindowsIdentity.GetCurrent().User!
                 }.Distinct())
            droits.AddAccessRule(new FileSystemAccessRule(compte, FileSystemRights.FullControl, AccessControlType.Allow));
        // Compte du service (ex. compte virtuel « NT SERVICE\Tracodex API ») : lecture seule ; un compte inconnu de ce PC est une erreur claire
        foreach (var nom in lecteursSupplementaires ?? [])
        {
            IdentityReference lecteur;
            try { lecteur = new NTAccount(nom).Translate(typeof(SecurityIdentifier)); }
            catch (IdentityNotMappedException e) { throw new InvalidOperationException($"Compte « {nom} » inconnu sur ce PC : créez d'abord le service (docs/mise-en-production.md).", e); }
            droits.AddAccessRule(new FileSystemAccessRule(lecteur, FileSystemRights.Read | FileSystemRights.Synchronize, AccessControlType.Allow));
        }
        return droits;
    }
}

/// <summary>Pharmacien titulaire actif (rôle système, comme PermissionService.EstTitulaireAsync) : auteur des données chargées par le super admin.</summary>
public sealed class TitulaireLecture(NpgsqlDataSource db) : ITitulaireLecture
{
    public async Task<long?> IdAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT u.id FROM utilisateur u JOIN role r ON r.id = u.role_id
            WHERE r.systeme AND u.actif ORDER BY u.id LIMIT 1
            """);
        return await cmd.ExecuteScalarAsync(ct) as long?;
    }
}
