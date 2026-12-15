using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Go du titulaire du 2026-12-15 : le style du poste de l'officine est la référence, reporté sur les écrans du central et sur Qarib.
/// Garde-fou contre la dérive : les jetons communs (couleurs de base, sélection en bronze, ambre, relief des entrées) ont les mêmes noms
/// et les mêmes valeurs dans les trois feuilles, en clair et en sombre ; coins de 8 px sur les boutons et les puces ; contour de focus
/// ambre (3 px, 1,5 px décalé de 1 px sur les champs) ; blocs repris du poste sans couleur écrite en dur (jetons et color-mix seulement).
/// </summary>
public class JetonsCommunsTroisFeuillesTests
{
    private static readonly string[] Jetons =
    [
        "--fond", "--surface", "--surface-2", "--texte", "--texte-2", "--texte-3", "--bordure", "--bordure-2", "--bordure-champ",
        "--accent", "--accent-fonce", "--accent-clair", "--accent-trait", "--accent-texte", "--ambre", "--focus", "--sur-accent", "--ombre-choisi", "--ombre-appui", "--urgent-vif", "--texte-inactif", "--alerte-fond", "--alerte-bord",
        "--bronze-selection", "--bronze-selection-bord", "--bronze-selection-entete", "--menu-entree", "--menu-entree-bord",
        "--urgent", "--urgent-fond", "--attention", "--attention-fond", "--info", "--info-fond", "--avert-fond", "--avert-bord",
    ];

