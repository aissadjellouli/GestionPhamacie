using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Stock;

namespace Pharma.Application.Tests;

/// <summary>
/// Vente au détail, suite (script 257) : unités des boîtes ouvertes comptées à l'inventaire (écart en unités, seuils en boîtes
/// équivalentes, refus tant qu'elles ne sont pas comptées) et sorties pour périmé ou cassé.
/// </summary>
public class VenteDetailSuiteTests
{
    private static InventairesEnMemoire AvecUnites(int? compteUnites, int? theoriqueUnites, int entamees = 0, int compte = 30)
    {
        var depot = new InventairesEnMemoire();
        var ligne = InventairesEnMemoire.Ligne(1, 101, "Paracétamol", compte: compte, theorique: 30, prix: 200)
            with { CompteUnites = compteUnites, TheoriqueUnites = theoriqueUnites, UnitesEntamees = entamees, Contenance = 20 };
        depot.Detail = depot.Detail with { Lignes = [ligne] };
        return depot;
    }

    [Fact]
    public async Task Terminer_refuse_tant_que_les_unites_d_une_boite_ouverte_ne_sont_pas_comptees()
    {
        var depot = AvecUnites(compteUnites: null, theoriqueUnites: null, entamees: 12);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => new TerminerInventaire(depot, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, 2));
        Assert.Equal(RegleInventaire.ChampUnites, e.Champ);
        Assert.Contains("comptez aussi ses unités", e.Message);
        Assert.Null(depot.Decisions);
    }

    [Fact]
    public async Task Ecart_en_unites_sous_les_seuils_corrige_tout_de_suite_et_valorise_au_prix_d_une_unite()
    {
        var depot = AvecUnites(compteUnites: 9, theoriqueUnites: 12, entamees: 12);
        var bilan = await new TerminerInventaire(depot, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, 2);
        var d = Assert.Single(depot.Decisions!);
        Assert.Equal((0, -3, -30.00m, DecisionEcart.Ajuste), (d.Ecart, d.EcartUnites, d.ValeurEcartUnites, d.Decision));   // 200 DA ÷ 20 × 3
        Assert.Equal((9, 12), (d.CompteUnites!.Value, d.TheoriqueUnites!.Value));
        Assert.Equal((-3, -30.00m), (bilan.UnitesEcart, bilan.ValeurEcart));
        Assert.Equal(-3, depot.JournalClôture!.Details!["unites_ecart"]);
    }

    [Fact]
    public async Task Ecart_en_unites_au_seuil_de_boites_equivalentes_attend_le_titulaire()
    {
        // 2 boîtes en moins + 21 unités (2 boîtes équivalentes) : 4 boîtes, seuil de 3 atteint
        var depot = AvecUnites(compteUnites: 0, theoriqueUnites: 21, entamees: 21, compte: 28);
        await new TerminerInventaire(depot, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, 2);
        Assert.Equal(DecisionEcart.AValider, Assert.Single(depot.Decisions!).Decision);
    }

    [Fact]
    public async Task Lot_sans_boite_ouverte_inchange_aucune_unite_exigee()
    {
        var depot = AvecUnites(compteUnites: null, theoriqueUnites: null, entamees: 0);
        await new TerminerInventaire(depot, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, 2);
        var d = Assert.Single(depot.Decisions!);
        Assert.Equal((0, 0m, DecisionEcart.Conforme), (d.EcartUnites, d.ValeurEcartUnites, d.Decision));
        Assert.Null(d.CompteUnites);
    }

    [Fact]
    public async Task Compter_les_unites_enregistre_et_refuse_un_lot_sans_boite_ouverte_ni_detail()
    {
        var depot = AvecUnites(null, null, entamees: 12);
        await new CompterUnitesLot(depot, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, 1, 11, 2);
        Assert.Equal((1L, 11), Assert.Single(depot.ComptagesUnites));

        var sans = new InventairesEnMemoire();   // lignes sans boîte ouverte ni contenance
        await Assert.ThrowsAsync<RegleMetierException>(() => new CompterUnitesLot(sans, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, 1, 3, 2));
        await Assert.ThrowsAsync<RegleMetierException>(() => new CompterUnitesLot(depot, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, 1, -1, 2));
        await Assert.ThrowsAsync<DroitRefuseException>(() => new CompterUnitesLot(depot, new DroitsFactices("stock.consulter")).ExecuterAsync(5, 1, 3, 2));
    }

    [Fact]
    public async Task Compter_les_unites_exige_une_boite_ouverte_et_n_ecrase_jamais_un_comptage()
    {
        // Relecture du 2026-12-16 : produit à contenance connue mais lot sans boîte ouverte : refusé (point 8)
        var sansBoite = AvecUnites(null, null, entamees: 0);
        await Assert.ThrowsAsync<RegleMetierException>(() => new CompterUnitesLot(sansBoite, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, 1, 3, 2));

        // Comptage déjà saisi (inventaire à plusieurs) : refusé, puis effacé (null) pour être refait (point 13)
        var deja = AvecUnites(7, null, entamees: 12);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => new CompterUnitesLot(deja, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, 1, 9, 2));
        Assert.Contains("déjà comptées (7)", e.Message);
        await new CompterUnitesLot(deja, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, 1, null, 2);
        Assert.Equal((1L, -1), Assert.Single(deja.ComptagesUnites));
    }

    [Fact]
    public async Task Pendant_le_comptage_les_unites_theoriques_sont_cachees()
    {
        var depot = AvecUnites(compteUnites: null, theoriqueUnites: 12, entamees: 12);
        var l = Assert.Single((await new ObtenirInventaire(depot).ExecuterAsync(5))!.Lignes);
        Assert.Null(l.TheoriqueUnites);
        Assert.True(l.UnitesACompter);
    }

    // ----- Sortie des unités entamées (périmé ou cassé) -----

    private static SortiesEnMemoire SortiesAvecUnites(int boites, int entamees) => new()
    {
        Lot = new LotEnStock(9, 1, "Paracétamol", "PA1", new DateOnly(2020, 1, 1), boites, false, false, 0, entamees)
    };

    [Fact]
    public async Task Unites_perimees_sorties_seules_ou_avec_des_boites()
    {
        var sorties = SortiesAvecUnites(boites: 0, entamees: 13);
        await new DeclarerSortieStock(sorties, new DroitsFactices("stock.declarer_perime")).ExecuterAsync(9, 0, "perime", null, 2, unites: 13);
        Assert.Equal((0, 13), (sorties.Ecrite!.Quantite, sorties.Ecrite.Unites));
        Assert.Equal(13, sorties.Ecrite.Journal!(0).Details!["unites"]);

        var avecBoites = SortiesAvecUnites(boites: 2, entamees: 5);
        await new DeclarerSortieStock(avecBoites, new DroitsFactices("stock.declarer_perime")).ExecuterAsync(9, 2, "perime", null, 2, unites: 5);
        Assert.Equal((2, 5), (avecBoites.Ecrite!.Quantite, avecBoites.Ecrite.Unites));
    }

    [Theory]
    [InlineData(0, 14, "perime", "unites_sortie")]        // plus que les unités entamées
    [InlineData(0, 3, "echantillon", "unites_sortie")]    // jamais en don
    [InlineData(0, 0, "perime", "quantite_sortie")]       // rien à sortir
    public async Task Sortie_d_unites_refusee(int boites, int unites, string motif, string champ)
    {
        var sorties = SortiesAvecUnites(boites: 2, entamees: 13);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() =>
            new DeclarerSortieStock(sorties, new DroitsFactices("stock.declarer_perime", "stock.donner")).ExecuterAsync(9, boites, motif, "Dr X", 2, unites: unites));
        Assert.Equal(champ, e.Champ);
        Assert.Null(sorties.Ecrite);
    }
}
