using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

/// <summary>Vente en instance d'ordonnance (script 229, décisions du titulaire du 2026-12-09 : V1 à V4, Q1 à Q6).</summary>
public class RegleInstanceTests
{
    private static readonly DateOnly Jour = new(2026, 12, 9);

    private static Produit Med(ClasseReglementaire classe, decimal prix = 300m) =>
        new() { Id = 1, NomCommercial = "Produit", PrixPublic = prix, Classe = classe };

    [Fact]
    public void Seuls_les_medicaments_de_liste_I_ou_II_se_prennent_en_instance()
    {
        RegleInstance.VerifierProduit(Med(ClasseReglementaire.ListeI));
        RegleInstance.VerifierProduit(Med(ClasseReglementaire.ListeII));
        Assert.Equal("produit", Assert.Throws<RegleMetierException>(() => RegleInstance.VerifierProduit(Med(ClasseReglementaire.Libre))).Champ);
        var psy = Assert.Throws<RegleMetierException>(() => RegleInstance.VerifierProduit(Med(ClasseReglementaire.Psychotrope)));
        Assert.Contains("psychotrope", psy.Message);
        Assert.Throws<RegleMetierException>(() => RegleInstance.VerifierProduit(Med(ClasseReglementaire.ListeI, 0m)));
        Assert.Throws<RegleMetierException>(() => RegleInstance.VerifierProduit(new Produit
            { Id = 2, NomCommercial = "X", PrixPublic = 100m, Classe = ClasseReglementaire.ListeI, AVerifier = true }));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(31)]
    public void Le_delai_va_de_1_jour_a_la_duree_maximale(int jours) =>
        Assert.Equal("delai", Assert.Throws<RegleMetierException>(() => RegleInstance.DateLimite(Jour, jours, 30)).Champ);

    [Fact]
    public void Date_limite_jours_restants_et_delai_depasse()
    {
        var limite = RegleInstance.DateLimite(Jour, 7, 30);
        Assert.Equal(new DateOnly(2026, 12, 16), limite);
        Assert.Equal(7, RegleInstance.JoursRestants(limite, Jour));
        Assert.False(RegleInstance.Echue(limite, limite));            // le dernier jour n'est pas dépassé
        Assert.True(RegleInstance.Echue(limite, limite.AddDays(1)));
        Assert.Equal(-1, RegleInstance.JoursRestants(limite, limite.AddDays(1)));
    }

    [Fact]
    public void Limites_par_patient_controlees_a_chaque_prise()
    {
        var p = new ParametresInstance(InstancesMaxParPatient: 1, MontantMaxParPatient: 5000m);
        RegleInstance.VerifierLimites(p, 0, true, 0m, 5000m);
        RegleInstance.VerifierLimites(p, 1, false, 3000m, 2000m);   // ajout à l'instance ouverte
        Assert.Equal("instances_max", Assert.Throws<RegleMetierException>(() => RegleInstance.VerifierLimites(p, 1, true, 0m, 10m)).Champ);
        Assert.Equal("montant_max", Assert.Throws<RegleMetierException>(() => RegleInstance.VerifierLimites(p, 1, false, 4000m, 1000.01m)).Champ);
    }

    [Fact]
    public void Reglages_bornes()
    {
        Assert.Equal(new ParametresInstance(2, 7500.56m, 15, true), RegleInstance.Reglages(2, 7500.555m, 15, true));
        Assert.Throws<RegleMetierException>(() => RegleInstance.Reglages(0, 1000m, 15, false));
        Assert.Throws<RegleMetierException>(() => RegleInstance.Reglages(11, 1000m, 15, false));
        Assert.Throws<RegleMetierException>(() => RegleInstance.Reglages(1, 0m, 15, false));
        Assert.Throws<RegleMetierException>(() => RegleInstance.Reglages(1, 1000m, 91, false));
        Assert.Equal(new ParametresInstance(), RegleInstance.Reglages(1, 5000m, 30, false));   // défauts du script 229
    }

    [Fact]
    public void Prolonger_au_plus_la_duree_maximale_a_partir_d_aujourd_hui()
    {
        // Instance échue depuis 3 jours : la prolongation part d'aujourd'hui
        Assert.Equal(Jour.AddDays(10), RegleInstance.Prolonger(Jour.AddDays(-3), Jour, 10, 30));
        // Date limite future : la prolongation s'ajoute, sans dépasser 30 jours à partir d'aujourd'hui
        Assert.Equal(Jour.AddDays(30), RegleInstance.Prolonger(Jour.AddDays(20), Jour, 10, 30));
        Assert.Throws<RegleMetierException>(() => RegleInstance.Prolonger(Jour.AddDays(25), Jour, 10, 30));
        Assert.Throws<RegleMetierException>(() => RegleInstance.Prolonger(Jour, Jour, 0, 30));
    }

    [Fact]
    public void Motif_obligatoire_et_borne()
    {
        Assert.Equal("patient hospitalisé", RegleInstance.Motif("  patient hospitalisé ", "Perte"));
        Assert.Equal("motif", Assert.Throws<RegleMetierException>(() => RegleInstance.Motif(" ", "Perte")).Champ);
        Assert.Throws<RegleMetierException>(() => RegleInstance.Motif(new string('x', 301), "Perte"));
    }

    [Fact]
    public void Rendu_remis_en_stock_seulement_intact_et_non_perime()
    {
        Assert.True(RegleInstance.RemiseEnStockPossible(true, Jour, Jour));
        Assert.False(RegleInstance.RemiseEnStockPossible(true, Jour.AddDays(-1), Jour));
        Assert.False(RegleInstance.RemiseEnStockPossible(false, Jour.AddDays(100), Jour));
    }

    [Fact]
    public void Q2_boite_prise_avant_l_ordonnance_couverte_seulement_si_le_titulaire_le_permet()
    {
        Assert.False(RegleInstance.CouvrableEnTiersPayant(Jour, Jour.AddDays(1), false));
        Assert.True(RegleInstance.CouvrableEnTiersPayant(Jour, Jour.AddDays(1), true));
        Assert.True(RegleInstance.CouvrableEnTiersPayant(Jour, Jour, false));
    }

    [Fact]
    public void Reprise_chaque_ligne_en_entier_sur_son_lot()
    {
        var instance = new List<(long, long, int, string)> { (1, 10, 2, "A"), (2, 20, 1, "B") };
        Assert.Null(RegleInstance.EcartReprise(instance, [(1, 10, 1), (1, 10, 1), (2, 20, 1)]));   // ligne séparée couverte / libre
        Assert.Contains("absente", RegleInstance.EcartReprise(instance, [(1, 10, 2)]));
        Assert.Contains("lot", RegleInstance.EcartReprise(instance, [(1, 11, 2), (2, 20, 1)]));
        Assert.Contains("toutes", RegleInstance.EcartReprise(instance, [(1, 10, 1), (2, 20, 1)]));
        Assert.NotNull(RegleInstance.EcartReprise(instance, [(1, 10, 2), (2, 20, 1), (3, 30, 1)]));
    }
}
