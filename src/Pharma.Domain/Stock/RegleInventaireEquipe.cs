using Pharma.Domain.Commun;

namespace Pharma.Domain.Stock;

/// <summary>Accès d'un employé à un rayon pendant un inventaire complet.</summary>
public enum AccesRayon
{
    /// <summary>Hors inventaire complet, rayon attribué à l'employé, ou aide déjà confirmée.</summary>
    Autorise,
    /// <summary>« Rayons conseillés » : rayon attribué à un autre employé, l'employé doit confirmer qu'il vient aider (noté au journal).</summary>
    AvertirAide,
    /// <summary>« Rayons imposés » : rayon non attribué à l'employé.</summary>
    Refuse
}

/// <summary>
/// Inventaire à plusieurs employés (script 230, décisions du titulaire du 2026-12-11) : comptage d'un même produit par plusieurs
/// employés (somme des comptes) ou par un seul (le premier qui l'ouvre le garde), répartition des rayons d'un inventaire complet
/// (conseillés ou imposés).
/// </summary>
public static class RegleInventaireEquipe
{
    /// <summary>Plusieurs employés peuvent compter le même produit (défaut).</summary>
    public const string ComptagePlusieurs = "plusieurs";
    /// <summary>Un seul employé par produit.</summary>
    public const string ComptageUnSeul = "un_seul";
    /// <summary>Rayons conseillés (défaut).</summary>
    public const string RepartitionConseilles = "conseilles";
    /// <summary>Rayons imposés.</summary>
    public const string RepartitionImposes = "imposes";

    public static readonly string[] Comptages = [ComptagePlusieurs, ComptageUnSeul];
    public static readonly string[] Repartitions = [RepartitionConseilles, RepartitionImposes];

    public const string MessageRayonImpose = "Ce rayon ne vous est pas attribué : en « Rayons imposés », chacun ne compte que ses rayons. Demandez au titulaire de vous l’attribuer.";
    public const string MessageAide = "Ce rayon est attribué à un collègue : confirmez que vous venez aider (c’est noté au journal).";

    /// <summary>« Terminer » un rayon : délai pendant lequel le comptage récent d'un collègue demande une confirmation (décision du 2026-12-11).</summary>
    public static readonly TimeSpan DelaiComptageRecent = TimeSpan.FromMinutes(10);

    /// <summary>Champ du refus « … terminer quand même ? » : le poste et le téléphone le reconnaissent pour poser la question.</summary>
    public const string ChampConfirmerTerminer = "confirmer_terminer";

    public static void VerifierReglages(string? comptage, string? repartition)
    {
        if (!Comptages.Contains(comptage)) throw new RegleMetierException("Choisissez qui peut compter un même produit.");
        if (!Repartitions.Contains(repartition)) throw new RegleMetierException("Choisissez la répartition des rayons.");
    }

    /// <summary>
    /// « Un seul employé par produit » : un produit tenu par un collègue est refusé avec son nom (le logiciel n'a pas de champ prénom :
    /// le nom complet de l'employé est affiché). En « plusieurs employés », rien n'est réservé.
    /// </summary>
    public static void VerifierReservation(string comptage, long? tenuPar, string? nomTenant, long utilisateurId)
    {
        if (comptage != ComptageUnSeul || tenuPar is not { } t || t == utilisateurId) return;
        throw new RegleMetierException(MessageReserve(nomTenant));
    }

    public static string MessageReserve(string? nomTenant) => $"En cours de comptage par {(string.IsNullOrWhiteSpace(nomTenant) ? "un collègue" : nomTenant.Trim())}.";