    private static string Lire(params string[] chemin) =>
        File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), "src", .. chemin])).Replace("\r\n", "\n");

    private static string Poste => Lire("Pharma.Desktop", "wwwroot", "css", "app.css");
    private static string Central => Lire("Pharma.Cloud.Web", "wwwroot", "css", "app.css");
    private static string Qarib => Lire("Pharma.Vitrine", "wwwroot", "css", "qarib.css");

    /// <summary>Déclarations d'un bloc qui commence par <paramref name="entete"/> (commentaires retirés), jusqu'à l'accolade fermante.</summary>
    private static Dictionary<string, string> Bloc(string css, string entete)
    {
        var i = css.IndexOf(entete, StringComparison.Ordinal);
        Assert.True(i >= 0, $"bloc introuvable : {entete}");
        var debut = css.IndexOf('{', i) + 1;
        var fin = css.IndexOf('}', debut);
        var corps = Regex.Replace(css[debut..fin], @"/\*.*?\*/", "", RegexOptions.Singleline);
        var jetons = new Dictionary<string, string>();
        foreach (Match m in Regex.Matches(corps, @"(--[a-z0-9-]+)\s*:\s*([^;]+);"))
            jetons[m.Groups[1].Value] = Regex.Replace(m.Groups[2].Value.Trim(), @"\s+", " ").ToUpperInvariant();
        return jetons;
    }

    /// <summary>Valeurs du thème clair (premier bloc :root) et du thème sombre (bloc data-theme="sombre", à défaut la valeur claire).</summary>
    private static (Dictionary<string, string> Clair, Dictionary<string, string> Sombre) Themes(string css)
    {
        var clair = Bloc(css, "\n:root {");
        var sombre = new Dictionary<string, string>(clair);
        foreach (var (k, v) in Bloc(css, ":root[data-theme=\"sombre\"] {")) sombre[k] = v;
        return (clair, sombre);
    }

    [Fact]
    public void Jetons_communs_de_meme_nom_et_de_meme_valeur_dans_les_trois_feuilles_en_clair_et_en_sombre()
    {
        var feuilles = new[] { ("poste", Themes(Poste)), ("central", Themes(Central)), ("Qarib", Themes(Qarib)) };
        var ecarts = new List<string>();
        foreach (var jeton in Jetons)
        foreach (var (theme, choix) in new (string, Func<(Dictionary<string, string> Clair, Dictionary<string, string> Sombre), Dictionary<string, string>>)[]
                     { ("clair", t => t.Clair), ("sombre", t => t.Sombre) })
        {
            var valeurs = feuilles.Select(f => (f.Item1, Valeur: choix(f.Item2).GetValueOrDefault(jeton, "(absent)"))).ToList();
            if (valeurs.Select(v => v.Valeur).Distinct().Count() > 1 || valeurs.Any(v => v.Valeur == "(absent)"))
                ecarts.Add($"{jeton} ({theme}) : " + string.Join(", ", valeurs.Select(v => $"{v.Item1} = {v.Valeur}")));
        }
        Assert.True(ecarts.Count == 0, "Jetons qui divergent :\n" + string.Join("\n", ecarts));
    }

    [Fact]
    public void Valeurs_de_reference_de_la_selection_en_bronze_et_de_l_ambre()
    {
        foreach (var css in new[] { Poste, Central, Qarib })
        {
            var (clair, sombre) = Themes(css);
            Assert.Equal("#9C6327", clair["--bronze-selection"]);
            Assert.Equal("#B5762F", clair["--bronze-selection-bord"]);
            Assert.Equal("#E3A869", clair["--bronze-selection-entete"]);
            Assert.Equal("#E08A1E", clair["--ambre"]);
            Assert.Equal("#B86408", clair["--focus"]);
            Assert.Equal("VAR(--SURFACE)", clair["--menu-entree"]);
            foreach (var j in new[] { "--bronze-selection", "--bronze-selection-bord", "--bronze-selection-entete" }) Assert.Equal("#E3A869", sombre[j]);
            Assert.Equal("#F0A040", sombre["--ambre"]);
            Assert.Equal("#F0A040", sombre["--focus"]);
            Assert.Equal("VAR(--SURFACE-2)", sombre["--menu-entree"]);
        }
    }

    [Fact]
    public void Theme_automatique_du_poste_et_du_central_identique_au_theme_sombre_choisi()
    {
        // Le poste et le central suivent aussi le thème du système (prefers-color-scheme) ; Qarib pose toujours data-theme (theme-init.js)
        foreach (var css in new[] { Poste, Central })
        {
            var auto = Bloc(css, ":root:not([data-theme=\"clair\"]) {");
            var sombre = Bloc(css, ":root[data-theme=\"sombre\"] {");
            foreach (var jeton in Jetons.Where(sombre.ContainsKey)) Assert.Equal(sombre[jeton], auto.GetValueOrDefault(jeton));
        }
        Assert.Contains("setAttribute('data-theme', sombre ? 'sombre' : 'clair')", Lire("Pharma.Vitrine", "wwwroot", "js", "theme-init.js"));
    }

    [Fact]
    public void Coins_de_8_px_sur_les_boutons_et_les_puces_des_trois_feuilles()
    {
        Assert.Contains(".btn { height: 44px; padding: 0 16px; border-radius: 8px;", Poste);
        Assert.Contains(".puce { border-radius: 8px; }", Poste);
        Assert.Contains(".btn { height: 44px; padding: 0 16px; border-radius: 8px;", Central);
        Assert.Contains(":root .puce:not(:disabled) { box-sizing: border-box; height: 44px; border: 1px solid var(--accent); border-radius: 8px;", Central);
        Assert.Contains(".menu-compte > summary { height: 44px; min-height: 44px; padding-top: 0; padding-bottom: 0; border-radius: 8px; }", Central);
        Assert.Contains("min-height: 44px; padding: 4px 16px; border-radius: 8px;", Qarib);
        Assert.Contains(".puce { box-sizing: border-box; height: 44px; min-height: 44px; padding: 0 16px; border: 1px solid var(--accent); border-radius: 8px;", Qarib);
        Assert.Contains(".onglets a { flex: 1 1 auto; height: 44px; min-height: 44px; padding: 2px 4px 2px 7px; line-height: 1.15; font-size: 12px; border: 1px solid var(--accent); border-radius: 8px;", Qarib);
        // Plus aucune pilule sur un contrôle : les seuls coins ronds qui restent sont des pastilles d'information
        foreach (var (css, permis) in new[]
                 {
                     (Central, new[] { ".compteur", ".pastille", ":root input[type=\"checkbox\"].interrupteur" }),   // interrupteur glissant du poste
                     (Qarib, new[] { ".provisoire", ".statut", ".pat-rang", ".onglets a .pastille", ".pat-nouveau" }),
                 })
        foreach (var ligne in css.Split('\n').Where(l => l.Contains("border-radius: 999px")))
            Assert.True(permis.Any(p => ligne.StartsWith(p + " {", StringComparison.Ordinal)), $"pilule sur un contrôle : {ligne[..Math.Min(80, ligne.Length)]}");
    }

    [Fact]
    public void Relief_vert_au_repos_et_selection_en_bronze_au_central_et_dans_qarib()
    {
        foreach (var css in new[] { Central, Qarib })
        {
            Assert.Contains("--filet-repos: inset 4px 0 0 var(--accent), inset 0 -3px 0 var(--accent);", css);
            Assert.Contains("--filet-choisi: inset 4px 0 0 var(--bronze-selection-bord), inset 0 -3px 0 var(--bronze-selection-bord);", css);
            Assert.Contains("--contour-entete-choisi: inset 0 0 0 1px var(--bronze-selection-entete), inset 4px 0 0 var(--bronze-selection-entete), inset 0 -3px 0 var(--bronze-selection-entete);", css);
        }
        // Central : menu du haut (contour seul en bronze clair), menu latéral, onglets et rubriques en boutons
        var central = Central;
        Assert.Contains(".entete .nav :is(a.active, a[aria-current=\"page\"]):is(:hover, :focus-visible, :active) { background: none; color: var(--sur-accent); border-radius: 8px; box-shadow: var(--contour-entete-choisi); }", central);
        Assert.Contains("white-space: nowrap; overflow: hidden; text-overflow: ellipsis; border: 1px solid var(--accent); border-radius: 8px; background: var(--menu-entree);", central);
        Assert.Contains("background: var(--menu-entree); border-color: var(--bronze-selection);\n  color: var(--bronze-selection); font-weight: 600; box-shadow: var(--filet-choisi); }", central);
        Assert.Contains(":root .choix-action-compte > .btn[aria-current=\"page\"]:not(:disabled, .btn-danger),", central);
        // Qarib : onglets, puces et boutons secondaires en relief ; onglet et période affichés en bronze ; bouton principal plein inchangé
        var qarib = Qarib;
        Assert.Contains(".onglets a[aria-current=\"page\"]:is(:hover, :focus-visible, :active) { background: var(--menu-entree); border-color: var(--bronze-selection); color: var(--bronze-selection);", qarib);
        Assert.Contains(".puce[aria-current=\"true\"]:is(:hover, :focus-visible, :active) { background: var(--menu-entree); border-color: var(--bronze-selection); color: var(--bronze-selection);", qarib);
        // Boutons au rendu du poste (homogénéisation du 2026-12-15) : secondaire sur --surface, principal vert plein, pas de relief hors des groupes
        Assert.DoesNotContain(".btn:not(.btn-principal, .btn-langue, [disabled], [aria-disabled=\"true\"]) { border: 1px solid var(--accent)", qarib);
        foreach (var css in new[] { Poste, Central, Qarib }) Assert.Contains(".btn-principal { border: none; background: var(--accent); color: #FFFFFF; font-weight: 500; }", css);
        // Qarib garde sa mise en page mobile : pas de menu vertical du poste
        Assert.DoesNotContain("nav-laterale", qarib);
        Assert.DoesNotContain("admin-nav", qarib);
    }

    [Fact]
    public void Contour_de_focus_3_px_en_jeton_focus_et_2_px_decale_de_1_px_sur_les_champs_dans_les_trois_feuilles()
    {
        const string champs = ":is(input:not([type=\"checkbox\"], [type=\"radio\"], [type=\"button\"], [type=\"submit\"], [type=\"reset\"], [type=\"range\"], [type=\"color\"], [type=\"file\"], [type=\"image\"]), select, textarea):focus-visible";
        Assert.Contains(":focus-visible:not(.palette-recherche input) { outline: 3px solid var(--focus) !important; outline-offset: 2px; }", Poste);
        Assert.Contains("outline-width: 1.5px !important; outline-offset: 1px; }", Poste);
        Assert.Contains(":focus-visible { outline: 3px solid var(--focus) !important; outline-offset: 2px !important; }", Central);
        Assert.Contains(champs + " {\n  outline-width: 1.5px !important; outline-offset: 1px !important; }", Central);
        Assert.Contains(".entete :focus-visible:not(.menu-panneau *) { outline-color: var(--sur-accent) !important; }", Central);
        Assert.Contains(":focus-visible { outline: 3px solid var(--focus) !important; outline-offset: 2px; }", Qarib);
        Assert.Contains(champs + " {\n  outline-width: 1.5px !important; outline-offset: 1px; }", Qarib);
        Assert.Contains(".entete :focus-visible { outline-color: var(--sur-accent) !important; }", Qarib);
    }

    [Fact]
    public void Blocs_repris_du_poste_sans_couleur_ecrite_en_dur()
    {
        foreach (var (nom, css) in new[] { ("central", Central), ("Qarib", Qarib) })
        {
            var i = css.IndexOf("/* ==== Style du poste repris", StringComparison.Ordinal);
            Assert.True(i >= 0, nom);
            var blocs = Regex.Replace(css[i..], @"/\*.*?\*/", "", RegexOptions.Singleline);
            Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b", blocs);
            Assert.DoesNotContain("rgb(", blocs);
            Assert.DoesNotContain("rgba(", blocs);
            Assert.Contains("color-mix(in srgb, var(--sur-accent)", blocs);
        }
    }

    /// <summary>
    /// Homogénéisation du 2026-12-15 (« homogénéise le style partout dans les 3 logiciels ») : règles clés du poste, même valeur finale
    /// (dernière déclaration hors media, préfixe :root ignoré) dans les trois feuilles.
    /// </summary>
    [Theory]
    [InlineData("h1", "font-size", "26px")]
    [InlineData("h3", "font-size", "15px")]
    [InlineData(".sous-titre", "font-size", "14px")]
    [InlineData(".sous-titre", "color", "var(--texte-2)")]
    [InlineData(".detail", "font-size", "13px")]
    [InlineData(".detail", "color", "var(--texte-2)")]
    [InlineData(".detail", "line-height", "1.45")]
    [InlineData(".btn", "border-radius", "8px")]
    [InlineData(".btn", "font-size", "14px")]
    [InlineData(".btn", "background", "var(--surface)")]
    [InlineData(".btn", "color", "var(--texte-3)")]
    [InlineData(".btn-principal", "background", "var(--accent)")]
    [InlineData(".panneau", "border-radius", "12px")]
    [InlineData(".champ label", "font-size", "13px")]
    [InlineData(".champ label", "color", "var(--texte-2)")]
    public void Regles_cles_du_poste_identiques_dans_les_trois_feuilles(string selecteur, string propriete, string attendu)
    {
        Assert.Equal(attendu, Derniere(Poste, selecteur, propriete));
        Assert.Equal(attendu, Derniere(Central, selecteur, propriete));
        Assert.Equal(attendu, Derniere(Qarib, selecteur, propriete));
    }

    [Fact]
    public void Titres_de_panneau_a_17_px_hauteur_de_44_px_et_inactif_lisible_dans_les_trois_feuilles()
    {
        Assert.Equal("17px", Derniere(Poste, ".panneau h2", "font-size"));
        Assert.Equal("17px", Derniere(Central, ".panneau h2", "font-size"));
        Assert.Equal("17px", Derniere(Qarib, "h2", "font-size"));
        Assert.Equal("44px", Derniere(Poste, ".btn", "height"));
        Assert.Equal("44px", Derniere(Central, ".btn", "height"));
        Assert.Equal("44px", Derniere(Qarib, ".btn", "min-height"));   // mobile : le libellé peut passer à la ligne
        Assert.Equal("44px", Derniere(Poste, "select", "height"));
        Assert.Equal("44px", Derniere(Central, "select", "height"));
        Assert.Equal("44px", Derniere(Qarib, ".champ select", "height"));
        Assert.Equal("44px", Derniere(Qarib, ".demande-formulaire .champ input:not([type=\"checkbox\"]):not([type=\"radio\"]):not([type=\"file\"])", "height"));
        foreach (var (css, sel) in new[] { (Poste, ".btn:disabled"), (Central, ".btn:disabled"), (Qarib, ".btn[disabled]") })
        {
            Assert.Equal("1", Derniere(css, sel, "opacity"));
            Assert.Equal("1px dashed var(--bordure-champ)", Derniere(css, sel, "border"));
        }
        // Cases à cocher dessinées du poste, effet « relief + ombre » sans déplacement (boutons alignés)
        foreach (var css in new[] { Poste, Central, Qarib })
        {
            Assert.Equal("32px", Derniere(css, "input[type=\"checkbox\"]", "width"));
            Assert.Contains("--filet-plat: inset 2px 0 0 var(--accent), inset 0 -1px 0 var(--accent);", css);
            Assert.Contains("box-shadow: var(--filet-plat); color: color-mix(in srgb, var(--accent-texte) 85%, transparent); }", css);
        }
        foreach (var css in new[] { Central, Qarib })
        {
            var i = css.IndexOf("/* ==== Relief + ombre de la sélection", StringComparison.Ordinal);
            Assert.True(i >= 0);
            Assert.DoesNotContain("translate", css[i..]);
        }
    }

    /// <summary>
    /// Effet d'appui sur tous les boutons (titulaire, 2026-12-15 : « ça le fait reculer puis avancer en bronze, à faire sur tous les
    /// boutons ») : même règle dans les trois feuilles (enfoncé en :active, avance en bronze rejouée par la classe « appui-relache »),
    /// aucun déplacement ni changement de taille (boutons alignés), et le script qui rejoue l'animation dans chaque logiciel.
    /// </summary>
    [Fact]
    public void Effet_d_appui_sur_tous_les_boutons_des_trois_logiciels_sans_deplacement()
    {
        foreach (var (nom, css, script) in new[]
                 {
                     ("poste", Poste, Lire("Pharma.Desktop", "wwwroot", "js", "poste.js")),
                     ("central", Central, Lire("Pharma.Cloud.Web", "wwwroot", "js", "ecrans.js")),
                     ("Qarib", Qarib, Lire("Pharma.Vitrine", "wwwroot", "js", "theme-init.js")),
                 })
        {
            var i = css.IndexOf("/* ==== Effet d'appui sur tous les boutons", StringComparison.Ordinal);
            Assert.True(i >= 0, nom);
            // Ce bloc seulement, jusqu'au marqueur suivant (la poignée du menu, 2026-12-15, suit dans la feuille du poste)
            var j = css.IndexOf("/* ====", i + 10, StringComparison.Ordinal);
            var bloc = Regex.Replace(j < 0 ? css[i..] : css[i..j], @"/\*.*?\*/", "", RegexOptions.Singleline);
            Assert.Contains("@keyframes appui-bronze { 0%, 45% { box-shadow: inset 0 0 0 2px var(--bronze-selection-bord), var(--ombre-choisi); } }", bloc);
            Assert.Contains(":is(.btn, .puce", bloc);
            Assert.Contains(":not(:disabled, [aria-disabled=\"true\"]):active {", bloc);
            Assert.Contains("box-shadow: var(--ombre-appui) !important;", bloc);
            Assert.Contains("background-color: color-mix(in srgb, var(--menu-entree) 92%, black) !important; color: var(--accent-texte) !important;", bloc);
            Assert.Contains(":is(.btn-principal):not(:disabled, [aria-disabled=\"true\"]):active { background-color: color-mix(in srgb, var(--accent) 82%, black) !important; color: var(--sur-accent) !important; }", bloc);
            Assert.Contains(".appui-relache:not(:disabled, [aria-disabled=\"true\"]) { animation: appui-bronze 250ms ease-out; }", bloc);
            Assert.Contains("@media (prefers-reduced-motion: reduce) { .appui-relache { animation: none !important; } }", bloc);
            foreach (var interdit in new[] { "transform", "translate", "margin", "padding", "border-width", "height", "width", "outline" })
                Assert.DoesNotContain(interdit, bloc);
            Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b", bloc);
            Assert.DoesNotMatch(@"\brgba?\(", bloc);
            Assert.Contains("cible.classList.add(\"appui-relache\");", script);
            Assert.Contains("document.addEventListener(\"pointerup\", rejouer, true);", script);
            Assert.Contains("if (e.key === \"Enter\" || e.key === \" \") rejouer(e);", script);
            Assert.Contains("e.animationName.indexOf(\"appui-bronze\") === 0", script);
        }
    }

    /// <summary>Valeur de la dernière déclaration d'une propriété pour un sélecteur (règles hors @media ; préfixe « :root » ignoré).</summary>
    private static string? Derniere(string css, string selecteur, string propriete)
    {
        var texte = Regex.Replace(css, @"/\*.*?\*/", "", RegexOptions.Singleline);
        texte = Regex.Replace(texte, @"@media[^{]*\{(?:[^{}]*\{[^{}]*\})*[^{}]*\}", "");
        string? valeur = null;
        foreach (Match regle in Regex.Matches(texte, @"([^{}]+)\{([^{}]*)\}"))
        {
            var selecteurs = Regex.Split(regle.Groups[1].Value, @",(?![^()]*\))").Select(s => Regex.Replace(s.Trim(), @"\s+", " ")).Select(s => s.StartsWith(":root ", StringComparison.Ordinal) ? s[6..] : s);
            if (!selecteurs.Contains(selecteur)) continue;
            foreach (var declaration in regle.Groups[2].Value.Split(';'))
            {
                var k = declaration.IndexOf(':');
                if (k > 0 && declaration[..k].Trim() == propriete) valeur = declaration[(k + 1)..].Trim();
            }
        }
        return valeur;
    }
}