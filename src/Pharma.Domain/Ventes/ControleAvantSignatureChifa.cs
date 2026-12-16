namespace Pharma.Domain.Ventes;

/// <summary>
/// Produit de la vente vu par le contrôle : remboursable, tarif de référence, code CNAS (et présence dans la liste CNAS), stock vendable,
/// SHP par boîte (compris dans le prix de vente, hors tarif de référence), psychotrope ou stupéfiant (SousRegistre : durée du traitement connue).
/// Contenance (unités par boîte), DureeDefaut et PosologieDefaut (réglage du produit, lot 2 du connecteur Chifa, 2026-12-16) : servent
/// à la durée et à la posologie proposées dans la liste CHIFA et au contrôle de la quantité ; null si inconnus.
/// </summary>
public sealed record ProduitControleChifa(long ProduitId, string Nom, bool Remboursable, decimal? TarifReference, string? CodeCnas, bool CodeCnasEnListe,
    string? NomCnas, int StockVendable, decimal Shp = 0, bool SousRegistre = false, int? Contenance = null, int? DureeDefaut = null,
    PosologieChifa? PosologieDefaut = null, bool Medicament = true);

/// <summary>
/// Ligne du panier envoyée au contrôle (une ligne par lot servi : les lignes d'un même produit sont regroupées). PrixChifa : prix lu sur le
/// volet Chifa pour ce produit (null : ligne hors volet).
/// </summary>
public sealed record LigneControleChifa(long ProduitId, int Quantite, decimal Prix, decimal? PrixChifa = null);

/// <summary>Différence relevée : Rouge = à corriger avant de signer la facture dans CHIFA-Officine ; sinon simple information (orange).</summary>
public sealed record DifferenceChifa(string Code, string Texte, bool Rouge);

/// <summary>Résultat par produit : quantité vendue (lignes regroupées), stock vendable, code CNAS à saisir dans CHIFA-Officine, différences.</summary>
public sealed record ResultatControleChifa(long ProduitId, string Produit, string? CodeCnas, string? NomCnas, int Quantite, int Stock, decimal Prix,
    decimal? TarifReference, IReadOnlyList<DifferenceChifa> Differences)
{
    public bool Rouge => Differences.Any(d => d.Rouge);
}

/// <summary>
/// Contrôle de NOTRE vente avant la signature dans CHIFA-Officine (lot B, 2026-12-01) : à la caisse, en tiers payant CNAS ou CASNOS, les
/// produits de la vente sont comparés au stock et à ce que CHIFA-Officine connaît (code CNAS). La facture en cours dans CHIFA-Officine n'est
/// pas lisible (elle n'est dans STOCK.mdb qu'après la signature) : le contrôle porte sur notre vente seule. Il signale, il ne bloque pas.
/// En rouge : stock vendable insuffisant, produit inconnu, produit remboursable sans code CNAS, code CNAS absent de la dernière liste CNAS.
/// En information : non remboursable ou sans tarif de référence (payé par le patient, hors facture CHIFA), prix au-dessus du tarif de référence
/// (ligne de catalogue, prix hors SHP) ou au-dessus du prix Chifa (ligne d'un volet, prix complet SHP compris), comme la note de la caisse.
/// </summary>
public static class ControleAvantSignatureChifa
{
    public const string StockInsuffisant = "stock_insuffisant";
    public const string ProduitInconnu = "produit_inconnu";
    public const string SansCodeCnas = "sans_code_cnas";
    public const string CodeHorsListe = "code_hors_liste";
    public const string NonRemboursable = "non_remboursable";
    public const string SansTarif = "sans_tarif";
    public const string AuDessusTarif = "au_dessus_tarif";
    public const string AuDessusPrixChifa = "au_dessus_prix_chifa";

    public static IReadOnlyList<ResultatControleChifa> Comparer(IEnumerable<LigneControleChifa> lignes, IReadOnlyDictionary<long, ProduitControleChifa> produits)
    {
        ArgumentNullException.ThrowIfNull(lignes);
        ArgumentNullException.ThrowIfNull(produits);
        var resultats = new List<ResultatControleChifa>();
        // Ordre du panier gardé ; lignes d'un même produit (plusieurs lots) regroupées, prix le plus élevé retenu pour le tarif de référence
        foreach (var g in lignes.Where(l => l.Quantite > 0).GroupBy(l => l.ProduitId))
        {
            var quantite = g.Sum(l => l.Quantite);
            var prix = g.Max(l => l.Prix);
            if (!produits.TryGetValue(g.Key, out var p))
            {
                resultats.Add(new ResultatControleChifa(g.Key, $"Produit n° {g.Key}", null, null, quantite, 0, prix, null,
                    [new DifferenceChifa(ProduitInconnu, "Produit introuvable dans le catalogue", true)]));
                continue;
            }
            var d = new List<DifferenceChifa>();
            if (p.StockVendable < quantite)
                d.Add(new DifferenceChifa(StockInsuffisant,
                    $"Stock insuffisant : {Math.Max(p.StockVendable, 0)} boîte(s) vendable(s) pour {quantite} vendue(s)", true));
            if (p.Remboursable && p.TarifReference is not null)
            {
                if (p.CodeCnas is null)
                    d.Add(new DifferenceChifa(SansCodeCnas, "Sans code CNAS : introuvable dans CHIFA-Officine (associez son code CNAS)", true));
                else if (!p.CodeCnasEnListe)
                    d.Add(new DifferenceChifa(CodeHorsListe, $"Code CNAS {p.CodeCnas} absent de la dernière liste CNAS", true));
                // Ligne d'un volet : prix complet (SHP compris) comparé au prix Chifa du volet, comme la note de la caisse (LigneVente.EcartAuPrixChifa)
                var prixChifa = g.Max(l => l.PrixChifa);
                if (prixChifa is not null)
                {
                    if (prix > prixChifa.Value)
                        d.Add(new DifferenceChifa(AuDessusPrixChifa,
                            $"Prix au-dessus du prix Chifa du volet ({prixChifa.Value:N2} DA) : écart payé par le patient", false));
                }
                // SHP hors tarif de référence (décision du titulaire du 2026-12-01) : prix hors SHP comparé au tarif
                else if (prix - p.Shp > p.TarifReference.Value)
                    d.Add(new DifferenceChifa(AuDessusTarif,
                        $"Prix au-dessus du tarif de référence ({p.TarifReference.Value:N2} DA) : écart payé par le patient", false));
            }
            else if (!p.Remboursable)
                d.Add(new DifferenceChifa(NonRemboursable, "Non remboursable : payé par le patient, hors facture CHIFA", false));
            else
                d.Add(new DifferenceChifa(SansTarif, "Sans tarif de référence : payé par le patient, hors facture CHIFA", false));
            resultats.Add(new ResultatControleChifa(p.ProduitId, p.Nom, p.CodeCnas, p.NomCnas, quantite, p.StockVendable, prix, p.TarifReference, d));
        }
        return resultats;
    }
}
