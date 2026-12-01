using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

/// <summary>Contrôle de notre vente avant la signature dans CHIFA-Officine (lot B, 2026-12-01) : stock, code CNAS, remboursement, tarif.</summary>
public class ControleAvantSignatureChifaTests
{
    private static ProduitControleChifa P(long id, int stock = 10, bool remboursable = true, decimal? tarif = 100, string? code = "07607", bool enListe = true) =>
        new(id, $"Produit {id}", remboursable, tarif, code, enListe, code is null ? null : $"CNAS {code}", stock);

    private static ResultatControleChifa Seul(LigneControleChifa ligne, ProduitControleChifa produit) =>
        Assert.Single(ControleAvantSignatureChifa.Comparer([ligne], new Dictionary<long, ProduitControleChifa> { [produit.ProduitId] = produit }));

    [Fact]
    public void Produit_conforme_aucune_difference()
    {
        var r = Seul(new LigneControleChifa(1, 2, 100), P(1));
        Assert.Empty(r.Differences);
        Assert.False(r.Rouge);
        Assert.Equal("07607", r.CodeCnas);
    }

    [Fact]
    public void Stock_insuffisant_en_rouge()
    {
        var r = Seul(new LigneControleChifa(1, 3, 100), P(1, stock: 2));
        var d = Assert.Single(r.Differences);
        Assert.Equal(ControleAvantSignatureChifa.StockInsuffisant, d.Code);
        Assert.True(d.Rouge);
        Assert.Contains("2 boîte(s) vendable(s) pour 3 vendue(s)", d.Texte);
    }

    [Fact]
    public void Remboursable_sans_code_cnas_ou_code_retire_en_rouge()
    {
        Assert.Equal(ControleAvantSignatureChifa.SansCodeCnas, Assert.Single(Seul(new LigneControleChifa(1, 1, 100), P(1, code: null)).Differences).Code);
        var hors = Assert.Single(Seul(new LigneControleChifa(1, 1, 100), P(1, enListe: false)).Differences);
        Assert.Equal(ControleAvantSignatureChifa.CodeHorsListe, hors.Code);
        Assert.True(hors.Rouge);
    }

    [Fact]
    public void Non_remboursable_sans_tarif_ou_au_dessus_du_tarif_en_information()
    {
        var nr = Assert.Single(Seul(new LigneControleChifa(1, 1, 100), P(1, remboursable: false, code: null)).Differences);
        Assert.Equal((ControleAvantSignatureChifa.NonRemboursable, false), (nr.Code, nr.Rouge));
        var st = Assert.Single(Seul(new LigneControleChifa(1, 1, 100), P(1, tarif: null, code: null)).Differences);
        Assert.Equal((ControleAvantSignatureChifa.SansTarif, false), (st.Code, st.Rouge));
        var r = Seul(new LigneControleChifa(1, 1, 120), P(1, tarif: 100));
        var dt = Assert.Single(r.Differences);
        Assert.Equal((ControleAvantSignatureChifa.AuDessusTarif, false), (dt.Code, dt.Rouge));
        Assert.False(r.Rouge);
    }

    [Fact]
    public void SHP_hors_tarif_de_reference_liste_I_vendue_au_tarif_sans_ecart()
    {
        // Liste I au tarif 100 : vendue 102,50 SHP compris, aucune note ; 103 : 0,50 au-dessus du tarif hors SHP
        Assert.Empty(Seul(new LigneControleChifa(1, 1, 102.50m), P(1) with { Shp = 2.50m }).Differences);
        Assert.Equal(ControleAvantSignatureChifa.AuDessusTarif, Assert.Single(Seul(new LigneControleChifa(1, 1, 103m), P(1) with { Shp = 2.50m }).Differences).Code);
    }

    [Fact]
    public void Ligne_de_volet_comparee_au_prix_Chifa_SHP_compris()
    {
        // Volet à 102,50 (SHP compris) sur un tarif 100 : vendue 102,50, aucune note ; 104 : au-dessus du prix Chifa, jamais « au-dessus du tarif »
        Assert.Empty(Seul(new LigneControleChifa(1, 1, 102.50m, 102.50m), P(1) with { Shp = 2.50m }).Differences);
        var d = Assert.Single(Seul(new LigneControleChifa(1, 1, 104m, 102.50m), P(1) with { Shp = 2.50m }).Differences);
        Assert.Equal((ControleAvantSignatureChifa.AuDessusPrixChifa, false), (d.Code, d.Rouge));
        Assert.Contains("prix Chifa du volet", d.Texte);
        // Prix Chifa au-dessus du tarif (volet plus cher que notre tarif) : pas d'écart si on vend au prix Chifa
        Assert.Empty(Seul(new LigneControleChifa(1, 1, 130m, 130m), P(1)).Differences);
    }

    [Fact]
    public void Lignes_d_un_meme_produit_regroupees_dans_l_ordre_du_panier_produit_inconnu_en_rouge()
    {
        var produits = new Dictionary<long, ProduitControleChifa> { [1] = P(1, stock: 4), [2] = P(2) };
        var r = ControleAvantSignatureChifa.Comparer(
            [new LigneControleChifa(2, 1, 50), new LigneControleChifa(1, 2, 90), new LigneControleChifa(1, 3, 95), new LigneControleChifa(9, 1, 10),
             new LigneControleChifa(2, 0, 50)], produits);
        Assert.Equal([2L, 1L, 9L], r.Select(x => x.ProduitId));
        Assert.Equal(5, r[1].Quantite);
        Assert.Equal(95, r[1].Prix);
        Assert.True(r[1].Rouge);   // 5 vendues pour 4 en stock
        Assert.Equal(ControleAvantSignatureChifa.ProduitInconnu, Assert.Single(r[2].Differences).Code);
        Assert.False(r[0].Rouge);
    }
}
