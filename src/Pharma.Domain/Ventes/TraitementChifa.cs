using System.Globalization;
using Pharma.Domain.Commun;

namespace Pharma.Domain.Ventes;

/// <summary>
/// Posologie d'un produit d'une vente Chifa (lot 2 du connecteur Chifa, décision du titulaire du 2026-12-16) : quantité par prise, unité,
/// prises par jour (« 1 comprimé × 3 par jour »). Format provisoire, à rapprocher de celui de CHIFA-Officine après le relevé à l'officine.
/// </summary>
public sealed record PosologieChifa(decimal ParPrise, string Unite, int PrisesParJour)
{
    /// <summary>Texte affiché et imprimé : « 1 comprimé × 3 par jour », « 0.5 sachet × 2 par jour ».</summary>
    public string Texte => $"{ParPrise.ToString("0.##", CultureInfo.InvariantCulture)} {Unite} × {PrisesParJour} par jour";
}

/// <summary>Durée (jours) et posologie d'un produit de la vente Chifa ; null : non renseignée. SourceDuree : d'où vient la durée.</summary>
public sealed record TraitementChifa(long ProduitId, int? DureeJours, PosologieChifa? Posologie, string? SourceDuree = null);

/// <summary>
/// Durée et posologie par produit d'une vente CNAS ou CASNOS (lot 2 du connecteur Chifa, décisions du titulaire du 2026-12-16) :
/// durée proposée par le réglage (produit, sinon général), changée par le vendeur si l'ordonnance dit autre chose (3, 7, 10, 14, 21 jours
/// ou une autre durée) ; durée de l'ordonnance pour un psychotrope ou stupéfiant. Rien n'est bloquant : le pharmacien décide.
/// </summary>
public static class RegleTraitementChifa
{
    /// <summary>Durées proposées en un clic ; toute autre durée de 1 à <see cref="DureeMax"/> jours se saisit.</summary>
    public static readonly IReadOnlyList<int> DureesProposees = [3, 7, 10, 14, 21];
    /// <summary>Même borne que la durée du traitement d'une ordonnance de psychotrope (OrdonnanceSaisie.DureeMax).</summary>
    public const int DureeMax = 3650;
    public const decimal ParPriseMax = 100;
    public const int PrisesParJourMax = 24;
    public const int UniteLongueurMax = 30;

    /// <summary>Unités proposées à l'écran ; une autre unité se saisit.</summary>
    public static readonly IReadOnlyList<string> UnitesProposees =
        ["comprimé", "gélule", "sachet", "cuillère", "ml", "goutte", "suppositoire", "ampoule", "application", "inhalation", "injection"];

    /// <summary>Unités comptées une par une dans une boîte (contenance du produit) : seules à servir au contrôle de la quantité.</summary>
    private static readonly HashSet<string> UnitesComptees =
        new(["comprimé", "comprimés", "gélule", "gélules", "sachet", "sachets", "suppositoire", "suppositoires", "ampoule", "ampoules"],
            StringComparer.OrdinalIgnoreCase);

    public const string SourceVendeur = "vendeur", SourceOrdonnance = "ordonnance", SourceProduit = "produit", SourceGeneral = "general";

    public const string ChampDuree = "duree_chifa", ChampPosologie = "posologie_chifa";

    /// <summary>Durée valide (1 à DureeMax jours) ou absente.</summary>
    public static bool DureeValide(int? jours) => jours is null or (>= 1 and <= DureeMax);

    /// <summary>Posologie nettoyée (unité sans espaces superflus) ; refus si une valeur sort des bornes.</summary>
    public static PosologieChifa? Verifier(PosologieChifa? p)
    {
        if (p is null) return null;
        var unite = (p.Unite ?? "").Trim();
        if (p.ParPrise <= 0 || p.ParPrise > ParPriseMax || decimal.Round(p.ParPrise, 2) != p.ParPrise)
            throw new RegleMetierException($"Posologie : quantité par prise entre 0,01 et {ParPriseMax} (deux décimales au plus).", ChampPosologie);
        if (p.PrisesParJour < 1 || p.PrisesParJour > PrisesParJourMax)
            throw new RegleMetierException($"Posologie : de 1 à {PrisesParJourMax} prises par jour.", ChampPosologie);
        if (unite.Length is 0 or > UniteLongueurMax)
            throw new RegleMetierException($"Posologie : unité obligatoire ({UniteLongueurMax} caractères au plus).", ChampPosologie);
        return p with { Unite = unite };
    }

