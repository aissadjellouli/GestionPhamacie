namespace Pharma.Architecture.Tests;

/// <summary>
/// Menu du haut du poste (décision du titulaire du 2026-12-15) : le nombre d'alertes du « Stock » reste affiché sur tous les écrans,
/// l'écran des alertes compris, comme le compteur des « Finances ». Auparavant, il disparaissait après un clic sur « Stock », qui
/// ouvre l'écran des alertes.
/// </summary>
public class CompteurStockMenuHautTests
{
    private static string MiseEnPage()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        var racine = dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
        return File.ReadAllText(Path.Combine(racine, "src", "Pharma.Desktop", "Composants", "Mise", "MiseEnPage.razor"));
    }

    [Fact]
    public void Le_compteur_du_stock_ne_depend_que_du_nombre_d_alertes()
    {
        var razor = MiseEnPage();
        Assert.Contains("@if (d.Id == \"stock\" && urgentes > 0)\n", razor.Replace("\r\n", "\n"));
        Assert.DoesNotContain("Chemin != \"\"", razor);
    }

    [Fact]
    public void Le_compteur_des_autres_domaines_reste_affiche_partout()
    {
        // Même règle que « Finances » : aucun test sur l'écran affiché pour le compteur d'attente
        var razor = MiseEnPage().Replace("\r\n", "\n");
        Assert.Contains("else if (Compteurs.Domaine(d.Id) is { } attente)\n", razor);
    }
}
