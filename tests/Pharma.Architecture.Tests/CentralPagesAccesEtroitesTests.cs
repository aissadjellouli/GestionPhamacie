namespace Pharma.Architecture.Tests;

/// <summary>
/// Écrans du central : les pages d'accès (connexion, code, mot de passe) gardent leur carte étroite de 420 px. La règle générale
/// « .page { max-width: 1600px } », posée plus bas dans la feuille, l'emportait et étalait les champs sur toute la page (2026-12-15).
/// </summary>
public class CentralPagesAccesEtroitesTests
{
    private static string RacineDepot()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    [Fact]
    public void La_largeur_des_pages_d_acces_l_emporte_sur_la_largeur_generale()
    {
        var css = File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Cloud.Web", "wwwroot", "css", "app.css"));
        var generale = css.LastIndexOf(".page { max-width: 1600px; }", StringComparison.Ordinal);
        var acces = css.LastIndexOf(".page.connexion { max-width: 420px; }", StringComparison.Ordinal);
        Assert.True(generale > 0, "Largeur générale des pages introuvable.");
        Assert.True(acces > generale, "« .page.connexion { max-width: 420px; } » doit suivre la largeur générale (et la surpasser).");
    }

    [Fact]
    public void Le_nom_du_compte_garde_un_contraste_suffisant_sur_l_en_tete()
    {
        // Blanc sur voile blanc 12 % : 4,33 ; voile 6 % au repos : 4,87 ; voile sombre au survol : 6,86 (2026-12-15)
        var css = File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Cloud.Web", "wwwroot", "css", "app.css"));
        var general = css.LastIndexOf(".menu-compte > summary:hover, .menu-compte[open] > summary { background: rgba(255, 255, 255, 0.22); }", StringComparison.Ordinal);
        var repos = css.LastIndexOf(".entete .menu-compte > summary { background: rgba(255, 255, 255, 0.06); }", StringComparison.Ordinal);
        var survol = css.LastIndexOf(".entete .menu-compte > summary:hover, .entete .menu-compte[open] > summary { background: rgba(0, 0, 0, 0.14); }", StringComparison.Ordinal);
        Assert.True(general > 0 && repos > general && survol > repos);
    }

    [Theory]
    [InlineData("Connexion.razor")]
    [InlineData("Code.razor")]
    [InlineData("MotDePasse.razor")]
    public void Les_pages_d_acces_portent_la_classe_connexion(string fichier) =>
        Assert.Contains("<div class=\"page connexion\">",
            File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Cloud.Web", "Composants", "Pages", fichier)));
}
