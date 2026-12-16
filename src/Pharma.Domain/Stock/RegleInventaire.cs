using Pharma.Domain.Commun;

namespace Pharma.Domain.Stock;

/// <summary>Sort d'une ligne comptée : conforme, ajustée tout de suite (sous les seuils) ou à valider par le titulaire.</summary>
public enum DecisionEcart { Conforme, Ajuste, AValider }

public sealed record RayonInventaire(string Rayon, DateTime? DernierInventaire, int NombreLots, int LotsDateAVerifier, long? EnCoursId);

public static class RegleInventaire
{
    public const int QuantiteMax = 100_000;

    public static void VerifierComptage(int compte)
    {
        if (compte is < 0 or > QuantiteMax)
            throw new RegleMetierException($"Quantité comptée entre 0 et {QuantiteMax}.");
    }

    public const string ChampUnites = "compte_unites";

    /// <summary>Comptage d'unités déjà saisi (inventaire à plusieurs, relecture du 2026-12-16) : effacé d'abord, jamais écrasé.</summary>
    public static string MessageUnitesDejaComptees(int deja) =>
        $"Unités des boîtes ouvertes déjà comptées ({deja}) : effacez ce comptage pour le refaire.";

    /// <summary>Unités comptées dans les boîtes ouvertes d'un lot (vente au détail, script 257).</summary>
    public static void VerifierComptageUnites(int unites)
    {
        if (unites is < 0 or > QuantiteMax)
            throw new RegleMetierException($"Unités comptées entre 0 et {QuantiteMax}.", ChampUnites);
    }

    /// <summary>
    /// Un écart est ajusté tout de suite s'il reste strictement sous les deux seuils : nombre de boîtes ET valeur au prix d'achat.
    /// Un écart égal à un seuil attend la validation du titulaire.
    /// </summary>
    public static DecisionEcart Decider(int ecart, decimal valeurEcart, int seuilBoites, decimal seuilMontant) =>
        ecart == 0 ? DecisionEcart.Conforme
        : Math.Abs(ecart) < seuilBoites && Math.Abs(valeurEcart) < seuilMontant ? DecisionEcart.Ajuste
        : DecisionEcart.AValider;

    /// <summary>
    /// Vente au détail (script 257) : écart en boîtes et en unités des boîtes ouvertes d'un même lot. Conforme si les deux sont nuls ;
    /// sinon les seuils jouent sur les boîtes équivalentes (boîtes + unités ÷ contenance, arrondi au-dessus) et sur la valeur totale.
    /// </summary>
    public static DecisionEcart DeciderAvecUnites(int ecart, int ecartUnites, int contenance, decimal valeurTotale, int seuilBoites, decimal seuilMontant)
    {
        if (ecartUnites == 0) return Decider(ecart, valeurTotale, seuilBoites, seuilMontant);
        var equivalentes = Math.Abs(ecart) + (Math.Abs(ecartUnites) + Math.Max(1, contenance) - 1) / Math.Max(1, contenance);
        return equivalentes < seuilBoites && Math.Abs(valeurTotale) < seuilMontant ? DecisionEcart.Ajuste : DecisionEcart.AValider;
    }

    /// <summary>Valeur d'un écart en unités : prix d'achat de la boîte ÷ contenance, par unité, arrondi au centime.</summary>
    public static decimal ValeurUnites(int ecartUnites, decimal prixAchatBoite, int contenance) =>
        Math.Round(ecartUnites * prixAchatBoite / Math.Max(1, contenance), 2, MidpointRounding.AwayFromZero);

    /// <summary>
    /// Rayon proposé aujourd'hui : d'abord ceux qui ont des lots « date à vérifier » (reprise),
    /// puis ceux jamais comptés, puis celui compté il y a le plus longtemps. Un rayon vide n'est pas proposé.
    /// </summary>
    public static RayonInventaire? Proposer(IEnumerable<RayonInventaire> rayons) =>
        rayons.Where(r => r.NombreLots > 0)
              .OrderByDescending(r => r.EnCoursId is not null)        // terminer d'abord un comptage commencé
              .ThenByDescending(r => r.LotsDateAVerifier > 0)
              .ThenBy(r => r.DernierInventaire ?? DateTime.MinValue)
              .ThenBy(r => r.Rayon, StringComparer.Ordinal)
              .FirstOrDefault();

    /// <summary>Une date de péremption confirmée ne peut pas être déjà passée (le lot serait à retirer, pas à recompter).</summary>
    public static void VerifierDate(DateOnly? dateVerifiee, DateOnly aujourdhui)
    {
        if (dateVerifiee is { } d && d < aujourdhui.AddYears(-1))
            throw new RegleMetierException("Date de péremption invraisemblable : vérifiez la boîte.");
    }
}
