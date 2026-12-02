using Pharma.Desktop.Services;

namespace Pharma.Application.Tests;

/// <summary>Version minimale du moteur web (WebView2 Runtime) vérifiée au démarrage du poste, et arguments du moteur (2026-12-02).</summary>
public class VersionWebViewTests
{
    [Fact]
    public void Version_minimale_est_celle_des_notes_du_SDK_embarque()
    {
        // Release SDK 1.0.3179.45, « for Runtime 135 » : compatibilité complète à partir de 135.0.3179.45
        Assert.Equal("135.0.3179.45", VersionWebView.Minimale);
    }

    [Theory]
    [InlineData("135.0.3179.45")]
    [InlineData("135.0.3179.46")]
    [InlineData("158.0.4370.45")]
    [InlineData("200.0.1.1")]
    [InlineData("158.0.4370.45 beta")]
    public void Version_egale_ou_plus_recente_est_conforme(string installee)
    {
        var c = VersionWebView.Controler(installee, VersionWebView.Comparer);
        Assert.Equal(EtatWebView.Conforme, c.Etat);
        Assert.Null(c.Message);
    }

    [Theory]
    [InlineData("135.0.3179.44")]
    [InlineData("134.0.9999.99")]
    [InlineData("86.0.616.0")]
    public void Version_plus_ancienne_est_trop_ancienne_avec_message_et_lien(string installee)
    {
        var c = VersionWebView.Controler(installee, VersionWebView.Comparer);
        Assert.Equal(EtatWebView.TropAncien, c.Etat);
        Assert.Equal(installee, c.Installee);
        Assert.Contains("Mettez à jour Microsoft Edge WebView2 Runtime", c.Message);
        Assert.Contains(VersionWebView.PageTelechargement, c.Message);
        Assert.Contains(installee, c.Message);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  ")]
    public void Moteur_absent_donne_un_message_avec_lien(string? installee)
    {
        var c = VersionWebView.Controler(installee, VersionWebView.Comparer);
        Assert.Equal(EtatWebView.Absent, c.Etat);
        Assert.Null(c.Installee);
        Assert.Contains("n’est pas installé", c.Message);
        Assert.Contains(VersionWebView.PageTelechargement, c.Message);
    }

    [Theory]
    [InlineData("abc")]
    [InlineData("135.0.3179")]
    [InlineData("135.x.3179.45")]
    public void Version_illisible_ne_bloque_pas_le_poste(string installee)
    {
        var c = VersionWebView.Controler(installee, VersionWebView.Comparer);
        Assert.Equal(EtatWebView.Illisible, c.Etat);
        Assert.Null(c.Message);
    }

    [Fact]
    public void Comparaison_injectee_est_celle_utilisee()
    {
        var appels = new List<(string, string)>();
        var c = VersionWebView.Controler("1.2.3.4", (a, b) => { appels.Add((a, b)); return 1; });
        Assert.Equal(EtatWebView.Conforme, c.Etat);
        Assert.Equal([("1.2.3.4", VersionWebView.Minimale)], appels);
    }

    [Fact]
    public void Comparer_ordonne_numeriquement_pas_en_texte()
    {
        Assert.True(VersionWebView.Comparer("135.0.3179.45", "135.0.3179.9") > 0);
        Assert.True(VersionWebView.Comparer("99.0.0.0", "135.0.0.0") < 0);
        Assert.Equal(0, VersionWebView.Comparer("135.0.3179.45", "135.0.3179.45"));
    }

    [Fact]
    public void Acceleration_active_ne_change_rien()
    {
        Assert.Null(ArgumentsMoteurWeb.Calculer(false, null, null));
        Assert.Equal("--lang=fr", ArgumentsMoteurWeb.Calculer(false, "--lang=fr", null));
    }

    [Fact]
    public void Acceleration_desactivee_ajoute_disable_gpu()
    {
        Assert.Equal("--disable-gpu", ArgumentsMoteurWeb.Calculer(true, null, null));
        Assert.Equal("--disable-gpu", ArgumentsMoteurWeb.Calculer(true, "  ", null));
    }

    [Fact]
    public void Arguments_existants_sont_gardes_et_completes_jamais_ecrases()
    {
        Assert.Equal("--lang=fr --disable-gpu", ArgumentsMoteurWeb.Calculer(true, "--lang=fr", null));
        // La variable d'environnement n'est pas touchée (WebView2 l'ajoute lui-même) ; ses autres options n'empêchent pas l'ajout
        Assert.Equal("--disable-gpu", ArgumentsMoteurWeb.Calculer(true, null, "--remote-debugging-port=9222"));
    }

    [Theory]
    [InlineData("--disable-gpu", null)]
    [InlineData(null, "--disable-gpu")]
    [InlineData("--lang=fr", "--remote-debugging-port=9222 --DISABLE-GPU")]
    public void Option_deja_posee_par_l_utilisateur_n_est_pas_repetee(string? dejaPoses, string? variable)
    {
        Assert.Equal(dejaPoses, ArgumentsMoteurWeb.Calculer(true, dejaPoses, variable));
    }

    [Fact]
    public void Reglage_graphique_est_par_poste_et_faux_par_defaut()
    {
        Assert.False(new ReglagesPoste.Valeurs().DesactiverAccelerationGraphique);
        var json = System.Text.Json.JsonSerializer.Serialize(new ReglagesPoste.Valeurs { DesactiverAccelerationGraphique = true });
        Assert.True(System.Text.Json.JsonSerializer.Deserialize<ReglagesPoste.Valeurs>(json)!.DesactiverAccelerationGraphique);
        // Un poste.json plus ancien, sans le champ : accélération active
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<ReglagesPoste.Valeurs>("{\"ImprimanteTickets\":\"T\"}")!.DesactiverAccelerationGraphique);
    }
}
