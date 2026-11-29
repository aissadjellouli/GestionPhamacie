using System.Security.AccessControl;
using System.Security.Principal;

namespace Pharma.Outils;

/// <summary>Une règle d'accès : un compte connu de Windows (par son identifiant, indépendant de la langue) ou un compte nommé, et son droit.</summary>
public sealed record RegleDroit(CompteConnu? Sid, string? Compte, DroitDossier Droit);

/// <summary>Comptes que Windows connaît par un identifiant fixe (indépendant de la langue du système).</summary>
public enum CompteConnu { Systeme, Administrateurs, Utilisateurs, UtilisateursAuthentifies, ToutLeMonde }

public enum DroitDossier { ControleTotal, LectureExecution }

/// <summary>
/// Droits des dossiers installés (décision du titulaire du 2026-11-29, « scripts illisibles ») :
/// <list type="bullet">
/// <item>programmes (Api, Poste) : lecture et exécution pour tous les comptes authentifiés (les postes lisent l'API qu'ils appellent), contrôle total pour SYSTEM et les Administrateurs ;</item>
/// <item>scripts : SYSTEM et Administrateurs (contrôle total : une mise à jour doit pouvoir remplacer les fichiers), et le compte du service de l'API en lecture et exécution.
/// AUCUN accès pour « Utilisateurs », « Utilisateurs authentifiés » ni « Tout le monde » : un employé ne lit pas les scripts.</item>
/// </list>
/// L'héritage est coupé : les droits du dossier parent ne s'ajoutent pas.
/// </summary>
public static class DroitsLivraison
{
    public static IReadOnlyList<RegleDroit> Programmes() =>
    [
        new(CompteConnu.Systeme, null, DroitDossier.ControleTotal),
        new(CompteConnu.Administrateurs, null, DroitDossier.ControleTotal),
        new(CompteConnu.Utilisateurs, null, DroitDossier.LectureExecution),
        new(CompteConnu.UtilisateursAuthentifies, null, DroitDossier.LectureExecution),
    ];

    /// <param name="compteService">Compte Windows du service de l'API (« NT SERVICE\Tracodex API »…). Vide, ou LocalSystem : SYSTEM suffit.</param>
    public static IReadOnlyList<RegleDroit> Scripts(string? compteService)
    {
        var regles = new List<RegleDroit>
        {
            new(CompteConnu.Systeme, null, DroitDossier.ControleTotal),
            new(CompteConnu.Administrateurs, null, DroitDossier.ControleTotal),
        };
        if (!string.IsNullOrWhiteSpace(compteService) && !EstSysteme(compteService))
            regles.Add(new RegleDroit(null, compteService.Trim(), DroitDossier.LectureExecution));
        return regles;
    }

    /// <summary>Comptes qui désignent le système lui-même, déjà présent dans les règles.</summary>
    public static bool EstSysteme(string compte) =>
        compte.Trim().Equals("LocalSystem", StringComparison.OrdinalIgnoreCase)
        || compte.Trim().Equals("NT AUTHORITY\\SYSTEM", StringComparison.OrdinalIgnoreCase)
        || compte.Trim().Equals("S-1-5-18", StringComparison.OrdinalIgnoreCase);

    /// <summary>Les règles qui donnent un droit à l'un des groupes larges de Windows (Utilisateurs, Utilisateurs authentifiés, Tout le monde).</summary>
    public static bool AccordeAuxGroupesLarges(IEnumerable<RegleDroit> regles) =>
        regles.Any(r => r.Sid is CompteConnu.Utilisateurs or CompteConnu.UtilisateursAuthentifies or CompteConnu.ToutLeMonde);

    /// <summary>Dossier d'une livraison selon son nom : « scripts » reçoit les droits restreints, les autres ceux des programmes.</summary>
    public static IReadOnlyList<RegleDroit> PourDossier(string nom, string? compteService) =>
        nom.Equals("scripts", StringComparison.OrdinalIgnoreCase) ? Scripts(compteService) : Programmes();

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    public static DirectorySecurity Construire(IEnumerable<RegleDroit> regles)
    {
        var droits = new DirectorySecurity();
        droits.SetAccessRuleProtection(isProtected: true, preserveInheritance: false);
        var heritage = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
        foreach (var r in regles)
        {
            var identite = r.Sid is { } sid
                ? new SecurityIdentifier(sid switch
                {
                    CompteConnu.Systeme => WellKnownSidType.LocalSystemSid,
                    CompteConnu.Administrateurs => WellKnownSidType.BuiltinAdministratorsSid,
                    CompteConnu.Utilisateurs => WellKnownSidType.BuiltinUsersSid,
                    CompteConnu.UtilisateursAuthentifies => WellKnownSidType.AuthenticatedUserSid,
                    _ => WellKnownSidType.WorldSid,
                }, null)
                : r.Compte!.StartsWith("S-1-", StringComparison.Ordinal)
                    ? new SecurityIdentifier(r.Compte)
                    : (SecurityIdentifier)new NTAccount(r.Compte).Translate(typeof(SecurityIdentifier));
            droits.AddAccessRule(new FileSystemAccessRule(identite, r.Droit == DroitDossier.ControleTotal ? FileSystemRights.FullControl : FileSystemRights.ReadAndExecute, heritage, PropagationFlags.None, AccessControlType.Allow));
        }
        return droits;
    }

    /// <summary>Pose les droits sur le dossier et ses fichiers (administrateur ou compte système requis). Sans effet hors Windows.</summary>
    public static void Appliquer(string dossier, IEnumerable<RegleDroit> regles)
    {
        if (!OperatingSystem.IsWindows()) return;
        new DirectoryInfo(dossier).SetAccessControl(Construire(regles));
    }

    /// <summary>
    /// Compte du processus courant, à ajouter en lecture au dossier des scripts quand c'est l'API qui pose les droits : le compte du service.
    /// Null pour le compte système (déjà couvert).
    /// </summary>
    public static string? CompteDuProcessus()
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var identite = WindowsIdentity.GetCurrent();
        if (identite.User is null || identite.User.IsWellKnown(WellKnownSidType.LocalSystemSid)) return null;
        return identite.User.Value;
    }
}
