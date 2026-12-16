using Pharma.Domain.Commun;
using Pharma.Domain.Stock;
using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

/// <summary>
/// Vente au détail, suite (script 257) : répartition des unités entre boîte scannée, boîtes ouvertes sans identité et identifiées,
/// retrait des unités (inventaire, périmé), décision d'inventaire avec un écart en unités.
/// </summary>
public class VenteDetailSuiteTests
{
    private const int C = 20;

    [Fact]
    public void Sans_boite_identifiee_les_unites_entamees_d_abord_puis_une_boite_sans_identite()
    {
        var prises = RegleBoitesDetail.Repartir(15, C, new StockUnites(2, 0, 5, []));
        Assert.Equal([new PriseDetail(null, 5, false, null), new PriseDetail(null, 10, true, null)], prises);
    }

    [Fact]
    public void Boite_scannee_entiere_ouverte_en_premier_avec_ses_unites_restantes()
    {
        var prises = RegleBoitesDetail.Repartir(7, C, new StockUnites(3, 3, 0, []), (42, true));
        Assert.Equal([new PriseDetail(42, 7, true, 13)], prises);
    }

    [Fact]
    public void Boite_scannee_deja_ouverte_servie_puis_les_autres_sources()
    {
        var stock = new StockUnites(1, 0, 4 + 3, [new BoiteEntamee(42, 4)]);   // 3 unités sans identité, 4 dans la boîte 42
        var prises = RegleBoitesDetail.Repartir(9, C, stock, (42, false));
        Assert.Equal([new PriseDetail(42, 4, false, 0), new PriseDetail(null, 3, false, null), new PriseDetail(null, 2, true, null)], prises);
    }

    [Fact]
    public void Sans_scan_les_boites_identifiees_ouvertes_sont_servies_la_plus_ancienne_d_abord()
    {
        var stock = new StockUnites(0, 0, 10, [new BoiteEntamee(9, 4), new BoiteEntamee(5, 6)]);
        var prises = RegleBoitesDetail.Repartir(8, C, stock);
        Assert.Equal([new PriseDetail(5, 6, false, 0), new PriseDetail(9, 2, false, 2)], prises);
    }

    [Fact]
    public void Ouvrir_une_boite_identifiee_non_scannee_est_refuse()
    {
        // Deux boîtes entières, toutes deux identifiées : aucune boîte sans identité à ouvrir
        var e = Assert.Throws<RegleMetierException>(() => RegleBoitesDetail.Repartir(5, C, new StockUnites(2, 2, 0, [])));
        Assert.Contains("scannez la boîte que vous ouvrez", e.Message);
    }

    [Fact]
    public void Plus_d_unites_que_le_lot_refuse_avec_le_disponible()
    {
        var e = Assert.Throws<RegleMetierException>(() => RegleBoitesDetail.Repartir(26, C, new StockUnites(1, 0, 5, [])));
        Assert.Contains("25 unité(s) disponible(s)", e.Message);
    }

    [Fact]
    public void Boite_scannee_mais_aucune_boite_entiere_comptee_refusee()
    {
        Assert.Throws<RegleMetierException>(() => RegleBoitesDetail.Repartir(1, C, new StockUnites(0, 1, 0, []), (42, true)));
    }

    [Fact]
    public void Boite_scannee_ni_en_stock_ni_ouverte_dans_le_lot_refusee()
    {
        Assert.Throws<RegleMetierException>(() => RegleBoitesDetail.Repartir(1, C, new StockUnites(1, 0, 0, []), (42, false)));
    }

    [Fact]
    public void Retirer_prend_les_unites_sans_identite_puis_les_boites_identifiees()
    {
        var prises = RegleBoitesDetail.Retirer(6, 10, [new BoiteEntamee(7, 6)]);   // 4 sans identité, 6 dans la boîte 7
        Assert.Equal([new PriseDetail(null, 4, false, null), new PriseDetail(7, 2, false, 4)], prises);
    }

    [Fact]
    public void Retirer_plus_que_les_unites_entamees_refuse() =>
        Assert.Throws<RegleMetierException>(() => RegleBoitesDetail.Retirer(11, 10, []));

    [Fact]
    public void Historique_de_la_boite_dit_vendues_restantes_et_epuisee()
    {
        Assert.Equal("3 unité(s) vendue(s) au détail, 17 restante(s) sur 20", RegleBoitesDetail.Historique(3, 17, 20));
        Assert.EndsWith(": boîte épuisée", RegleBoitesDetail.Historique(17, 0, 20));
    }

    [Theory]
    [InlineData(0, 0, DecisionEcart.Conforme)]
    [InlineData(0, -3, DecisionEcart.Ajuste)]      // 1 boîte équivalente, sous le seuil de 3
    [InlineData(1, -25, DecisionEcart.AValider)]   // 1 + 2 boîtes équivalentes : seuil atteint
    [InlineData(2, 0, DecisionEcart.Ajuste)]
    public void Decision_d_inventaire_compte_les_unites_en_boites_equivalentes(int ecart, int ecartUnites, DecisionEcart attendu) =>
        Assert.Equal(attendu, RegleInventaire.DeciderAvecUnites(ecart, ecartUnites, C, 10m, seuilBoites: 3, seuilMontant: 1000m));

    [Fact]
    public void Ecart_en_unites_sous_le_seuil_de_boites_mais_au_dessus_du_montant_attend_le_titulaire() =>
        Assert.Equal(DecisionEcart.AValider, RegleInventaire.DeciderAvecUnites(0, -5, C, 1500m, 3, 1000m));

    [Theory]
    [InlineData(-7, 100, 20, -35.00)]
    [InlineData(3, 99.99, 30, 10.00)]
    public void Valeur_d_un_ecart_en_unites_au_prix_d_achat_d_une_unite(int ecartUnites, decimal prix, int contenance, decimal attendu) =>
        Assert.Equal(attendu, RegleInventaire.ValeurUnites(ecartUnites, prix, contenance));

    [Fact]
    public void Contenance_figee_tant_que_le_produit_est_au_detail_ou_a_des_unites_ouvertes()
    {
        Assert.Equal("contenance", Assert.Throws<RegleMetierException>(() => RegleVenteDetail.VerifierChangementContenance("P", true, 0)).Champ);
        Assert.Contains("12 unité(s)", Assert.Throws<RegleMetierException>(() => RegleVenteDetail.VerifierChangementContenance("P", false, 12)).Message);
        RegleVenteDetail.VerifierChangementContenance("P", false, 0);
    }

    [Fact]
    public void Comptage_des_unites_hors_bornes_refuse()
    {
        Assert.Throws<RegleMetierException>(() => RegleInventaire.VerifierComptageUnites(-1));
        RegleInventaire.VerifierComptageUnites(0);
    }
}
