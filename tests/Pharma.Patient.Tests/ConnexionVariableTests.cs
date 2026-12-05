using Microsoft.Extensions.Configuration;

namespace Pharma.Patient.Tests;

/// <summary>Chaîne de connexion du service patient : PHARMA_QARIB_CONNEXION d'abord (comme PHARMA_CLOUD_CONNEXION), sinon ConnectionStrings:Patient.</summary>
public class ConnexionVariableTests
{
    private static IConfiguration Conf(params (string Cle, string Valeur)[] v) =>
        new ConfigurationBuilder().AddInMemoryCollection(v.Select(x => new KeyValuePair<string, string?>(x.Cle, x.Valeur))).Build();

    [Fact]
    public void La_variable_PHARMA_QARIB_CONNEXION_est_prioritaire() =>
        Assert.Equal("Host=a", ServeurPatient.ChaineConnexion(Conf(("PHARMA_QARIB_CONNEXION", "Host=a"), ("ConnectionStrings:Patient", "Host=b"))));

    [Fact]
    public void Sans_variable_la_chaine_standard_est_lue() =>
        Assert.Equal("Host=b", ServeurPatient.ChaineConnexion(Conf(("ConnectionStrings:Patient", "Host=b"))));

    [Fact]
    public void Sans_rien_aucune_chaine() => Assert.Null(ServeurPatient.ChaineConnexion(Conf()));
}
