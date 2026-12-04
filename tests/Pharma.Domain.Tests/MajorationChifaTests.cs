using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Domain.Stock;
using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

/// <summary>
/// Majoration et FAE Chifa (décision du titulaire du 2026-12-01, script 203). Exemples FABRIQUÉS qui reproduisent les règles vérifiées
/// sur les factures de l'étude (jamais de vraies factures) ; mêmes valeurs que database/migration/officine/tests/203_chifa_majoration_fae_nomenclature_cnas_tests.sql.
/// </summary>
public class MajorationChifaTests
{
    private static LigneMajorationChifa L(decimal part, bool local = false, bool exclu = false, bool auDessus = false) => new(part, local, exclu, auDessus);

    [Fact]
    public void Vingt_pour_cent_sur_la_part_organisme_des_seules_lignes_locales_arrondie_ligne_par_ligne()
    {
        // A local 1 000,00 ; B importé 2 000,00 ; C local à 80 % : 333,33 -> 200,00 + 66,67 (et non arrondi(0,2 × 1 333,33) = 266,67 aussi ici)
        var m = RegleMajorationChifa.Calculer([L(1000, local: true), L(2000), L(333.33m, local: true)], dixDemandee: false);
        Assert.Equal(RegleMajorationChifa.CodeLocal20, m.Code);
        Assert.Equal(266.67m, m.Montant);
        Assert.Equal(20m, m.Taux);
        Assert.True(m.ParLigne);
        Assert.Equal([true, false, true], m.DansBase);
        Assert.Null(m.Message);
    }

    [Fact]
    public void L_arrondi_ligne_par_ligne_differe_de_l_arrondi_du_total()
    {
        // 0,2 × 0,03 = 0,006 -> 0,01 par ligne, trois lignes : 0,03 ; sur le total : 0,2 × 0,09 = 0,018 -> 0,02
        var lignes = new[] { L(0.03m, true), L(0.03m, true), L(0.03m, true) };
        Assert.Equal(0.03m, RegleMajorationChifa.Montant20(lignes));
    }

    [Fact]
    public void Dix_pour_cent_de_toute_la_part_organisme_hors_bandelettes_arrondie_au_pair_sur_le_total()
    {
        // 600,00 + 400,05 = 1 000,05 -> 100,005 -> 100,00 (au pair) ; bandelette 50,00 exclue
        var lignes = new[] { L(600), L(400.05m), L(50, exclu: true) };
        Assert.True(RegleMajorationChifa.DixPossible(lignes));
        Assert.Equal(100.00m, RegleMajorationChifa.Montant10(lignes));
        var m = RegleMajorationChifa.Calculer(lignes, dixDemandee: true);
        Assert.Equal(RegleMajorationChifa.CodeDix, m.Code);
        Assert.Equal(100.00m, m.Montant);
        Assert.False(m.ParLigne);
        Assert.Equal([true, true, false], m.DansBase);
        Assert.Equal(100.02m, RegleMajorationChifa.Montant10([L(1000.15m)]));   // 100,015 -> 100,02 (au pair)
    }

    [Fact]
    public void Dix_pour_cent_impossible_si_une_ligne_remboursee_est_au_dessus_du_tarif_de_reference()
    {
        var lignes = new[] { L(600), L(400, auDessus: true) };
        Assert.False(RegleMajorationChifa.DixPossible(lignes));
        Assert.Null(RegleMajorationChifa.Calculer(lignes, false).Montant10);
        var e = Assert.Throws<RegleMetierException>(() => RegleMajorationChifa.Calculer(lignes, dixDemandee: true));
        Assert.Contains("au-dessus du tarif de référence", e.Message);
        // Ligne non remboursée (part 0) vendue au-dessus : sans effet
        Assert.True(RegleMajorationChifa.DixPossible([L(600), L(0, auDessus: true)]));
    }

    [Fact]
    public void Une_seule_majoration_la_plus_elevee_retenue_avec_un_message()
    {
        // 20 % : 0,2 × 100 = 20 ; 10 % : 0,1 × 1 100 = 110 -> 10 % retenue
        var dix = RegleMajorationChifa.Calculer([L(100, local: true), L(1000)], dixDemandee: true);
        Assert.Equal(RegleMajorationChifa.CodeDix, dix.Code);
        Assert.Equal(110m, dix.Montant);
        Assert.Equal(20m, dix.Montant20);
        Assert.Contains("Majoration 10 % retenue", dix.Message);
        // 20 % : 0,2 × 1 000 = 200 ; 10 % : 0,1 × 1 100 = 110 -> 20 % retenue malgré la demande
        var vingt = RegleMajorationChifa.Calculer([L(1000, local: true), L(100)], dixDemandee: true);
        Assert.Equal(RegleMajorationChifa.CodeLocal20, vingt.Code);
        Assert.Equal(200m, vingt.Montant);
        Assert.Contains("20 % produit local retenue", vingt.Message);
        // Sans demande, la 10 % reste proposée (montant connu) mais la 20 % s'applique d'office
        var auto = RegleMajorationChifa.Calculer([L(100, local: true), L(1000)], dixDemandee: false);
        Assert.Equal(RegleMajorationChifa.CodeLocal20, auto.Code);
        Assert.Equal(110m, auto.Montant10);
    }

