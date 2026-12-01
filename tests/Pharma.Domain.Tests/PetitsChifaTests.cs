using Pharma.Domain.Catalogue;
using Pharma.Domain.Stock;
using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

/// <summary>
/// Lot A « petits Chifa » (go du titulaire du 2026-12-01) : nombre de vignettes à coller (boîtes des lignes remboursées) et pastille
/// « +75 ans » calculée depuis la date de naissance. Exemples fabriqués.
/// </summary>
public class PetitsChifaTests
{
    private static readonly DateOnly Aujourdhui = new(2026, 12, 1);

    [Fact]
    public void Vignettes_somme_des_boites_des_seules_lignes_produit_a_part_organisme()
    {
        var n = VignettesVente.Nombre([
            (3, 469.44m, false),   // 3 boîtes remboursées
            (2, 0m, false),        // produit non pris en charge : aucune vignette
            (1, 150m, true),       // prestation remboursable : sans boîte, aucune vignette
            (1, 0.01m, false)      // 1 boîte remboursée, même pour un centime
        ]);
        Assert.Equal(4, n);
        Assert.Equal(0, VignettesVente.Nombre([]));
    }

    [Theory]
    [InlineData("CNAS", true)]
    [InlineData("CASNOS", true)]
    [InlineData("MDN", false)]
    [InlineData(null, false)]
    public void Vignettes_seulement_pour_une_vente_CNAS_ou_CASNOS(string? organisme, bool attendu) =>
        Assert.Equal(attendu, VignettesVente.Concerne(organisme));

    [Fact]
    public void Vente_en_tiers_payant_compte_les_boites_remboursables_pas_la_parapharmacie_ni_la_prestation()
    {
        var rembourse = new Produit { Id = 1, NomCommercial = "Remboursé fictif", PrixPublic = 300, Remboursable = true, TarifReference = 300 };
        var para = new Produit { Id = 2, NomCommercial = "Parapharmacie fictive", PrixPublic = 500, Remboursable = false };
        var lot1 = new Lot { Id = 11, ProduitId = 1, NumeroLot = "L1", DatePeremption = Aujourdhui.AddYears(1), QuantiteDisponible = 10 };
        var lot2 = new Lot { Id = 12, ProduitId = 2, NumeroLot = "L2", DatePeremption = Aujourdhui.AddYears(1), QuantiteDisponible = 10 };
        var v = new Vente { Type = TypeVente.TiersPayant, OrganismeId = 1, TauxTiersPayant = 80, PatientId = 1 };
        v.AjouterProduit(rembourse, lot1, 3, Aujourdhui);
        v.AjouterProduit(para, lot2, 2, Aujourdhui);
        v.AjouterPrestation(new TypePrestation(5, "INJ", "Injection", 200, 0, true, Remboursable: true, TarifReference: 200), 1);
        Assert.Equal(3, v.NombreVignettes);
    }

    [Fact]
    public void Vente_libre_aucune_vignette()
    {
        var p = new Produit { Id = 1, NomCommercial = "Remboursé fictif", PrixPublic = 300, Remboursable = true, TarifReference = 300 };
        var v = new Vente { Type = TypeVente.Libre };
        v.AjouterProduit(p, new Lot { Id = 11, ProduitId = 1, NumeroLot = "L1", DatePeremption = Aujourdhui.AddYears(1), QuantiteDisponible = 10 }, 2, Aujourdhui);
        Assert.Equal(0, v.NombreVignettes);
    }

    [Theory]
    [InlineData("1951-12-01", true)]    // 75 ans aujourd'hui
    [InlineData("1951-12-02", false)]   // 75 ans demain : 74 ans
    [InlineData("1930-06-15", true)]
    [InlineData("2000-01-01", false)]
    public void Plus_de_75_ans_a_partir_de_75_ans_revolus(string naissance, bool attendu) =>
        Assert.Equal(attendu, PastillesPatient.PlusDe75Ans(DateOnly.Parse(naissance), Aujourdhui));

    [Fact]
    public void Age_sans_date_ou_date_future_inconnu_et_pas_de_pastille()
    {
        Assert.Null(PastillesPatient.Age(null, Aujourdhui));
        Assert.Null(PastillesPatient.Age(Aujourdhui.AddDays(1), Aujourdhui));
        Assert.False(PastillesPatient.PlusDe75Ans(null, Aujourdhui));
    }

    [Fact]
    public void Ne_un_29_fevrier_anniversaire_le_1er_mars_les_annees_non_bissextiles()
    {
        var naissance = new DateOnly(1952, 2, 29);
        Assert.Equal(74, PastillesPatient.Age(naissance, new DateOnly(2027, 2, 28)));
        Assert.Equal(75, PastillesPatient.Age(naissance, new DateOnly(2027, 3, 1)));
        Assert.Equal(76, PastillesPatient.Age(naissance, new DateOnly(2028, 2, 29)));
    }
}