    private static readonly HashSet<string> Sources = [SourceVendeur, SourceOrdonnance, SourceProduit, SourceGeneral];

    /// <summary>Traitement vérifié : durée dans les bornes, source connue (vendeur par défaut si la durée est donnée sans source), posologie valide.</summary>
    public static TraitementChifa Verifier(TraitementChifa t)
    {
        if (!DureeValide(t.DureeJours))
            throw new RegleMetierException($"Durée du traitement : de 1 à {DureeMax} jours.", ChampDuree);
        var source = t.DureeJours is null ? null : t.SourceDuree is { } s && Sources.Contains(s) ? s : SourceVendeur;
        return t with { Posologie = Verifier(t.Posologie), SourceDuree = source };
    }

    /// <summary>
    /// Durée retenue et sa source : choix du vendeur, sinon durée de l'ordonnance (psychotrope ou stupéfiant), sinon réglage du produit,
    /// sinon réglage général ; (null, null) si aucune n'est connue.
    /// </summary>
    public static (int? Jours, string? Source) Duree(int? vendeur, int? ordonnance, int? produit, int? general) =>
        vendeur is > 0 ? (vendeur, SourceVendeur)
        : ordonnance is > 0 ? (ordonnance, SourceOrdonnance)
        : produit is > 0 ? (produit, SourceProduit)
        : general is > 0 ? (general, SourceGeneral)
        : (null, null);

    /// <summary>Unités nécessaires au traitement (posologie × durée), arrondies à l'unité supérieure ; null si l'un manque.</summary>
    public static int? UnitesNecessaires(PosologieChifa? p, int? jours) =>
        p is null || jours is not > 0 ? null : (int)Math.Ceiling(p.ParPrise * p.PrisesParJour * jours.Value);

    /// <summary>Boîtes nécessaires d'après la contenance ; null si inconnu ou si l'unité ne se compte pas dans la boîte (ml, gouttes…).</summary>
    public static int? BoitesNecessaires(PosologieChifa? p, int? jours, int? contenance) =>
        p is null || contenance is not > 0 || !UnitesComptees.Contains(p.Unite.Trim()) || UnitesNecessaires(p, jours) is not { } u
            ? null : (int)Math.Ceiling(u / (decimal)contenance.Value);

    /// <summary>
    /// Avertissement (jamais bloquant) quand la quantité vendue ne correspond pas à la posologie × la durée ; null si elle correspond ou si
    /// le contrôle est impossible (posologie, durée ou contenance inconnue, unité non comptée).
    /// </summary>
    public static string? AvertissementQuantite(int boites, PosologieChifa? p, int? jours, int? contenance)
    {
        if (BoitesNecessaires(p, jours, contenance) is not { } besoin || besoin == boites) return null;
        var detail = $"{p!.Texte} pendant {jours} j = {UnitesNecessaires(p, jours)} {p.Unite}, soit {besoin} boîte{(besoin > 1 ? "s" : "")} de {contenance}";
        return boites < besoin
            ? $"Quantité insuffisante pour le traitement : {detail} (vendu : {boites}). À vérifier avec l’ordonnance."
            : $"Quantité supérieure au traitement : {detail} (vendu : {boites}). À vérifier avec l’ordonnance.";
    }

    /// <summary>Texte imprimé sous un médicament du ticket (vente avec ordonnance hors Chifa, 2026-12-16) : posologie puis durée ; null si aucune.</summary>
    public static string? TexteTicket(TraitementChifa t) =>
        (t.Posologie?.Texte, t.DureeJours) switch
        {
            (null, null) => null,
            ({ } p, null) => p,
            (null, { } j) => $"durée {j} j",
            ({ } p, { } j) => $"{p} · {j} j",
        };

    /// <summary>Ligne de la liste sans durée ou sans posologie : rappel à l'écran, jamais bloquant.</summary>
    public static bool ACompleter(int? jours, PosologieChifa? p) => jours is null || p is null;
}
