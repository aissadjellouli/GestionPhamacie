using Npgsql;
using Pharma.Cloud.Api;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Pool de connexions de l'API centrale (« go pool central », 2026-11-30) : borné par défaut, valeurs de la chaîne de connexion gardées,
/// paramètres refusés hors bornes ; saturation reconnue (pool épuisé, délai, connexions refusées par PostgreSQL), autres erreurs non.
/// </summary>
public class ConnexionsCentralesTests
{
    private const string Base = "Host=localhost;Port=5432;Database=pharmacie_cloud;Username=pharma_cloud_api;Password=secret";

    [Fact]
    public void Pool_borne_et_attente_posees_par_defaut()
    {
        var b = new NpgsqlConnectionStringBuilder(ConnexionsCentrales.Borner(Base, 40, 30));
        Assert.Equal((40, 30), (b.MaxPoolSize, b.Timeout));
        Assert.Equal(("localhost", "pharmacie_cloud", "secret"), (b.Host, b.Database, b.Password));
    }

    [Theory]
    [InlineData("Maximum Pool Size=12;Timeout=7")]
    [InlineData("maximum pool size = 12;timeout = 7")]
    [InlineData("maxpoolsize=12;TIMEOUT=7")]
    public void Valeurs_de_la_chaine_de_connexion_gardees(string reglage)
    {
        var b = new NpgsqlConnectionStringBuilder(ConnexionsCentrales.Borner(Base + ";" + reglage, 40, 30));
        Assert.Equal((12, 7), (b.MaxPoolSize, b.Timeout));
    }

    [Theory]
    [InlineData(0, 30)]
    [InlineData(40, 0)]
    public void Parametres_hors_bornes_refuses(int max, int attente) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => ConnexionsCentrales.Borner(Base, max, attente));

    [Fact]
    public void Saturation_reconnue_autres_erreurs_non()
    {
        Assert.True(ConnexionsCentrales.Sature(new NpgsqlException("The connection pool has been exhausted", new TimeoutException())));
        Assert.True(ConnexionsCentrales.Sature(new PostgresException("trop de connexions", "FATAL", "FATAL", "53300")));
        Assert.True(ConnexionsCentrales.Sature(new PostgresException("trop de connexions", "FATAL", "FATAL", "53400")));
        Assert.False(ConnexionsCentrales.Sature(new PostgresException("droit refusé", "ERROR", "ERROR", "42501")));
        Assert.False(ConnexionsCentrales.Sature(new NpgsqlException("autre")));
        Assert.False(ConnexionsCentrales.Sature(new InvalidOperationException("autre")));
    }
}
