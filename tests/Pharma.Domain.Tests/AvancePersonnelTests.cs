using Pharma.Domain.Commun;
using Pharma.Domain.Personnel;

namespace Pharma.Domain.Tests;

/// <summary>Paie et avances du personnel (script 262) : plafond, retenue automatique, report au mois suivant.</summary>
public class AvancePersonnelTests
{
    [Fact]
    public void Plafond_du_membre_l_emporte_sur_le_pourcentage_general()
    {
        Assert.Equal(5000m, RegleAvancePersonnel.Plafond(30000, 5000, 50));
        Assert.Equal(15000m, RegleAvancePersonnel.Plafond(30000, null, 50));
        Assert.Equal(9999.33m, RegleAvancePersonnel.Plafond(30001, null, 33.33m));   // arrondi au centime
        Assert.Null(RegleAvancePersonnel.Plafond(30000, null, null));
    }

    [Fact]
    public void Avance_refusee_au_dela_du_plafond_du_mois_avec_le_reste_permis()
    {
        RegleAvancePersonnel.VerifierPlafond(4000, 1000, 5000);
        RegleAvancePersonnel.VerifierPlafond(100_000, 1000, null);
        var e = Assert.Throws<RegleMetierException>(() => RegleAvancePersonnel.VerifierPlafond(4000, 1500, 5000));
        Assert.Equal("montant", e.Champ);
        Assert.Contains("1 000,00", e.Message.Replace(' ', ' ').Replace(' ', ' '));
    }

    [Fact]
    public void Toutes_les_avances_non_retenues_sont_retenues_au_plus_le_salaire()
    {
        var c = RegleAvancePersonnel.Calculer(30000, 8000);
        Assert.Equal(new VersementCalcule(30000, 8000, 22000, 0), c);
        var depasse = RegleAvancePersonnel.Calculer(30000, 42000);
        Assert.Equal(new VersementCalcule(30000, 30000, 0, 12000), depasse);
        Assert.Equal(new VersementCalcule(30000, 0, 30000, 0), RegleAvancePersonnel.Calculer(30000, 0));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    [InlineData(10.005)]
    public void Montant_d_avance_positif_au_centime(decimal montant) =>
        Assert.Equal("montant", Assert.Throws<RegleMetierException>(() => RegleAvancePersonnel.VerifierMontant(montant)).Champ);

    [Fact]
    public void Source_tiroir_ou_tresorerie_seulement()
    {
        Assert.Equal("tiroir", RegleAvancePersonnel.Source(" Tiroir "));
        Assert.Equal("tresorerie", RegleAvancePersonnel.Source("tresorerie"));
        Assert.Equal("source", Assert.Throws<RegleMetierException>(() => RegleAvancePersonnel.Source("banque")).Champ);
        Assert.Equal("source", Assert.Throws<RegleMetierException>(() => RegleAvancePersonnel.Source(null)).Champ);
    }

    [Fact]
    public void Pourcentage_general_de_1_a_100_ou_vide()
    {
        Assert.Null(RegleAvancePersonnel.VerifierPourcentage(null));
        Assert.Equal(40m, RegleAvancePersonnel.VerifierPourcentage(40));
        Assert.Throws<RegleMetierException>(() => RegleAvancePersonnel.VerifierPourcentage(0));
        Assert.Throws<RegleMetierException>(() => RegleAvancePersonnel.VerifierPourcentage(101));
        Assert.Throws<RegleMetierException>(() => RegleAvancePersonnel.VerifierSalaire(-1));
    }

    [Fact]
    public void Mois_est_le_premier_jour() => Assert.Equal(new DateOnly(2026, 12, 1), RegleAvancePersonnel.Mois(new DateOnly(2026, 12, 17)));
}

/// <summary>Paiement d'un service ponctuel (script 263) et refus d'avance sans salaire (décisions du titulaire du 2026-12-17).</summary>
public class ServicePonctuelTests
{
    [Fact]
    public void Pas_d_avance_sans_salaire()
    {
        RegleAvancePersonnel.VerifierSalairePourAvance(1);
        var e = Assert.Throws<RegleMetierException>(() => RegleAvancePersonnel.VerifierSalairePourAvance(0));
        Assert.Equal("montant", e.Champ);
        Assert.Contains("Paiement d’un service", e.Message);
    }

    [Fact]
    public void Service_connu_seulement()
    {
        Assert.Equal("menage", RegleServicePonctuel.Service(" Menage "));
        Assert.Equal("service", Assert.Throws<RegleMetierException>(() => RegleServicePonctuel.Service("jardinage")).Champ);
        Assert.Equal("service", Assert.Throws<RegleMetierException>(() => RegleServicePonctuel.Service(null)).Champ);
        Assert.Equal("Serrurerie", RegleServicePonctuel.Libelle("serrurerie"));
    }

    [Fact]
    public void Personne_payee_obligatoire_et_autre_service_precise()
    {
        Assert.Equal("Personne fictive", RegleServicePonctuel.Beneficiaire("  Personne fictive "));
        Assert.Equal("beneficiaire", Assert.Throws<RegleMetierException>(() => RegleServicePonctuel.Beneficiaire(" ")).Champ);
        Assert.Equal("beneficiaire", Assert.Throws<RegleMetierException>(() => RegleServicePonctuel.Beneficiaire(new string('x', 121))).Champ);
        Assert.Null(RegleServicePonctuel.Precision("menage", " "));
        Assert.Equal("precision", Assert.Throws<RegleMetierException>(() => RegleServicePonctuel.Precision("autre", null)).Champ);
        Assert.Equal("Vitre", RegleServicePonctuel.Precision("autre", " Vitre "));
    }
}
