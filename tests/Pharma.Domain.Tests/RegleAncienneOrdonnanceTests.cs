using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

/// <summary>Délivrance sur une ancienne ordonnance du patient (script 233, décisions du titulaire du 2026-12-09, A1 à A4).</summary>
public class RegleAncienneOrdonnanceTests
{
    private static readonly DateOnly Jour = new(2026, 12, 11);

    [Fact]
    public void Reglages_par_defaut_12_mois_sans_maximum_et_bornes()
    {
        Assert.Equal((12, (int?)null), (new ParametresAncienneOrdonnance().AgeMaxMois, new ParametresAncienneOrdonnance().DelivrancesMax));
        Assert.Equal(new ParametresAncienneOrdonnance(6, 3), RegleAncienneOrdonnance.Reglages(6, 3));
        Assert.Null(RegleAncienneOrdonnance.Reglages(24, null).DelivrancesMax);
        Assert.Equal("age_max", Assert.Throws<RegleMetierException>(() => RegleAncienneOrdonnance.Reglages(0, null)).Champ);
        Assert.Equal("age_max", Assert.Throws<RegleMetierException>(() => RegleAncienneOrdonnance.Reglages(25, null)).Champ);
        Assert.Equal("delivrances_max", Assert.Throws<RegleMetierException>(() => RegleAncienneOrdonnance.Reglages(12, 0)).Champ);
        Assert.Equal("delivrances_max", Assert.Throws<RegleMetierException>(() => RegleAncienneOrdonnance.Reglages(12, 51)).Champ);
    }

    [Theory]
    [InlineData("2025-12-11", 12, true)]    // exactement 12 mois : acceptée
    [InlineData("2025-12-10", 12, false)]   // un jour de plus : refusée (A1)
    [InlineData("2026-06-11", 6, true)]
    [InlineData("2026-06-10", 6, false)]
    [InlineData("2026-12-12", 12, false)]   // dans le futur : jamais
    public void Age_maximal_A1(string date, int mois, bool attendu) =>
        Assert.Equal(attendu, RegleAncienneOrdonnance.DansLAge(DateOnly.Parse(date), Jour, mois));

    [Fact]
    public void Maximum_de_delivrances_A2()
    {
        Assert.False(RegleAncienneOrdonnance.MaximumAtteint(100, null));   // vide : sans maximum
        Assert.False(RegleAncienneOrdonnance.MaximumAtteint(1, 2));
        Assert.True(RegleAncienneOrdonnance.MaximumAtteint(2, 2));
    }

    [Fact]
    public void Ordonnance_refusee_autre_patient_sans_medecin_ni_image_trop_ancienne_ou_maximum_atteint()
    {
        var p = new ParametresAncienneOrdonnance(12, 2);
        var d = Jour.AddMonths(-3);
        RegleAncienneOrdonnance.VerifierOrdonnance(true, true, d, Jour, p, 1);
        Assert.Equal("patient", Assert.Throws<RegleMetierException>(() => RegleAncienneOrdonnance.VerifierOrdonnance(false, true, d, Jour, p, 0)).Champ);
        Assert.Throws<RegleMetierException>(() => RegleAncienneOrdonnance.VerifierOrdonnance(true, false, d, Jour, p, 0));
        Assert.Contains("12 mois", Assert.Throws<RegleMetierException>(() =>
            RegleAncienneOrdonnance.VerifierOrdonnance(true, true, Jour.AddMonths(-13), Jour, p, 0)).Message);
        Assert.Contains("maximum 2", Assert.Throws<RegleMetierException>(() => RegleAncienneOrdonnance.VerifierOrdonnance(true, true, d, Jour, p, 2)).Message);
    }

    [Fact]
    public void Toujours_vente_libre_A4()
    {
        RegleAncienneOrdonnance.VerifierVenteLibre(false);
        Assert.Equal("tiers_payant", Assert.Throws<RegleMetierException>(() => RegleAncienneOrdonnance.VerifierVenteLibre(true)).Champ);
    }

    [Fact]
    public void Produit_liste_I_ou_II_jamais_psychotrope_ni_libre_ni_reste_ouvert()
    {
        var listeI = new Produit { Id = 1, NomCommercial = "Sintrom", PrixPublic = 280, Classe = ClasseReglementaire.ListeI };
        Assert.Null(RegleAncienneOrdonnance.RaisonNonDelivrable(listeI, resteOuvert: false));
        Assert.Contains("Délivrer le reste", RegleAncienneOrdonnance.RaisonNonDelivrable(listeI, resteOuvert: true));
        Assert.Contains("psychotrope", RegleAncienneOrdonnance.RaisonNonDelivrable(
            new Produit { Id = 2, NomCommercial = "Alprazolam", PrixPublic = 190, Classe = ClasseReglementaire.Psychotrope }, false));
        Assert.Contains("sans ordonnance", RegleAncienneOrdonnance.RaisonNonDelivrable(new Produit { Id = 3, NomCommercial = "Doliprane", PrixPublic = 100 }, false));
    }

    [Fact]
    public void Quantite_au_plus_celle_de_la_vente_d_origine()
    {
        RegleAncienneOrdonnance.VerifierQuantite("Sintrom", 2, 2);
        Assert.Throws<RegleMetierException>(() => RegleAncienneOrdonnance.VerifierQuantite("Sintrom", 3, 2));
        Assert.Throws<RegleMetierException>(() => RegleAncienneOrdonnance.VerifierQuantite("Sintrom", 0, 2));
    }
}
