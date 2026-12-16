using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Domain.Stock;
using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

/// <summary>Vente au détail (script 256) : prix d'une unité, boîtes ouvertes, refus (non autorisé, psychotrope, tiers payant, stock).</summary>
public class VenteDetailTests
{
    private static readonly DateOnly Aujourdhui = new(2026, 12, 15);

    private static Produit Paracetamol(int? unitesDetail = 20) => new()
    {
        Id = 5, NomCommercial = "Paracétamol 500 mg", PrixPublic = 100m, Classe = ClasseReglementaire.Libre, UnitesDetail = unitesDetail
    };

    private static Lot LotDe(Produit p, int boites, int entamees = 0, int joursRestants = 200, bool bloque = false) => new()
    {
        Id = 50, ProduitId = p.Id, NumeroLot = "L50", QuantiteDisponible = boites, UnitesEntamees = entamees,
        DatePeremption = Aujourdhui.AddDays(joursRestants), Bloque = bloque
    };

    [Theory]
    [InlineData(100, 20, 5.00)]
    [InlineData(100, 30, 3.33)]
    [InlineData(250, 3, 83.33)]
    [InlineData(10.05, 2, 5.03)]   // demi-centime arrondi au-dessus
    public void Prix_d_une_unite_prix_de_la_boite_divise_par_la_contenance_arrondi_au_centime(decimal boite, int contenance, decimal attendu) =>
        Assert.Equal(attendu, RegleVenteDetail.PrixUnite(boite, contenance));

    [Fact]
    public void Unites_entamees_servies_avant_d_ouvrir_une_boite()
    {
        Assert.Equal(new OuvertureDetail(0, 4), RegleVenteDetail.Ouvrir(6, 3, 10, 20));
        Assert.Equal(new OuvertureDetail(0, 0), RegleVenteDetail.Ouvrir(10, 3, 10, 20));
        Assert.Equal(new OuvertureDetail(1, 15), RegleVenteDetail.Ouvrir(5, 3, 0, 20));
        Assert.Equal(new OuvertureDetail(2, 9), RegleVenteDetail.Ouvrir(25, 3, 4, 15));   // 4 entamées + 2 boîtes de 15 = 34, reste 9
    }

    [Fact]
    public void Ouverture_refusee_au_dela_des_unites_du_lot()
    {
        var e = Assert.Throws<RegleMetierException>(() => RegleVenteDetail.Ouvrir(61, 3, 0, 20));
        Assert.Contains("60 unité(s) disponible(s)", e.Message);
        Assert.Equal(RegleVenteDetail.ChampDetail, e.Champ);
        Assert.Throws<RegleMetierException>(() => RegleVenteDetail.Ouvrir(0, 3, 0, 20));
    }

    [Fact]
    public void Stock_lisible_en_boites_et_unites()
    {
        Assert.Equal("3 boîtes + 12 unités", RegleVenteDetail.Stock(3, 12));
        Assert.Equal("1 boîte + 1 unité", RegleVenteDetail.Stock(1, 1));
        Assert.Equal("5 unités", RegleVenteDetail.Stock(0, 5));
        Assert.Equal("2 boîtes", RegleVenteDetail.Stock(2, 0));
    }

    [Fact]
    public void Ligne_au_detail_quantite_en_unites_prix_et_shp_d_une_unite()
    {
        var p = new Produit { Id = 5, NomCommercial = "P", PrixPublic = 100m, Classe = ClasseReglementaire.ListeI, UnitesDetail = 20 };
        var v = new Vente();
        var l = v.AjouterUnites(p, LotDe(p, 2), 6, Aujourdhui);
        Assert.True(l.EstDetail);
        Assert.Equal((6, 20), (l.Quantite, l.UnitesParBoite));
        Assert.Equal(RegleVenteDetail.PrixUnite(PrixVente.Unitaire(p, LotDe(p, 2)), 20), l.PrixUnitaire);
        Assert.Equal(RegleVenteDetail.PrixUnite(p.ShpParBoite, 20), l.Shp);
        Assert.Equal(l.PrixUnitaire * 6, v.MontantTotal);
    }

