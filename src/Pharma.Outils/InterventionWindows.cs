using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using System.Security.AccessControl;
using System.Security.Principal;

namespace Pharma.Outils;

/// <summary>Comptes locaux temporaires (intervention d'un tiers) et lecture du groupe Administrateurs : isolé pour que les tests ne touchent pas Windows.</summary>
public interface IComptesTemporaires
{
    bool Existe(string nom);
    /// <summary>Compte local qui expire à l'heure donnée, membre du groupe Utilisateurs (ou Administrateurs). Le mot de passe reste en mémoire.</summary>
    void CreerTemporaire(string nom, string motDePasse, string description, DateTime expirationLocale, bool administrateur);
    void Desactiver(string nom);
    /// <summary>Supprime le compte, puis son profil Windows. Rend vrai si le profil a été supprimé (ou n'existait pas).</summary>
    bool SupprimerAvecProfil(string nom);
    /// <summary>Membres du groupe local Administrateurs (« PC\nom »).</summary>
    IReadOnlyList<string> MembresAdministrateurs();
}

/// <summary>Audit des accès à un dossier (liste de contrôle d'accès système, SACL) : lecture du dossier par un compte donné, réussie ou refusée.</summary>
public interface IAuditFichiers
{
    void AjouterLecture(string dossier, string compte);
    void Retirer(string dossier, string compte);
}

[SupportedOSPlatform("windows")]
internal static class NetApiIntervention
{
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    public struct MembreGroupe3 { public string DomaineEtNom; }

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint NetUserSetInfo(string? serveur, string nom, uint niveau, ref uint tampon, out uint parametreEnErreur);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint NetUserDel(string? serveur, string nom);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint NetLocalGroupAddMembers(string? serveur, string groupe, uint niveau, ref MembreGroupe3 membre, uint nombre);

    [DllImport("netapi32.dll", CharSet = CharSet.Unicode)]
    public static extern uint NetLocalGroupGetMembers(string? serveur, string groupe, uint niveau, out IntPtr tampon, int tailleMax, out uint lues, out uint total, ref IntPtr reprise);

