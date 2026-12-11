using Pharma.Domain.Commun;

namespace Pharma.Domain.Ventes;

/// <summary>
/// Reste d'ordonnance à délivrer (script 231, décision Q5 du titulaire du 2026-12-09) : à une vente avec ordonnance, le vendeur note les
/// boîtes prescrites d'un produit du panier ; ce qui n'est pas délivré maintenant est gardé pour une visite suivante.
/// </summary>
public static class RegleResteOrdonnance
{
    public const string Ouvert = "ouvert", Delivre = "delivre", Clos = "clos";
    public const int QuantiteMax = 1000, MotifMin = 3, MotifMax = 300;

    /// <summary>Création : prescrit de 1 à 1 000 boîtes, strictement plus que ce qui est délivré maintenant (sinon rien à garder).</summary>
    public static void VerifierCreation(string produit, int prescrit, int delivreMaintenant)
    {
        if (prescrit is < 1 or > QuantiteMax)
            throw new RegleMetierException($"{produit} : boîtes prescrites de 1 à {QuantiteMax}.", "prescrit");
        if (prescrit <= delivreMaintenant)
            throw new RegleMetierException(
                $"{produit} : {delivreMaintenant} boîte(s) délivrée(s) pour {prescrit} prescrite(s), il ne reste rien à garder.", "prescrit");
    }

    /// <summary>Délivrance d'un reste : reste ouvert, au moins une boîte et pas plus que ce qui reste.</summary>
    public static void VerifierDelivrance(string produit, string statut, int prescrit, int dejaDelivre, int quantite)
    {
        if (statut != Ouvert) throw new RegleMetierException($"{produit} : ce reste d'ordonnance est déjà délivré ou clos.", "restes_patient");
        var restant = prescrit - dejaDelivre;
        if (quantite < 1)
            throw new RegleMetierException($"{produit} : mettez au moins une boîte au panier pour délivrer le reste.", "restes_patient");
        if (quantite > restant)
            throw new RegleMetierException($"{produit} : il reste {restant} boîte(s) à délivrer sur l'ordonnance, pas {quantite}.", "restes_patient");
    }

    /// <summary>
    /// Délivrance d'un reste dans une vente en tiers payant (script 232) : réglage « Tiers payant sur un reste d'ordonnance » désactivé
    /// (défaut), les boîtes du reste sont payées par le patient ; activé, elles suivent les contrôles Chifa habituels de la vente.
    /// </summary>
    public static bool PayeParLePatient(bool venteTiersPayant, bool tiersPayantResteActive) => venteTiersPayant && !tiersPayantResteActive;

    /// <summary>État après une délivrance : délivré quand tout est servi, sinon toujours ouvert (nouvelle délivrance partielle possible).</summary>
    public static string StatutApres(int prescrit, int dejaDelivre, int quantite) => dejaDelivre + quantite >= prescrit ? Delivre : Ouvert;

    /// <summary>
    /// Retour (avoir) d'une vente qui a gardé ou délivré ce reste (script 232, décision du titulaire du 2026-12-11) : boîtes rendues remises
    /// dans le reste à délivrer, au plus ce que cette vente a délivré sur ce reste moins ce qui en a déjà été remis, et jamais au-delà du
    /// prescrit (le délivré ne descend pas sous 0). Reste clos avec motif : rien n'est remis.
    /// </summary>
    public static int QuantiteRemise(string statut, int dejaDelivre, int delivreParLaVente, int dejaRemisDeLaVente, int quantiteRendue)
    {
        if (statut == Clos || quantiteRendue <= 0) return 0;
        return Math.Max(0, Math.Min(quantiteRendue, Math.Min(delivreParLaVente - dejaRemisDeLaVente, dejaDelivre)));
    }

    /// <summary>État après une remise : ouvert dès qu'il reste une boîte à délivrer (un reste « délivré » est rouvert).</summary>
    public static string StatutApresRemise(string statut, int prescrit, int dejaDelivre, int remise) =>
        remise <= 0 ? statut : dejaDelivre - remise >= prescrit ? Delivre : Ouvert;

    /// <summary>Message du retour pour un reste clos : rien n'est remis.</summary>
    public static string MessageResteClos(string produit) =>
        $"{produit} : reste d’ordonnance clos avec motif, les boîtes rendues ne sont pas remises dans le reste à délivrer.";

    /// <summary>Clôture d'un reste ouvert : motif de 3 à 300 caractères.</summary>
    public static string Motif(string? motif)
    {
        var m = string.IsNullOrWhiteSpace(motif) ? null : motif.Trim();
        if (m is null || m.Length < MotifMin) throw new RegleMetierException("Clore un reste d'ordonnance : le motif est obligatoire.", "motif");
        if (m.Length > MotifMax) throw new RegleMetierException($"Motif : {MotifMax} caractères au plus.", "motif");
        return m;
    }
}
