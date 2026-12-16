using Pharma.Application.Tresorerie;

namespace Pharma.Application.Tests;

/// <summary>Alerte au titulaire après plusieurs chèques impayés d'un même patient : aucune donnée de patient (e-mail, SMS).</summary>
public class ChequesImpayesAlerteTests
{
    [Fact]
    public void L_alerte_donne_le_nombre_d_impayes_sans_nommer_le_patient()
    {
        var message = ChequesImpayes.MessageAlerte(2);
        Assert.Contains("2 chèques revenus impayés", message);
        Assert.Contains("un patient", message);
        Assert.Contains("Trésorerie › Chèques remis", message);
    }
}