    [DllImport("userenv.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static extern bool DeleteProfile(string sid, string? chemin, string? ordinateur);

    public const uint Reussi = 0, UtilisateurIntrouvable = 2221;
    public const uint ScriptExecute = 0x0001, Desactive = 0x0002, MotDePasseNonModifiable = 0x0040, MotDePasseSansExpiration = 0x10000;
}

/// <summary>Comptes locaux par NetUser* (aucun mot de passe sur une ligne de commande ni dans un fichier).</summary>
[SupportedOSPlatform("windows")]
public sealed class ComptesTemporairesWindows : IComptesTemporaires
{
    private static string NomGroupe(WellKnownSidType type)
    {
        var compte = new SecurityIdentifier(type, null).Translate(typeof(NTAccount)).Value;
        return compte[(compte.LastIndexOf('\\') + 1)..];
    }

    public bool Existe(string nom) => new ComptesLocauxWindows().Existe(nom);

    public void CreerTemporaire(string nom, string motDePasse, string description, DateTime expirationLocale, bool administrateur)
    {
        var info = new NetApi.UserInfo1
        {
            Nom = nom,
            MotDePasse = motDePasse,
            Privilege = 1,
            Commentaire = description,
            Drapeaux = NetApiIntervention.ScriptExecute | NetApiIntervention.MotDePasseNonModifiable | NetApiIntervention.MotDePasseSansExpiration,
            Repertoire = "",
            Script = "",
        };
        var code = NetApi.NetUserAdd(null, 1, ref info, out _);
        if (code != NetApiIntervention.Reussi)
            throw new ExceptionOutil($"Compte local {nom} non créé (code Windows {code} : mot de passe refusé par la stratégie du PC, ou compte déjà présent).");
        try
        {
            var expiration = (uint)new DateTimeOffset(expirationLocale).ToUnixTimeSeconds();
            code = NetApiIntervention.NetUserSetInfo(null, nom, 1017, ref expiration, out _);
            if (code != NetApiIntervention.Reussi) throw new ExceptionOutil($"Expiration du compte {nom} non réglée (code Windows {code}).");
            var groupe = NomGroupe(administrateur ? WellKnownSidType.BuiltinAdministratorsSid : WellKnownSidType.BuiltinUsersSid);
            var membre = new NetApiIntervention.MembreGroupe3 { DomaineEtNom = Environment.MachineName + "\\" + nom };
            code = NetApiIntervention.NetLocalGroupAddMembers(null, groupe, 3, ref membre, 1);
            if (code != NetApiIntervention.Reussi) throw new ExceptionOutil($"Compte {nom} non ajouté au groupe {groupe} (code Windows {code}).");
        }
        catch (ExceptionOutil)
        {
            NetApiIntervention.NetUserDel(null, nom);   // jamais un compte à moitié réglé
            throw;
        }
    }

    public void Desactiver(string nom)
    {
        var drapeaux = NetApiIntervention.ScriptExecute | NetApiIntervention.MotDePasseNonModifiable | NetApiIntervention.MotDePasseSansExpiration | NetApiIntervention.Desactive;
        var code = NetApiIntervention.NetUserSetInfo(null, nom, 1008, ref drapeaux, out _);
        if (code != NetApiIntervention.Reussi && code != NetApiIntervention.UtilisateurIntrouvable) throw new ExceptionOutil($"Compte {nom} non désactivé (code Windows {code}).");
    }

    public bool SupprimerAvecProfil(string nom)
    {
        string? sid = null;
        try { sid = new NTAccount(Environment.MachineName, nom).Translate(typeof(SecurityIdentifier)).Value; }
        catch (IdentityNotMappedException) { }
        var code = NetApiIntervention.NetUserDel(null, nom);
        if (code != NetApiIntervention.Reussi && code != NetApiIntervention.UtilisateurIntrouvable) throw new ExceptionOutil($"Compte {nom} non supprimé (code Windows {code}).");
        if (sid is null) return true;
        // Profil absent : « DeleteProfile » échoue sans gravité ; profil chargé (session encore ouverte) : à supprimer à la main
        return NetApiIntervention.DeleteProfile(sid, null, null) || !Directory.Exists(Path.Combine(Environment.GetEnvironmentVariable("SystemDrive") + "\\", "Users", nom));
    }

    public IReadOnlyList<string> MembresAdministrateurs()
    {
        var groupe = NomGroupe(WellKnownSidType.BuiltinAdministratorsSid);
        var reprise = IntPtr.Zero;
        var code = NetApiIntervention.NetLocalGroupGetMembers(null, groupe, 3, out var tampon, -1, out var lues, out _, ref reprise);
        if (code != NetApiIntervention.Reussi) throw new ExceptionOutil($"Membres du groupe {groupe} illisibles (code Windows {code}).");
        try
        {
            var liste = new List<string>();
            var taille = Marshal.SizeOf<NetApiIntervention.MembreGroupe3>();
            for (var i = 0; i < lues; i++)
                liste.Add(Marshal.PtrToStructure<NetApiIntervention.MembreGroupe3>(IntPtr.Add(tampon, i * taille)).DomaineEtNom);
            return liste;
        }
        finally { NetApi.NetApiBufferFree(tampon); }
    }
}

/// <summary>SACL du dossier : seule la section « audit » est lue et écrite, les droits d'accès du dossier ne sont jamais touchés.</summary>
[SupportedOSPlatform("windows")]
public sealed class AuditFichiersWindows : IAuditFichiers
{
    private static SecurityIdentifier Sid(string compte) =>
        (SecurityIdentifier)new NTAccount(Environment.MachineName, compte).Translate(typeof(SecurityIdentifier));

    public void AjouterLecture(string dossier, string compte)
    {
        var info = new DirectoryInfo(dossier);
        var securite = info.GetAccessControl(AccessControlSections.Audit);
        securite.AddAuditRule(new FileSystemAuditRule(Sid(compte), FileSystemRights.ReadData | FileSystemRights.ListDirectory,
            InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AuditFlags.Success | AuditFlags.Failure));
        info.SetAccessControl(securite);
    }

    public void Retirer(string dossier, string compte)
    {
        var info = new DirectoryInfo(dossier);
        var securite = info.GetAccessControl(AccessControlSections.Audit);
        securite.RemoveAuditRuleAll(new FileSystemAuditRule(Sid(compte), FileSystemRights.ReadData, AuditFlags.Success | AuditFlags.Failure));
        info.SetAccessControl(securite);
    }
}
