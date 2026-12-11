using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;

namespace Pharma.Domain.Ventes;

/// <summary>Réglages du titulaire (script 233) : âge maximal de l'ordonnance en mois (12 par défaut) ; délivrances au plus (null : sans maximum).</summary>
public sealed record ParametresAncienneOrdonnance(int AgeMaxMois = RegleAncienneOrdonnance.AgeMaxDefaut, int? DelivrancesMax = null);

/// <summary>
/// Délivrance sur une ancienne ordonnance du patient (script 233, décisions du titulaire du 2026-12-09, A1 à A4) : un produit de liste I
/// ou II d'une ordonnance déjà enregistrée avec une vente passée du patient est délivré de nouveau, jamais un psychotrope ni un
/// stupéfiant, toujours en vente libre. Règles pures, appliquées par le serveur à l'aperçu et à l'encaissement.
/// </summary>
public static class RegleAncienneOrdonnance
{
    public const int AgeMaxDefaut = 12, AgeMaxBorne = 24, DelivrancesMaxBorne = 50;
    public const string Champ = "ancienne_ordonnance";

    /// <summary>Réglages : âge de 1 à 24 mois ; maximum de délivrances vide (sans maximum) ou de 1 à 50.</summary>
    public static ParametresAncienneOrdonnance Reglages(int ageMaxMois, int? delivrancesMax)
    {
        if (ageMaxMois is < 1 or > AgeMaxBorne)
            throw new RegleMetierException($"Âge maximal d’une ancienne ordonnance : de 1 à {AgeMaxBorne} mois.", "age_max");
        if (delivrancesMax is < 1 or > DelivrancesMaxBorne)
            throw new RegleMetierException($"Délivrances sur une même ancienne ordonnance : vide (sans maximum) ou de 1 à {DelivrancesMaxBorne}.", "delivrances_max");
        return new ParametresAncienneOrdonnance(ageMaxMois, delivrancesMax);
    }

    /// <summary>A1 : date de prescription la plus ancienne acceptée (aujourd'hui moins l'âge maximal, en mois).</summary>
    public static DateOnly DateMin(DateOnly aujourdhui, int ageMaxMois) => aujourdhui.AddMonths(-ageMaxMois);

    /// <summary>A1 : ordonnance prescrite depuis au plus l'âge maximal (jamais dans le futur).</summary>
    public static bool DansLAge(DateOnly datePrescription, DateOnly aujourdhui, int ageMaxMois) =>
        datePrescription >= DateMin(aujourdhui, ageMaxMois) && datePrescription <= aujourdhui;

    /// <summary>A2 : maximum atteint (une délivrance = une vente sur cette ordonnance ; null : sans maximum).</summary>
    public static bool MaximumAtteint(int delivrances, int? delivrancesMax) => delivrancesMax is { } m && delivrances >= m;

    /// <summary>
    /// Ordonnance acceptée : même patient (bénéficiaire inscrit sur l'ordonnance), médecin ou image d'ordonnance enregistrés, dans l'âge
    /// maximal (A1), maximum de délivrances non atteint (A2).
    /// </summary>
    public static void VerifierOrdonnance(bool memePatient, bool medecinOuImage, DateOnly datePrescription, DateOnly aujourdhui,
        ParametresAncienneOrdonnance p, int delivrances)
    {
        if (!memePatient)
            throw new RegleMetierException("Cette ancienne ordonnance est au nom d’un autre patient.", "patient");
        if (!medecinOuImage)
            throw new RegleMetierException("Ancienne ordonnance sans médecin ni image enregistrés : elle ne peut pas être reprise.", Champ);
        if (!DansLAge(datePrescription, aujourdhui, p.AgeMaxMois))
            throw new RegleMetierException(
                $"Ordonnance du {datePrescription:dd/MM/yyyy} : plus de {p.AgeMaxMois} mois, elle ne peut plus être reprise (réglage du titulaire).", Champ);
        if (MaximumAtteint(delivrances, p.DelivrancesMax))
            throw new RegleMetierException(
                $"Ordonnance du {datePrescription:dd/MM/yyyy} : {delivrances} délivrance(s) déjà faite(s) sur cette ancienne ordonnance, maximum {p.DelivrancesMax} atteint.", Champ);
    }

    /// <summary>A4 : toujours une vente libre, jamais en tiers payant (ni volet ni vente facturée par Chifa).</summary>
    public static void VerifierVenteLibre(bool tiersPayant)
    {
        if (tiersPayant)
            throw new RegleMetierException(
                "Délivrance sur une ancienne ordonnance : toujours en vente libre, aucune part de l’organisme. Passez la vente en vente libre.", "tiers_payant");
    }

    /// <summary>Raison pour laquelle un produit de l'ancienne ordonnance ne peut pas être délivré de nouveau ; null : délivrable.</summary>
    public static string? RaisonNonDelivrable(Produit p, bool resteOuvert)
    {
        if (p.EstSousRegistre) return "psychotrope ou stupéfiant : jamais sur une ancienne ordonnance";
        if (!p.EstSurOrdonnance) return "se vend sans ordonnance";
        if (!p.Actif) return "produit désactivé";
        if (resteOuvert) return "reste d’ordonnance ouvert : « Délivrer le reste »";
        return null;
    }

    /// <summary>Quantité : au moins une boîte et au plus ce que la vente d'origine a délivré de ce produit (option restrictive, à confirmer).</summary>
    public static void VerifierQuantite(string produit, int quantite, int quantiteOrigine)
    {
        if (quantite < 1)
            throw new RegleMetierException($"{produit} : au moins une boîte.", Champ);
        if (quantite > quantiteOrigine)
            throw new RegleMetierException(
                $"{produit} : {quantite} boîte(s) pour {quantiteOrigine} délivrée(s) avec l’ordonnance d’origine : au plus {quantiteOrigine}.", Champ);
    }
}
