namespace Pharma.Domain.Ventes;

/// <summary>
/// Nombre de vignettes à coller sur la facture d'une vente Chifa (lot A « petits Chifa », 2026-12-01) : nombre de boîtes des lignes
/// remboursées, c'est-à-dire des lignes produit dont l'organisme paie une part (part organisme &gt; 0). Une prestation (sans boîte) et
/// une ligne que l'organisme ne prend pas en charge ne comptent pas. Hypothèse : une boîte porte une seule vignette (À VÉRIFIER).
/// Affiché seulement pour une vente CNAS ou CASNOS (la carte Chifa) : MDN et autres organismes non confirmés.
/// </summary>
public static class VignettesVente
{
    /// <summary>Organisme dont les ventes demandent des vignettes : CNAS ou CASNOS (code de l'organisme).</summary>
    public static bool Concerne(string? codeOrganisme) => codeOrganisme is "CNAS" or "CASNOS";

    /// <summary>Somme des boîtes des lignes produit à part organisme strictement positive.</summary>
    public static int Nombre(IEnumerable<(int Quantite, decimal PartOrganisme, bool Prestation)> lignes) =>
        lignes.Where(l => !l.Prestation && l.Quantite > 0 && l.PartOrganisme > 0).Sum(l => l.Quantite);
}
