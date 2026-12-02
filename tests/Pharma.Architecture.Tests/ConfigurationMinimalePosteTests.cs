namespace Pharma.Architecture.Tests;

/// <summary>Configuration minimale du poste (2026-12-02) : version de WebView2 contrôlée au démarrage, réglage graphique par poste, page de documentation.</summary>
public class ConfigurationMinimalePosteTests
{
    private static string Racine()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx"))) dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([Racine(), .. chemin]));

    [Fact]
    public void Paquet_du_navigateur_integre_inchange_sinon_relire_la_version_minimale()
    {
        // La version minimale (VersionWebView.Minimale = 135.0.3179.45) vient du SDK WebView2 1.0.3179.45 tiré par ce paquet :
        // un changement de version impose de relire les notes de version du nouveau SDK et la page configuration-minimale-poste.md
        Assert.Contains("\"Microsoft.AspNetCore.Components.WebView.Wpf\" Version=\"10.0.20\"", Lire("Directory.Packages.props"));
    }

    [Fact]
    public void Demarrage_controle_la_version_avant_de_creer_l_affichage()
    {
        var app = Lire("src", "Pharma.Desktop", "App.xaml.cs");
        Assert.Contains("GetAvailableBrowserVersionString", app);
        Assert.Contains("CompareBrowserVersions", app);
        Assert.True(app.IndexOf("ControlerMoteurWeb()", StringComparison.Ordinal) < app.IndexOf("AddWpfBlazorWebView", StringComparison.Ordinal));
    }

    [Fact]
    public void Reglage_graphique_applique_au_moteur_sans_ecraser_la_variable_d_environnement()
    {
        Assert.Contains("BlazorWebViewInitializing=\"SurWebViewInitialisation\"", Lire("src", "Pharma.Desktop", "MainWindow.xaml"));
        var fenetre = Lire("src", "Pharma.Desktop", "MainWindow.xaml.cs");
        Assert.Contains("nouvelle.BlazorWebViewInitializing += SurWebViewInitialisation;", fenetre);   // aussi quand le contrôle est recréé
        Assert.DoesNotContain("SetEnvironmentVariable", fenetre);
        Assert.DoesNotContain("SetEnvironmentVariable", Lire("src", "Pharma.Desktop", "App.xaml.cs"));
    }

    [Fact]
    public void Reglage_graphique_est_dans_les_reglages_du_poste_sous_le_droit_des_parametres()
    {
        Assert.Contains("DesactiverAccelerationGraphique", Lire("src", "Pharma.Desktop", "Services", "ReglagesPoste.cs"));
        var page = Lire("src", "Pharma.Desktop", "Composants", "Pages", "AdminImprimantes.razor");
        Assert.Contains("DesactiverAccelerationGraphique = v.DesactiverAccelerationGraphique", page);
        Assert.Contains("prochain démarrage", page);
        Assert.Contains("(\"affichage\", \"Affichage du poste\")", Lire("src", "Pharma.Desktop", "Composants", "Mise", "NavAdmin.razor"));
    }

    [Fact]
    public void Page_de_configuration_minimale_reliee_aux_manuels_et_aux_deux_solutions()
    {
        var page = Lire("docs", "configuration-minimale-poste.md");
        Assert.Contains("135.0.3179.45", page);
        Assert.Contains("1366", page);
        Assert.Contains("Désactiver l’accélération graphique", page);
        Assert.Contains("configuration-minimale-poste.md", Lire("docs", "mise-en-production.md"));
        Assert.Contains("configuration-minimale-poste.md", Lire("docs", "manuel-mep.md"));
        Assert.Contains("docs/configuration-minimale-poste.md", Lire("PharmaOfficine.slnx"));
        Assert.Contains(@"docs\configuration-minimale-poste.md", Lire("PharmaOfficine.sln"));
    }
}