    /// <summary>
    /// Accès d'un employé à un rayon. Hors inventaire complet, la répartition ne joue pas. Un rayon attribué est toujours permis ;
    /// sinon « imposés » refuse ; « conseillés » demande la confirmation de l'aide (une fois, notée au journal) seulement pour un rayon
    /// attribué à un autre employé : un rayon attribué à personne se compte librement (décision du titulaire du 2026-12-11).
    /// </summary>
    public static AccesRayon Acces(string repartition, bool inventaireComplet, bool attribue, bool aideNotee, bool attribueAUnAutre) =>
        !inventaireComplet || attribue ? AccesRayon.Autorise
        : repartition == RepartitionImposes ? AccesRayon.Refuse
        : !attribueAUnAutre || aideNotee ? AccesRayon.Autorise
        : AccesRayon.AvertirAide;

    /// <summary>Exception de l'accès refusé ou à confirmer ; null si permis.</summary>
    public static RegleMetierException? Refus(AccesRayon acces) => acces switch
    {
        AccesRayon.Refuse => new RegleMetierException(MessageRayonImpose),
        AccesRayon.AvertirAide => new RegleMetierException(MessageAide),
        _ => null
    };

    /// <summary>
    /// « Terminer » un rayon (décision du titulaire du 2026-12-11) : toujours permis avec stock.ajuster, mais si un AUTRE employé a compté
    /// dans ce rayon depuis moins de 10 minutes, une confirmation qui le nomme est exigée. Renvoie la question (le plus récent des collègues),
    /// ou null si rien n'est à confirmer.
    /// </summary>
    public static string? ConfirmationTerminer(IEnumerable<(long UtilisateurId, string Nom, DateTime CompteLe)> comptes, long utilisateurId,
        DateTime maintenantUtc)
    {
        var recent = comptes.Where(c => c.UtilisateurId != utilisateurId && maintenantUtc - c.CompteLe.ToUniversalTime() < DelaiComptageRecent)
            .OrderByDescending(c => c.CompteLe).Select(c => ((string Nom, DateTime Le)?)(c.Nom, c.CompteLe)).FirstOrDefault();
        if (recent is not { } r) return null;
        var minutes = Math.Max(1, (int)Math.Floor((maintenantUtc - r.Le.ToUniversalTime()).TotalMinutes));
        return MessageTerminer(r.Nom, minutes);
    }

    public static string MessageTerminer(string? nom, int minutes) =>
        $"{(string.IsNullOrWhiteSpace(nom) ? "Un collègue" : nom.Trim())} a compté il y a {minutes} min : terminer quand même ?";

    /// <summary>
    /// « Repartir de zéro » sur un produit libéré (mode « un seul employé par produit », décision du titulaire du 2026-12-11) : permis
    /// seulement dans ce mode et quand un collègue a déjà compté ce produit.
    /// </summary>
    public static void VerifierRepartirDeZero(string comptage, bool compteDUnCollegue)
    {
        if (comptage != ComptageUnSeul)
            throw new RegleMetierException("« Repartir de zéro » ne sert qu’en « Un seul employé par produit » : chacun corrige son propre compte.");
        if (!compteDUnCollegue) throw new RegleMetierException("Aucun compte d’un collègue sur ce produit : rien à remettre à zéro.");
    }

    /// <summary>« Déjà compté : N, par … » : comptes des collègues sur une ligne (le sien exclu).</summary>
    public static string? DejaCompte(IEnumerable<(long UtilisateurId, string Nom, int Compte)> comptes, long utilisateurId)
    {
        var autres = comptes.Where(c => c.UtilisateurId != utilisateurId).ToList();
        return autres.Count == 0 ? null : $"Déjà compté : {autres.Sum(c => c.Compte)}, par {string.Join(", ", autres.Select(c => c.Nom))}";
    }

    /// <summary>Total d'une ligne : somme des comptes des employés, jamais au-delà du maximum d'une ligne.</summary>
    public static int Total(IEnumerable<int> comptes)
    {
        var total = comptes.Sum(c => (long)c);
        if (total > RegleInventaire.QuantiteMax) throw new RegleMetierException($"Quantité comptée entre 0 et {RegleInventaire.QuantiteMax}.");
        return (int)total;
    }
}