    [Fact]
    public void Aucune_majoration_sans_produit_local_ni_demande()
    {
        var m = RegleMajorationChifa.Calculer([L(500), L(300)], dixDemandee: false);
        Assert.Equal(RegleMajorationChifa.CodeAucune, m.Code);
        Assert.Equal(0m, m.Montant);
        Assert.Null(m.Taux);
        Assert.Equal(80m, m.Montant10);
    }

    [Fact]
    public void Retour_partiel_la_majoration_est_rejouee_sur_les_boites_restantes()
    {
        // 20 % : A 2 boîtes part 1 000, 1 rendue -> 500 -> 100,00 ; C 333,33 -> 66,67 ; B hors base
        Assert.Equal(166.67m, RegleMajorationChifa.Restante(20, true, [(1000m, 2, 1, true), (2000m, 1, 0, false), (333.33m, 1, 0, true)]));
        // 10 % : D 2 boîtes part 600, 1 rendue -> 300 ; E 400,05 -> 700,05 -> 70,005 -> 70,00
        Assert.Equal(70.00m, RegleMajorationChifa.Restante(10, false, [(600m, 2, 1, true), (400.05m, 1, 0, true)]));
        // Tout rendu : 0
        Assert.Equal(0m, RegleMajorationChifa.Restante(20, true, [(1000m, 2, 2, true)]));
    }

    [Theory]
    [InlineData(true, 100, 5, 5)]
    [InlineData(true, 0, 5, 0)]       // l'organisme ne paie rien : pas de facture Chifa
    [InlineData(false, 100, 5, 0)]    // hors CNAS / CASNOS (MDN : non confirmé)
    [InlineData(true, 100, 7.5, 7.5)] // réglable
    public void FAE_par_facture(bool chifa, decimal part, decimal parametre, decimal attendu) =>
        Assert.Equal(attendu, RegleFaeChifa.Montant(chifa, part, parametre));

    [Theory]
    [InlineData(-1)]
    [InlineData(1000.01)]
    [InlineData(5.001)]
    public void FAE_hors_bornes_refuse(decimal montant) =>
        Assert.Throws<RegleMetierException>(() => RegleFaeChifa.Verifier(montant));

    [Fact]
    public void Majoration_aucune_avec_un_montant_refusee_sans_montant_gardee()
    {
        var aujourdhui = new DateOnly(2026, 12, 1);
        Assert.Throws<RegleMetierException>(() => RegleInfosChifa.Verifier(new InfosChifa(null, null, null, RegleMajorationChifa.CodeAucune, 10), aujourdhui));
        Assert.Equal(RegleMajorationChifa.CodeAucune,
            RegleInfosChifa.Verifier(new InfosChifa(null, null, null, RegleMajorationChifa.CodeAucune, 0), aujourdhui).MajorationCode);
        Assert.Null(RegleInfosChifa.Verifier(new InfosChifa(null, null, null, "garde", 0), aujourdhui).MajorationCode);
    }

    [Fact]
    public void Vente_en_tiers_payant_majoration_et_FAE_sans_toucher_la_part_du_patient()
    {
        var aujourdhui = new DateOnly(2026, 12, 1);
        var local = new Produit { Id = 1, NomCommercial = "Produit local fictif", PrixPublic = 500, Remboursable = true, TarifReference = 500 };
        var importe = new Produit { Id = 2, NomCommercial = "Produit importé fictif", PrixPublic = 2200, Remboursable = true, TarifReference = 2000 };
        var lot1 = new Lot { Id = 11, ProduitId = 1, NumeroLot = "L1", DatePeremption = aujourdhui.AddYears(1), QuantiteDisponible = 10 };
        var lot2 = new Lot { Id = 12, ProduitId = 2, NumeroLot = "L2", DatePeremption = aujourdhui.AddYears(1), QuantiteDisponible = 10 };
        var v = new Vente { Type = TypeVente.TiersPayant, OrganismeId = 1, TauxTiersPayant = 100, PatientId = 1 };
        v.AjouterProduit(local, lot1, 2, aujourdhui);
        v.AjouterProduit(importe, lot2, 1, aujourdhui);
        var patient = v.PartPatient;
        v.AppliquerMajorationChifa([(true, false), (false, false)], dixDemandee: false, fae: 5);
        Assert.Equal(200m, v.MajorationChifa!.Montant);   // 20 % de 1 000
        Assert.Null(v.MajorationChifa.Montant10);         // importé vendu 2 200 au-dessus du tarif 2 000 : 10 % impossible
        Assert.Equal(5m, v.FaeChifa);
        Assert.Equal(patient, v.PartPatient);
        Assert.True(v.Lignes[0].DansMajorationChifa);
        Assert.False(v.Lignes[1].DansMajorationChifa);
        Assert.Throws<RegleMetierException>(() => v.AppliquerMajorationChifa([(true, false), (false, false)], dixDemandee: true, fae: 5));
    }
}
