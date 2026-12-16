using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Domain.Stock;

namespace Pharma.Domain.Ventes;

/// <summary>Boîtes à ouvrir pour servir des unités, et unités qui restent entamées après la vente.</summary>
public sealed record OuvertureDetail(int BoitesOuvertes, int UnitesEntameesApres);

/// <summary>
/// Vente au détail (script 256, décisions du titulaire du 2026-12-15) : un produit autorisé par le titulaire (contenance d'au moins 2
/// unités par boîte) se vend aussi à l'unité (comprimé, flacon). Jamais un psychotrope ni un stupéfiant, jamais en tiers payant (la part
/// de l'organisme se calcule à la boîte). Prix d'une unité : prix de la boîte (PPA du lot ou catalogue, SHP compris) divisé par la
/// contenance, arrondi au centime. Les unités sont prises d'abord dans les boîtes déjà ouvertes du lot, puis une boîte entière est ouverte.
/// </summary>
public static class RegleVenteDetail
{
    public const int ContenanceMinimum = 2;
    public const string ChampDetail = "detail";

    /// <summary>Prix d'une unité : prix de la boîte ÷ contenance, arrondi au centime.</summary>
    public static decimal PrixUnite(decimal prixBoite, int contenance) =>
        contenance < ContenanceMinimum ? throw new ArgumentOutOfRangeException(nameof(contenance))
            : Math.Round(prixBoite / contenance, 2, MidpointRounding.AwayFromZero);

    /// <summary>Unités vendables d'un lot : boîtes entières × contenance + unités des boîtes ouvertes.</summary>
    public static int UnitesDisponibles(int boites, int unitesEntamees, int contenance) => boites * contenance + unitesEntamees;

    /// <summary>
    /// Boîtes à ouvrir pour servir <paramref name="unites"/> : les unités déjà entamées d'abord, puis le moins de boîtes possible.
    /// Refus si le lot n'a pas assez d'unités.
    /// </summary>
    public static OuvertureDetail Ouvrir(int unites, int boites, int unitesEntamees, int contenance)
    {
        if (unites <= 0) throw new RegleMetierException("La quantité doit être d’au moins une unité.", ChampDetail);
        if (contenance < ContenanceMinimum) throw new ArgumentOutOfRangeException(nameof(contenance));
        if (unites <= unitesEntamees) return new OuvertureDetail(0, unitesEntamees - unites);
        var manque = unites - unitesEntamees;
        var aOuvrir = (manque + contenance - 1) / contenance;
        if (aOuvrir > boites)
            throw new RegleMetierException(
                $"Stock insuffisant : {UnitesDisponibles(boites, unitesEntamees, contenance)} unité(s) disponible(s) dans ce lot, {unites} demandée(s).", ChampDetail);
        return new OuvertureDetail(aOuvrir, unitesEntamees + aOuvrir * contenance - unites);
    }

    /// <summary>
    /// Le produit peut-il se vendre au détail dans cette vente ? Refus avec la raison : non autorisé par le titulaire, psychotrope ou
    /// stupéfiant (registre tenu à la boîte), vente en tiers payant.
    /// </summary>
    public static void VerifierAutorise(Produit produit, bool tiersPayant)
    {
        if (produit.UnitesDetail is not { } c || c < ContenanceMinimum)
            throw new RegleMetierException($"{produit.NomCommercial} : vente au détail non autorisée pour ce produit (fiche produit, « Vente au détail »).", ChampDetail);
        if (produit.EstSousRegistre)
            throw new RegleMetierException($"{produit.NomCommercial} : psychotrope ou stupéfiant, jamais vendu au détail.", ChampDetail);
        if (tiersPayant)
            throw new RegleMetierException($"{produit.NomCommercial} : vente au détail impossible en tiers payant (la prise en charge se calcule à la boîte).", ChampDetail);
    }

    /// <summary>
    /// Autorisation par le titulaire : contenance connue d'au moins 2 unités par boîte, et ni psychotrope ni stupéfiant.
    /// </summary>
    public static void VerifierAutorisation(string nom, int? contenance, bool sousRegistre)
    {
        if (contenance is not { } c || c < ContenanceMinimum)
            throw new RegleMetierException($"{nom} : indiquez d’abord le nombre d’unités par boîte (au moins {ContenanceMinimum}) pour autoriser la vente au détail.", "contenance");
        if (sousRegistre)
            throw new RegleMetierException($"{nom} : psychotrope ou stupéfiant, la vente au détail n’est pas permise.", ChampDetail);
    }

    /// <summary>
    /// Contenance d'un produit vendu au détail (relecture du 2026-12-16) : le prix d'une unité, le stock en unités et la valeur d'un écart
    /// d'inventaire en dépendent. Elle ne change pas tant que le produit est autorisé au détail ni tant que des boîtes ouvertes ont des unités.
    /// </summary>
    public static void VerifierChangementContenance(string nom, bool autorise, int unitesEntamees)
    {
        if (autorise)
            throw new RegleMetierException($"{nom} : la contenance ne peut pas changer tant que le produit est autorisé à la vente au détail "
                + "(le prix d’une unité en dépend) : retirez d’abord « Vente au détail » sur la fiche produit.", "contenance");
        if (unitesEntamees > 0)
            throw new RegleMetierException($"{nom} : la contenance ne peut pas changer tant que des boîtes ouvertes ont encore {unitesEntamees} unité(s) : "
                + "vendez-les, comptez-les à l’inventaire ou sortez-les du stock d’abord.", "contenance");
    }

    /// <summary>Stock lisible : « 3 boîtes + 12 unités », « 12 unités », « 3 boîtes ».</summary>
    public static string Stock(int boites, int unitesEntamees)
    {
        var b = $"{boites} boîte{(boites > 1 ? "s" : "")}";
        var u = $"{unitesEntamees} unité{(unitesEntamees > 1 ? "s" : "")}";
        return unitesEntamees == 0 ? b : boites == 0 ? u : $"{b} + {u}";
    }

    /// <summary>Unités servies par une vente au détail sur un lot (pour le contrôle du panier) : refus au-delà du disponible.</summary>
    public static void VerifierDisponible(Produit produit, Lot lot, int unitesDemandees, int contenance)
    {
        var dispo = UnitesDisponibles(lot.QuantiteDisponible, lot.UnitesEntamees, contenance);
        if (unitesDemandees > dispo)
            throw new RegleMetierException(
                $"{produit.NomCommercial}, lot {lot.NumeroLot} : {dispo} unité(s) disponible(s), {unitesDemandees} demandée(s).", ChampDetail);
    }
}
