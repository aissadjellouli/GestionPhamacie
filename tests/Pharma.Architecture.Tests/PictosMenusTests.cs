using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Pictos des menus de gauche et menu réduit (demande du titulaire du 2026-12-08) : chaque écran des domaines, chaque thème et chaque écran
/// des Réglages a son picto dans le catalogue unique (Services/IconesMenu) ; chaque menu a le bouton « « » (réduire aux pictos) / « » » (rouvrir).
/// </summary>
public class PictosMenusTests
{
    private static string Lire(params string[] chemin) =>
        File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", .. chemin]));

    private static HashSet<string> Cles() =>
        Regex.Matches(Lire("Services", "IconesMenu.cs"), @"\[""(?<c>[^""]*)""\]\s*=").Select(m => m.Groups["c"].Value).ToHashSet();

    [Fact]
    public void Chaque_ecran_des_domaines_a_son_picto()
    {
        var cles = Cles();
        var ecrans = Regex.Matches(Lire("Services", "Domaines.cs"), @"new\(""[^""]+"", ""(?<l>[^""]*)"", \[")
            .Select(m => m.Groups["l"].Value).ToList();
        Assert.True(ecrans.Count > 20, "écrans des domaines non trouvés dans Services/Domaines.cs");
        var sans = ecrans.Where(l => !cles.Contains(l)).ToList();
        Assert.True(sans.Count == 0, $"Écrans sans picto (Services/IconesMenu.cs) : {string.Join(", ", sans)}");
    }

    [Fact]
    public void Chaque_theme_et_chaque_ecran_des_reglages_a_son_picto()
    {
        var cles = Cles();
        var nav = Lire("Composants", "Mise", "NavAdmin.razor");
        var themes = Regex.Matches(nav, @"^\s*\(""(?<t>[^""]+)"", ""[^""]*"", \[", RegexOptions.Multiline).Select(m => "theme:" + m.Groups["t"].Value).ToList();
        var ecrans = Regex.Matches(nav, @"new\(""[^""]+"", ""(?<l>admin/[^""]+)""").Select(m => m.Groups["l"].Value).ToList();
        Assert.True(themes.Count >= 9 && ecrans.Count >= 30, "thèmes ou écrans des Réglages non trouvés dans NavAdmin.razor");
        var sans = themes.Concat(ecrans).Where(c => !cles.Contains(c)).ToList();
        Assert.True(sans.Count == 0, $"Thèmes ou écrans des Réglages sans picto : {string.Join(", ", sans)}");
        Assert.Contains("<IconeMenu Cle=\"@($\"theme:{t.Theme}\")\" />", nav);
        Assert.Contains("<IconeMenu Cle=\"@r.Lien\" />", nav);
    }

    [Fact]
    public void Chaque_menu_a_la_poignee_ronde_reduire_et_rouvrir()
    {
        foreach (var (fichier, classe) in new[] { (Lire("Composants", "Mise", "NavDomaine.razor"), "reduire-menu"),
                                                  (Lire("Composants", "Mise", "NavAdmin.razor"), "reduire-menu"),
                                                  (Lire("Composants", "Caisse", "NavCaisse.razor"), "replier-menu") })
        {
            Assert.Contains($"class=\"{classe}\"", fichier);
            Assert.Matches(@"<svg class=""chevron-poignee"" viewBox=""0 0 24 24"" aria-hidden=""true""><path d=""@\((reduit|replie) \? ""M9 18l6-6-6-6"" : ""M15 18l-6-6 6-6""\)"" /></svg></button>", fichier);
            Assert.Contains("aria-label=\"@(", fichier);
        }
        // Poignée ronde sur le bord du menu (choix B du titulaire, 2026-12-15) : après les entrées dans le code, placée en haut par ancrage CSS
        var domaine = Lire("Composants", "Mise", "NavDomaine.razor");
        Assert.True(domaine.IndexOf("class=\"reduire-menu\"", StringComparison.Ordinal) > domaine.IndexOf("</CascadingValue>", StringComparison.Ordinal));
        var admin = Lire("Composants", "Mise", "NavAdmin.razor");
        Assert.True(admin.IndexOf("class=\"reduire-menu\"", StringComparison.Ordinal) > admin.IndexOf("@foreach (var r in courant.Ecrans)", StringComparison.Ordinal));
        var caisse = Lire("Composants", "Caisse", "NavCaisse.razor");
        Assert.True(caisse.IndexOf("class=\"replier-menu\"", StringComparison.Ordinal) > caisse.IndexOf("<AideEcran Cle=\"caisse\"", StringComparison.Ordinal));
        Assert.Contains(":is(.nav-laterale, .admin-nav) :is(.replier-menu, .reduire-menu) { position: fixed; position-anchor: --menu-vertical; z-index: 6;",
            File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", "wwwroot", "css", "app.css")));
        // Le choix est commun aux menus des domaines et des Réglages, retenu pour l'employé (EtatMenus)
        Assert.Contains("RepliMenu.Cle", Lire("Composants", "Mise", "NavDomaine.razor"));
        Assert.Contains("RepliMenu.Cle", Lire("Composants", "Mise", "NavAdmin.razor"));
        Assert.Contains("AvecRepli=\"false\"", Lire("Composants", "Caisse", "NavCaisse.razor"));
        var css = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", "wwwroot", "css", "app.css"));
        Assert.Contains(".page.admin:has(> .admin-nav.menu-reduit) { --largeur-menu: 64px;", css);
    }

    [Fact]
    public void Achats_et_accueil_ont_leurs_pictos_un_groupe_rouvre_le_menu_reduit()
    {
        var cles = Cles();
        foreach (var g in new[] { "Commandes", "Ruptures", "Réceptions", "Retours", "Autres" }) Assert.Contains($"achats:{g}", cles);
        Assert.Contains("Icone=\"@($\"achats:{g}\")\"", Lire("Composants", "Pages", "Achats.razor"));
        var accueil = Lire("Composants", "Pages", "Accueil.razor");
        foreach (var r in new[] { "jour", "ecarts", "non-envoyees" }) Assert.Contains($"<IconeMenu Cle=\"accueil:{r}\" />", accueil);
        Assert.Contains("Repli.Rouvrir();", Lire("Composants", "Mise", "GroupeMenu.razor"));
    }

    [Fact]
    public void Le_chevron_est_a_droite_apres_le_libelle()
    {
        // Demande du titulaire du 2026-12-08 : picto, libellé, puis chevron à droite (il signale toujours ce qui se déplie)
        Assert.Contains("<IconeMenu Cle=\"@Icone\" />@Titre@Complement<span class=\"chevron-menu", Lire("Composants", "Mise", "GroupeMenu.razor"));
        // Rubriques des écrans en onglets sous le titre (2026-12-08) : le menu de gauche n'a plus qu'un niveau, ses écrans sans chevron
        var nav = Lire("Composants", "Mise", "NavDomaine.razor");
        Assert.Contains("<OngletsDomaine.SectionOnglets", nav.Replace("SectionName=\"@", "<"));
        Assert.DoesNotContain("@if (e.AvecRubriques) {<span class=\"chevron-menu\"", nav);
        var css = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", "wwwroot", "css", "app.css"));
        Assert.Contains("> .chevron-menu { order: 9; margin: 0 6px 1px auto;", css);
    }
}
