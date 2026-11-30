using Pharma.Application.Notifications;

namespace Pharma.Application.Tests;

/// <summary>
/// Revue : le décorateur des alertes selon l'offre est le seul IAlertesTitulaire injecté ; une méthode de l'interface qu'il ne redéfinit pas
/// prend l'implémentation par défaut (rien n'est envoyé, sans trace). Il doit donc redéfinir chaque membre.
/// </summary>
public class AlertesSelonOffreTests
{
    [Fact]
    public void Le_decorateur_redefinit_chaque_membre_de_l_interface()
    {
        var carte = typeof(AlertesTitulaireSelonOffre).GetInterfaceMap(typeof(IAlertesTitulaire));
        var manquantes = carte.TargetMethods.Where(m => m.DeclaringType != typeof(AlertesTitulaireSelonOffre)).Select(m => m.Name).ToList();
        Assert.True(manquantes.Count == 0, "Méthodes non relayées par AlertesTitulaireSelonOffre : " + string.Join(", ", manquantes));
    }
}
