using Pharma.Cloud.Api.Reglages;

namespace Pharma.Cloud.Tests;

/// <summary>Revue de code n° 105 : la console des réglages mutualisés date au jour d'Algérie, quel que soit le fuseau du serveur central.</summary>
public class JourAlgerReglagesTests
{
    [Fact]
    public void Revue_105_23h30_UTC_est_deja_le_lendemain_a_Alger()
    {
        Assert.Equal(new DateOnly(2026, 12, 5), AdministrationReglages.JourAlger(new DateTime(2026, 12, 4, 23, 30, 0, DateTimeKind.Utc)));
        Assert.Equal(new DateOnly(2026, 12, 4), AdministrationReglages.JourAlger(new DateTime(2026, 12, 4, 22, 59, 0, DateTimeKind.Utc)));
    }
}
