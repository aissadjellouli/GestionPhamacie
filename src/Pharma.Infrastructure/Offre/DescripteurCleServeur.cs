using System.Security.AccessControl;
using System.Security.Principal;

namespace Pharma.Infrastructure.Offre;

/// <summary>
/// Descripteur de sécurité (propriété CNG « Security Descr ») de la clé de CE serveur pour l'offre (décision du titulaire du 2026-11-29).
/// Base : SYSTEM et Administrateurs, tout ; personne d'autre. Le compte du service de l'API (compte virtuel « NT SERVICE\PharmaOfficine API »
/// quand l'API ne tourne plus sous LocalSystem) y reçoit en plus le droit de LECTURE ET D'USAGE (GENERIC_READ : ouvrir la clé et signer ;
/// jamais l'écriture, la suppression ni le changement des droits), à sa demande, pour CE compte seulement. Construction pure (octets du
/// descripteur) : aucune clé n'est ouverte ici ; l'application à la clé est faite par <see cref="CleServeurCng"/>.
/// Sont refusés comme « compte » : tout groupe ou compte large (Tout le monde, Utilisateurs authentifiés, Utilisateurs, Invités, Anonyme,
/// accès réseau, ouverture de session interactive, Utilisateurs du domaine…) ; seuls un compte de service, un compte local ou de domaine
/// individuel et les comptes de service intégrés (Service local, Service réseau) sont acceptés.
/// </summary>
[System.Runtime.Versioning.SupportedOSPlatform("windows")]
public static class DescripteurCleServeur
{
    /// <summary>Droits de la création, sans autre compte : SYSTEM et Administrateurs seulement.</summary>
    public const string DroitsDeBase = "D:P(A;;GA;;;SY)(A;;GA;;;BA)";

    /// <summary>GENERIC_READ (0x80000000) : lecture et usage de la clé (signature) ; jamais d'écriture ni de changement des droits.</summary>
    public const int LectureEtUsage = unchecked((int)0x80000000);

    private static readonly SecurityIdentifier Systeme = new(WellKnownSidType.LocalSystemSid, null);
    private static readonly SecurityIdentifier Administrateurs = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    /// <summary>Descripteur de base (SYSTEM et Administrateurs), plus la lecture et l'usage pour chacun des comptes donnés.</summary>
    public static byte[] Construire(IEnumerable<SecurityIdentifier>? comptes = null)
    {
        var octets = Octets(new RawSecurityDescriptor(DroitsDeBase));
        foreach (var compte in comptes ?? []) octets = Autoriser(octets, compte);
        return octets;
    }

    /// <summary>
    /// Ajoute (ou remplace) l'accès « lecture et usage » du compte, sans toucher aux autres droits. Idempotent : le même compte donne le même
    /// descripteur. Compte large ou non individuel : <see cref="InvalidOperationException"/>.
    /// </summary>
    public static byte[] Autoriser(byte[] actuel, SecurityIdentifier compte)
    {
        VerifierCompte(compte);
        if (compte == Systeme || compte == Administrateurs) return actuel;   // ont déjà tous les droits : rien à ajouter, rien à retirer
        var sd = new RawSecurityDescriptor(actuel, 0);
        var dacl = sd.DiscretionaryAcl ?? throw new InvalidOperationException("Descripteur de la clé sans liste de contrôle d'accès : refusé (rien n'est changé).");
        RetirerAcesDe(dacl, compte);
        dacl.InsertAce(dacl.Count, new CommonAce(AceFlags.None, AceQualifier.AccessAllowed, LectureEtUsage, compte, false, null));
        return Octets(sd);
    }

    /// <summary>
    /// Retire les accès accordés à ce compte (retour arrière de <see cref="Autoriser"/>). SYSTEM et Administrateurs ne se retirent jamais
    /// (<see cref="InvalidOperationException"/>) : la clé resterait inutilisable.
    /// </summary>
    public static byte[] Retirer(byte[] actuel, SecurityIdentifier compte)
    {
        if (compte == Systeme || compte == Administrateurs)
            throw new InvalidOperationException("SYSTEM et les Administrateurs gardent toujours l'accès à la clé de ce serveur : rien n'est retiré.");
        var sd = new RawSecurityDescriptor(actuel, 0);
        if (sd.DiscretionaryAcl is { } dacl) RetirerAcesDe(dacl, compte);
        return Octets(sd);
    }

    /// <summary>Vrai si le descripteur donne au compte un accès autorisé (lecture et usage).</summary>
    public static bool Autorise(byte[] descripteur, SecurityIdentifier compte)
    {
        var dacl = new RawSecurityDescriptor(descripteur, 0).DiscretionaryAcl;
        return dacl is not null && dacl.Cast<GenericAce>().OfType<CommonAce>()
            .Any(a => a.AceQualifier == AceQualifier.AccessAllowed && a.SecurityIdentifier == compte && (a.AccessMask & LectureEtUsage) != 0);
    }

    /// <summary>Comptes (hors SYSTEM et Administrateurs) qui ont un accès autorisé : pour l'affichage de la commande, jamais de secret.</summary>
    public static IReadOnlyList<SecurityIdentifier> ComptesAutorises(byte[] descripteur)
    {
        var dacl = new RawSecurityDescriptor(descripteur, 0).DiscretionaryAcl;
        return dacl is null ? [] : dacl.Cast<GenericAce>().OfType<CommonAce>()
            .Where(a => a.AceQualifier == AceQualifier.AccessAllowed && a.SecurityIdentifier != Systeme && a.SecurityIdentifier != Administrateurs)
            .Select(a => a.SecurityIdentifier).Distinct().ToList();
    }

    /// <summary>
    /// Compte acceptable : liste fermée de formes, jamais un groupe large. Services (S-1-5-80-…), Service local (S-1-5-19), Service réseau
    /// (S-1-5-20), compte local ou de domaine individuel (S-1-5-21-…, identifiant relatif 1000 ou plus : ni Administrateur, ni Invité, ni
    /// Utilisateurs du domaine). SYSTEM et Administrateurs ont déjà l'accès.
    /// </summary>
    public static bool CompteAcceptable(SecurityIdentifier compte)
    {
        if (compte == Systeme || compte == Administrateurs) return true;
        var valeur = compte.Value;
        if (valeur is "S-1-5-19" or "S-1-5-20") return true;
        if (valeur.StartsWith("S-1-5-80-", StringComparison.Ordinal)) return true;
        if (!valeur.StartsWith("S-1-5-21-", StringComparison.Ordinal)) return false;
        var dernier = valeur[(valeur.LastIndexOf('-') + 1)..];
        return int.TryParse(dernier, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var rid) && rid >= 1000;
    }

    private static void VerifierCompte(SecurityIdentifier compte)
    {
        if (!CompteAcceptable(compte))
            throw new InvalidOperationException("Compte refusé : l'accès à la clé de ce serveur ne se donne qu'à un compte de service ou à un compte individuel, "
                                                + "jamais à un groupe ou à un compte large (Tout le monde, Utilisateurs, Utilisateurs authentifiés, Invités…).");
    }

    private static void RetirerAcesDe(RawAcl dacl, SecurityIdentifier compte)
    {
        for (var i = dacl.Count - 1; i >= 0; i--)
            if (dacl[i] is CommonAce a && a.SecurityIdentifier == compte) dacl.RemoveAce(i);
    }

    private static byte[] Octets(RawSecurityDescriptor sd)
    {
        var octets = new byte[sd.BinaryLength];
        sd.GetBinaryForm(octets, 0);
        return octets;
    }
}
