namespace Pharma.Domain.Ventes;

/// <summary>
/// Ligne de la vente (une par lot servi) proposée à la liste CHIFA : DureeJours = durée du traitement connue de la caisse, sinon null ;
/// Posologie (lot 2 du connecteur Chifa, 2026-12-16) : celle retenue pour le produit, sinon null.
/// </summary>
public sealed record EntreeListeChifa(long ProduitId, int Quantite, int? DureeJours = null, PosologieChifa? Posologie = null);

/// <summary>
/// Ligne de la liste CHIFA d'une vente : ce que la personne qui saisit dans CHIFA-Officine recopie (code CNAS, nom CNAS, quantité, durée).
/// CodeCnas null : produit remboursable sans code CNAS, à associer (jamais un code inventé). DureeJours null : durée non connue de la caisse.
/// </summary>
/// <param name="Posologie">Lot 2 du connecteur Chifa (2026-12-16) : posologie retenue, null si non renseignée.</param>
/// <param name="SourceDuree">D'où vient la durée (RegleTraitementChifa.Source…) ; null si inconnue.</param>
/// <param name="Avertissement">Quantité qui ne correspond pas à la posologie × la durée (jamais bloquant) ; null sinon.</param>
/// <param name="BoitesTraitement">
/// Boîtes du traitement (posologie × durée ÷ contenance, 2026-12-16) : la caisse sert ce nombre sur plusieurs lots si besoin, et les boîtes
/// en plus sont payées par le patient (jamais en tiers payant) ; null si le calcul est impossible.
/// </param>
public sealed record LigneListeChifa(long ProduitId, string Produit, string? CodeCnas, string? NomCnas, int Quantite, int? DureeJours,
    PosologieChifa? Posologie = null, string? SourceDuree = null, string? Avertissement = null, int? BoitesTraitement = null)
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
            liste.Add(new LigneListeChifa(p.ProduitId, p.Nom, p.CodeCnas, p.NomCnas, g.Sum(l => l.Quantite), g.Max(l => l.DureeJours),
                g.Select(l => l.Posologie).FirstOrDefault(x => x is not null)));
        }
        return liste;
    }

    /// <summary>
    /// Médicaments d'une vente avec ordonnance (demande du titulaire du 2026-12-16 : durée et posologie pour toute vente avec ordonnance, Chifa
    /// ou non ; remplies par défaut, corrigées d'après l'ordonnance, contrôle du nombre de boîtes) : un par produit, dans l'ordre du panier,
    /// quantités regroupées. Exclus : prestations, parapharmacie (catégorie non médicament) et produits introuvables. À compléter ensuite par
    /// <see cref="Completer"/>, comme la liste CHIFA.
    /// </summary>
    public static IReadOnlyList<LigneListeChifa> ConstruireTraitements(IEnumerable<EntreeListeChifa> lignes, IReadOnlyDictionary<long, ProduitControleChifa> produits)
    {
        ArgumentNullException.ThrowIfNull(lignes);
        ArgumentNullException.ThrowIfNull(produits);
        var liste = new List<LigneListeChifa>();
        foreach (var g in lignes.Where(l => l.Quantite > 0).GroupBy(l => l.ProduitId))
        {
            if (!produits.TryGetValue(g.Key, out var p) || !p.Medicament) continue;
            liste.Add(new LigneListeChifa(p.ProduitId, p.Nom, p.CodeCnas, p.NomCnas, g.Sum(l => l.Quantite), null));
        }
        return liste;
    }

    /// <summary>Première ligne imprimée : code CNAS et nom CNAS (ou « code CNAS à associer » et notre produit).</summary>
    public static string Designation(LigneListeChifa l) =>
        l.CodeCnas is null ? $"{TexteSansCode} · {l.Produit}" : l.NomCnas is { Length: > 0 } nom ? $"{l.CodeCnas} · {nom}" : l.CodeCnas;

    /// <summary>Seconde ligne imprimée : quantité puis durée.</summary>
    public static string QuantiteDuree(LigneListeChifa l) =>
        $"Qté {l.Quantite} · {(l.DureeJours is { } d ? $"durée {d} j" : TexteDureeInconnue)}";

    /// <summary>
    /// Durée, posologie et avertissement de quantité de chaque ligne (lot 2 du connecteur Chifa, 2026-12-16). Durée : choix du vendeur,
    /// sinon durée de l'ordonnance (psychotrope ou stupéfiant : toujours celle de l'ordonnance, jamais changée dans la liste), sinon réglage
    /// du produit, sinon réglage général. Posologie : celle du vendeur, sinon celle réglée pour le produit.
    /// </summary>
    public static IReadOnlyList<LigneListeChifa> Completer(IReadOnlyList<LigneListeChifa> liste, IReadOnlyDictionary<long, ProduitControleChifa> produits,
        IReadOnlyDictionary<long, TraitementChifa>? choix, int? dureeOrdonnance, int? dureeGenerale)
    {
        ArgumentNullException.ThrowIfNull(liste);
        ArgumentNullException.ThrowIfNull(produits);
        return liste.Select(l =>
        {
            var p = produits.GetValueOrDefault(l.ProduitId);
            var c = choix?.GetValueOrDefault(l.ProduitId);
            var psychotrope = p?.SousRegistre == true;
            var (duree, source) = RegleTraitementChifa.Duree(psychotrope ? null : c?.DureeJours, psychotrope ? dureeOrdonnance : null,
                p?.DureeDefaut, dureeGenerale);
            // Durée lue sur l'ordonnance scannée (2026-12-16) : reprise par la caisse comme un choix, affichée « ordonnance »
            if (source == RegleTraitementChifa.SourceVendeur && c?.SourceDuree == RegleTraitementChifa.SourceOrdonnance)
                source = RegleTraitementChifa.SourceOrdonnance;
            var posologie = c?.Posologie ?? p?.PosologieDefaut;
            return l with
            {
                DureeJours = duree, SourceDuree = source, Posologie = posologie,
                Avertissement = RegleTraitementChifa.AvertissementQuantite(l.Quantite, posologie, duree, p?.Contenance),
                BoitesTraitement = RegleTraitementChifa.BoitesNecessaires(posologie, duree, p?.Contenance)
            };
        }).ToList();
    }

    /// <summary>Troisième ligne imprimée (lot 2 du connecteur Chifa) : posologie, ou rien si elle n'est pas renseignée.</summary>
    public static string? TextePosologie(LigneListeChifa l) => l.Posologie?.Texte;
}
