using Pharma.Domain.Catalogue;
using Pharma.Domain.Stock;
using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

/// <summary>Retrait Tracodex Qarib : prix annoncé au patient appliqué comme réduction automatique de la ligne (2026-12-05).</summary>
public class PrixAnnonceQaribTests
{
    private static readonly DateOnly Aujourdhui = new(2026, 11, 8);
    private static readonly Produit Creme = new() { Id = 11, NomCommercial = "Crème", PrixPublic = 1000m, EstMedicament = false };
    private static readonly Lot LotCreme = new() { Id = 110, ProduitId = 11, NumeroLot = "L", QuantiteDisponible = 10, DatePeremption = Aujourdhui.AddDays(200) };

    private static Vente VenteDe(int quantite = 1)
    {
        var v = new Vente { Type = TypeVente.Libre };
        v.AjouterProduit(Creme, LotCreme, quantite, Aujourdhui);
        return v;
    }

    [Fact]
    public void Le_patient_paie_le_prix_annonce_plus_le_shp_jamais_reduit()
    {
        // Décision du titulaire du 2026-12-05 : le prix annoncé au patient est SHP INCLUS (le serveur ajoute le SHP au prix saisi au jugement)
        var med = new Produit { Id = 12, NomCommercial = "Bacro", PrixPublic = 340m, EstMedicament = true, Classe = ClasseReglementaire.ListeI };
        var lot = new Lot { Id = 120, ProduitId = 12, NumeroLot = "B", QuantiteDisponible = 5, DatePeremption = Aujourdhui.AddDays(400) };
        var shp = med.ShpParBoite;
        Assert.True(shp > 0);

        var egal = new Vente { Type = TypeVente.Libre };
        egal.AjouterProduit(med, lot, 1, Aujourdhui);
        var r = egal.AppliquerPrixAnnonces(new Dictionary<long, (decimal, int)> { [12] = (340m + shp, 1) });
        Assert.Equal(340m + shp, egal.MontantTotal);                       // annoncé = prix de la caisse (SHP inclus) : rien à réduire
        Assert.Equal(PrixAnnonceStatut.CaisseInferieure, r[0].Statut);

        var plusBas = new Vente { Type = TypeVente.Libre };
        plusBas.AjouterProduit(med, lot, 2, Aujourdhui);
        r = plusBas.AppliquerPrixAnnonces(new Dictionary<long, (decimal, int)> { [12] = (300m + shp, 2) });
        Assert.Equal(2 * (300m + shp), plusBas.MontantTotal);             // prix annoncé (SHP inclus) par boîte
        Assert.Equal(PrixAnnonceStatut.Applique, r[0].Statut);
    }

    [Fact]
    public void Le_prix_annonce_plus_bas_devient_une_reduction_automatique_exacte()
    {
        var v = VenteDe();
        v.AppliquerPrixAnnonces(new Dictionary<long, (decimal, int)> { [11] = (733.33m, 1) });
        Assert.Equal(266.67m, v.Lignes[0].ReductionAuto);
        Assert.Equal(0m, v.Lignes[0].ReductionManuelle);
        Assert.Equal(733.33m, v.MontantTotal);
    }

    [Fact]
    public void La_remise_automatique_du_jour_plus_favorable_l_emporte_sans_se_cumuler()
    {
        var v = VenteDe();
        v.AppliquerRemisesAutomatiques(new Dictionary<long, decimal> { [11] = 30 });
        v.AppliquerPrixAnnonces(new Dictionary<long, (decimal, int)> { [11] = (800m, 1) });
        Assert.Equal(300m, v.Lignes[0].ReductionAuto);
        Assert.Equal(700m, v.MontantTotal);
    }

    [Fact]
    public void Le_prix_annonce_plus_favorable_que_la_remise_automatique_l_emporte()
    {
        var v = VenteDe();
        v.AppliquerRemisesAutomatiques(new Dictionary<long, decimal> { [11] = 10 });
        v.AppliquerPrixAnnonces(new Dictionary<long, (decimal, int)> { [11] = (800m, 1) });
        Assert.Equal(200m, v.Lignes[0].ReductionAuto);
        Assert.Equal(800m, v.MontantTotal);
    }

    [Fact]
    public void La_remise_du_vendeur_ne_s_ajoute_pas_sans_la_case_additionner_et_ne_depasse_jamais_le_prix()
    {
        var v = VenteDe();
        v.AppliquerPrixAnnonces(new Dictionary<long, (decimal, int)> { [11] = (800m, 1) });
        v.AppliquerRemise(10);
        Assert.Equal(0m, v.Lignes[0].ReductionManuelle);
        v.AppliquerRemise(100, additionner: true);
        Assert.Equal(800m, v.Lignes[0].ReductionManuelle);
        Assert.Equal(0m, v.MontantTotal);
    }

    [Fact]
    public void Un_recalcul_ne_change_rien()
    {
        var v = VenteDe(2);
        v.AppliquerPrixAnnonces(new Dictionary<long, (decimal, int)> { [11] = (900m, 1) });
        var avant = v.MontantTotal;
        v.RecalculerTotaux();
        Assert.Equal((1900m, 100m), (avant, v.Lignes[0].ReductionAuto));
        Assert.Equal(avant, v.MontantTotal);
    }
}
