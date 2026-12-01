namespace Pharma.Domain.Ventes;

/// <summary>Ligne de la vente (une par lot servi) proposée à la liste CHIFA : DureeJours = durée du traitement connue de la caisse, sinon null.</summary>
public sealed record EntreeListeChifa(long ProduitId, int Quantite, int? DureeJours = null);

/// <summary>
/// Ligne de la liste CHIFA d'une vente : ce que la personne qui saisit dans CHIFA-Officine recopie (code CNAS, nom CNAS, quantité, durée).
/// CodeCnas null : produit remboursable sans code CNAS, à associer (jamais un code inventé). DureeJours null : durée non connue de la caisse.
/// </summary>
public sealed record LigneListeChifa(long ProduitId, string Produit, string? CodeCnas, string? NomCnas, int Quantite, int? DureeJours)
{
    public bool SansCode => CodeCnas is null;
}

/// <summary>
/// Liste CHIFA de la vente (passerelle, lot P1, 2026-12-01) : en tiers payant CNAS ou CASNOS, les produits que la facture CHIFA-Officine doit
/// porter, dans l'ordre du panier (lignes d'un même produit regroupées), pour être saisis sans chercher les codes. Retenus : les produits
/// remboursables avec un tarif de référence (même règle que le contrôle avant signature). Exclus : prestations (sans produit), produits non
/// remboursables ou sans tarif de référence (payés par le patient, hors facture CHIFA) et produits introuvables. Aucun code-barres (lot P2).
/// </summary>
public static class ListeChifaVente
{
    public const string Titre = "Liste CHIFA";
    public const string TexteSansCode = "code CNAS à associer";
    public const string TexteDureeInconnue = "durée —";

    /// <summary>Produit retenu : remboursable et avec un tarif de référence.</summary>
    public static bool Retenu(bool remboursable, decimal? tarifReference) => remboursable && tarifReference is not null;

    /// <summary>Durée de la ligne : celle de l'ordonnance pour un psychotrope ou stupéfiant seulement (durée saisie à la caisse), sinon inconnue.</summary>
    public static int? DureePourProduit(bool sousRegistre, int? dureeOrdonnance) => sousRegistre && dureeOrdonnance is > 0 ? dureeOrdonnance : null;

    public static IReadOnlyList<LigneListeChifa> Construire(IEnumerable<EntreeListeChifa> lignes, IReadOnlyDictionary<long, ProduitControleChifa> produits)
    {
        ArgumentNullException.ThrowIfNull(lignes);
        ArgumentNullException.ThrowIfNull(produits);
        var liste = new List<LigneListeChifa>();
        foreach (var g in lignes.Where(l => l.Quantite > 0).GroupBy(l => l.ProduitId))
        {
            if (!produits.TryGetValue(g.Key, out var p) || !Retenu(p.Remboursable, p.TarifReference)) continue;
            liste.Add(new LigneListeChifa(p.ProduitId, p.Nom, p.CodeCnas, p.NomCnas, g.Sum(l => l.Quantite), g.Max(l => l.DureeJours)));
        }
        return liste;
    }

    /// <summary>Première ligne imprimée : code CNAS et nom CNAS (ou « code CNAS à associer » et notre produit).</summary>
    public static string Designation(LigneListeChifa l) =>
        l.CodeCnas is null ? $"{TexteSansCode} · {l.Produit}" : l.NomCnas is { Length: > 0 } nom ? $"{l.CodeCnas} · {nom}" : l.CodeCnas;

    /// <summary>Seconde ligne imprimée : quantité puis durée.</summary>
    public static string QuantiteDuree(LigneListeChifa l) =>
        $"Qté {l.Quantite} · {(l.DureeJours is { } d ? $"durée {d} j" : TexteDureeInconnue)}";
}