    [Fact]
    public void Produit_non_autorise_refuse()
    {
        var p = Paracetamol(null);
        var e = Assert.Throws<RegleMetierException>(() => new Vente().AjouterUnites(p, LotDe(p, 2), 1, Aujourdhui));
        Assert.Contains("non autorisée", e.Message);
    }

    [Fact]
    public void Psychotrope_jamais_au_detail()
    {
        var p = new Produit { Id = 7, NomCommercial = "Alprazolam", PrixPublic = 190m, Classe = ClasseReglementaire.Psychotrope, UnitesDetail = 30 };
        var e = Assert.Throws<RegleMetierException>(() => new Vente().AjouterUnites(p, LotDe(p, 2), 1, Aujourdhui));
        Assert.Contains("psychotrope", e.Message);
    }

    [Fact]
    public void Tiers_payant_jamais_au_detail()
    {
        var p = Paracetamol();
        var v = new Vente { Type = TypeVente.TiersPayant, TauxTiersPayant = 80m, PatientId = 1, OrganismeId = 1 };
        var e = Assert.Throws<RegleMetierException>(() => v.AjouterUnites(p, LotDe(p, 2), 1, Aujourdhui));
        Assert.Contains("tiers payant", e.Message);
    }

    [Fact]
    public void Lot_sans_boite_entiere_mais_avec_unites_entamees_vendable_au_detail()
    {
        var p = Paracetamol();
        var lot = LotDe(p, 0, entamees: 7);
        var v = new Vente();
        v.AjouterUnites(p, lot, 7, Aujourdhui);
        Assert.Throws<RegleMetierException>(() => v.AjouterUnites(p, lot, 1, Aujourdhui));   // 8 > 7 unités
        Assert.Throws<RegleMetierException>(() => new Vente().AjouterProduit(p, lot, 1, Aujourdhui));   // aucune boîte entière
    }

    [Fact]
    public void Lot_perime_ou_bloque_refuse_au_detail()
    {
        var p = Paracetamol();
        Assert.Throws<RegleMetierException>(() => new Vente().AjouterUnites(p, LotDe(p, 2, joursRestants: 0), 1, Aujourdhui));
        Assert.Throws<RegleMetierException>(() => new Vente().AjouterUnites(p, LotDe(p, 2, bloque: true), 1, Aujourdhui));
    }

    [Fact]
    public void Boites_et_unites_du_meme_lot_ne_depassent_pas_son_stock()
    {
        var p = Paracetamol();
        var lot = LotDe(p, 2, entamees: 5);   // 2 boîtes de 20 + 5 unités
        var v = new Vente();
        v.AjouterProduit(p, lot, 1, Aujourdhui);   // reste 1 boîte + 5 unités = 25 unités
        v.AjouterUnites(p, lot, 25, Aujourdhui);
        Assert.Throws<RegleMetierException>(() => v.AjouterUnites(p, lot, 1, Aujourdhui));
        Assert.Throws<RegleMetierException>(() => v.AjouterProduit(p, lot, 1, Aujourdhui));   // la boîte restante sert déjà les unités
    }

    [Fact]
    public void Lot_servi_au_detail_boite_deja_ouverte_d_abord_puis_FEFO()
    {
        var p = Paracetamol();
        Lot L(long id, int boites, int entamees, int jours, bool bloque = false) => new()
        {
            Id = id, ProduitId = p.Id, NumeroLot = "L" + id, QuantiteDisponible = boites, UnitesEntamees = entamees,
            DatePeremption = Aujourdhui.AddDays(jours), Bloque = bloque
        };
        Assert.Equal(2, Lot.PourDetail([L(1, 3, 0, 30), L(2, 1, 4, 300)], Aujourdhui)!.Id);
        Assert.Equal(1, Lot.PourDetail([L(1, 3, 0, 30), L(2, 1, 0, 300)], Aujourdhui)!.Id);
        Assert.Equal(1, Lot.PourDetail([L(1, 3, 0, 30), L(2, 1, 4, 0), L(3, 0, 6, 100, bloque: true)], Aujourdhui)!.Id);   // périmé et bloqué écartés
        Assert.Null(Lot.PourDetail([L(1, 0, 0, 30)], Aujourdhui));
    }
}
