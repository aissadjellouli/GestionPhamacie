namespace Pharma.Architecture.Tests;

/// <summary>
/// Demandes et décisions du titulaire du 2026-12-14 (lot de la zone produit) : sous-menus de 2e niveau en relief, accueil des Réglages
/// sans défilement, menu du haut espacé, hauteur commune de 44 px (menus compris), contours gauche et bas gras (vert au repos, bronze
/// à la sélection), sélection = texte bronze sur le fond du repos, filet de la zone active à la caisse. Règles communes dans app.css,
/// jetons existants seulement.
/// </summary>
public class MenusReliefSelectionHauteurTests
{
    private static string Css => File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", "wwwroot", "css", "app.css")).Replace("\r\n", "\n");

    private static string Bloc(string css, string debut)
    {
        var i = css.IndexOf(debut, StringComparison.Ordinal);
        Assert.True(i >= 0, debut);
        var j = css.IndexOf("/* ====", i + debut.Length, StringComparison.Ordinal);
        return j < 0 ? css[i..] : css[i..j];
    }

    private static string Regles(string bloc) => bloc[(bloc.IndexOf("*/", StringComparison.Ordinal) + 2)..];

    private static readonly string[] Debuts =
    [
        "/* ==== Sous-menu de 2e niveau en relief",
        "/* ==== Accueil des Réglages (/admin) sans défilement",
        "/* ==== Hauteur commune et contours gras des menus et boutons en relief",
        "/* ==== Sélectionné : contours gauche et bas en bronze gras",
        "/* ==== Sélectionné : seul le texte passe en bronze",
        "/* ==== Filet de la zone active à la caisse",
        "/* ==== Menu du haut : domaine ouvert = contour seul en bronze",
        "/* ==== Bouton « Réglages » de l'en-tête au style des domaines",
    ];

    [Fact]
    public void Menu_du_haut_et_reglages_selectionnes_par_le_contour_bronze_seul_texte_blanc_fond_inchange()
    {
        var css = Css;
        var domaine = Regles(Bloc(css, Debuts[6]));
        Assert.Contains("background: none; color: var(--sur-accent);", domaine);
        Assert.Contains("box-shadow: inset 0 0 0 1px var(--bronze-selection-entete), inset 4px 0 0 var(--bronze-selection-entete), inset 0 -3px 0 var(--bronze-selection-entete); }", domaine);
        Assert.DoesNotContain("--bronze-clair-entete", css);
        Assert.DoesNotContain("color-mix", domaine);
        Assert.DoesNotContain("--ambre", domaine);
        var reglages = Regles(Bloc(css, Debuts[7]));
        Assert.Contains(".entete .nav-icone.avec-libelle { flex-direction: row;", reglages);
        Assert.Contains("box-shadow: var(--filet-entete);", reglages);
        Assert.Contains("background: none; color: var(--sur-accent);", reglages);
        // Tous les boutons de l'en-tête à 44 px
        Assert.Contains(".entete-interieur :is(.nav a, .nav .nav-bouton, .bouton-retour, .bouton-recherche, .outils-utilisateur :is(a, button)):not(.menu-panneau *) { box-sizing: border-box; height: 44px; }", css);
    }

    [Fact]
    public void Sous_menu_en_relief_sans_bande_de_fond()
    {
        var bloc = Regles(Bloc(Css, Debuts[0]));
        Assert.Contains(".puces-ecran { background: transparent; gap: 8px;", bloc);
        Assert.Contains(".puces-ecran a[href] { background: var(--menu-entree); border: 1px solid var(--accent); border-radius: 8px;", bloc);
        Assert.Contains(".puces-ecran a[href]:not(.active):is(:hover, :focus-visible) { background: var(--accent-clair);", bloc);
        // Les bleus qui ont un sens restent : information et bandeaux
        Assert.Contains(".info { background: var(--info-fond); color: var(--info); }", Css);
        Assert.DoesNotContain("--bandeau-fond", bloc);
        Assert.DoesNotContain("--info-fond", bloc);
    }

    [Fact]
    public void Accueil_des_reglages_en_quatre_colonnes_sans_texte_retire()
    {
        var bloc = Regles(Bloc(Css, Debuts[1]));
        Assert.Contains(".cartes-reglages { grid-template-columns: repeat(4, minmax(0, 1fr)); }", bloc);
        Assert.Contains(".carte-reglage-texte { display: contents; }", bloc);
        Assert.DoesNotContain("display: none", bloc);
        Assert.DoesNotContain("font-size: 12", bloc);
        Assert.Contains(".entete .nav { gap: 8px; }", bloc);
    }

    [Fact]
    public void Hauteur_commune_de_44_px_menus_compris_et_contours_gras_au_repos()
    {
        var bloc = Regles(Bloc(Css, Debuts[2]));
        Assert.Contains("--filet-repos: inset 4px 0 0 var(--accent), inset 0 -3px 0 var(--accent);", bloc);
        Assert.Contains("box-sizing: border-box; height: 44px; min-height: 44px; border-width: 1px; border-style: solid; white-space: nowrap; box-shadow: var(--filet-repos); }", bloc);
        foreach (var s in new[] { ":is(.admin-nav, .nav-laterale) :is(a:not(.nav-resume), button.groupe-menu-titre),", ".onglets-ecran a[href],", ".puces-ecran a[href],",
                     ".entete-scan .actions-attente > .btn:not(:disabled),", ".bouton-recherche," })
            Assert.Contains(s, bloc);
        // En-tête : boutons à 44 px, marges ramenées à 12 px (l'en-tête ne grandit pas), contours en blanc translucide
        Assert.Contains(".entete-interieur { padding-top: 12px; padding-bottom: 12px; }", bloc);
        Assert.Contains(".entete .nav :is(a, .nav-bouton) { box-shadow: var(--filet-entete); }", bloc);
        // Aucun déplacement au survol ni au clic, aucun fond changé au clic
        Assert.Contains("box-shadow: var(--filet-repos); transform: none; }", bloc);
        Assert.DoesNotContain("translateY", bloc);
        Assert.DoesNotContain("--menu-actif", bloc);
    }

    [Fact]
    public void Selection_aux_contours_bronze_gras_et_texte_bronze_sur_le_fond_du_repos()
    {
        var css = Css;
        var contours = Regles(Bloc(css, Debuts[3]));
        Assert.Contains(":root { --filet-choisi: inset 4px 0 0 var(--bronze-selection-bord), inset 0 -3px 0 var(--bronze-selection-bord); }", contours);
        Assert.Contains("box-shadow: inset 0 0 0 1px var(--ambre), inset 4px 0 0 var(--ambre), inset 0 -3px 0 var(--ambre); }", contours);
        Assert.DoesNotContain("padding", contours);
        Assert.DoesNotContain("border-left:", contours);
        var texte = Regles(Bloc(css, Debuts[4]));
        Assert.Contains("background: var(--menu-entree); color: var(--bronze-selection); }", texte);
        Assert.DoesNotContain("background: var(--surface); color: var(--bronze-selection); }", texte);
        Assert.DoesNotContain("--bronze-fond", texte);
    }

    [Fact]
    public void Filet_de_la_zone_active_a_la_caisse()
    {
        var css = Css;
        var bloc = Regles(Bloc(css, Debuts[5]));
        Assert.Contains(".caisse-a > .ligne-patient:is(:focus-within, .panneau-ouvert),", bloc);
        Assert.Contains(".caisse-a:not(:has(> .ligne-patient.panneau-ouvert)) .ligne-scan:focus-within { border-left-color: var(--bronze-selection-bord); }", bloc);
        Assert.Contains("transition: border-left-color 120ms ease;", bloc);
        // Au repos : les deux zones au filet vert
        Assert.Contains(".caisse-a > .ligne-patient { border-left: 4px solid var(--accent-texte);", css);
        Assert.Contains("border-left: 4px solid var(--accent-texte); border-radius: 12px; }\n@media (max-height: 800px) { .caisse-a .ligne-scan", css);
    }

    [Fact]
    public void Blocs_ajoutes_sans_couleur_en_dur()
    {
        var css = Css;
        foreach (var debut in Debuts)
        {
            var bloc = Bloc(css, debut);
            Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b", bloc);
            Assert.DoesNotContain("rgb(", bloc);
        }
    }

    // Bronze de la sélection plus clair, thème clair seulement (décision du titulaire du 2026-12-15) ; le rendu de monnaie garde --bronze
    [Fact]
    public void Selection_en_bronze_plus_clair_en_theme_clair_rendu_de_monnaie_inchange()
    {
        var css = Css;
        Assert.Contains("--bronze-selection: #9C6327; --bronze-selection-bord: #B5762F; --bronze-selection-entete: #E3A869;", css);
        Assert.Equal(2, css.Split("--bronze-selection: #E3A869; --bronze-selection-bord: #E3A869; --bronze-selection-entete: #E3A869;").Length - 1);
        Assert.Contains("--bronze: #8A5A24; --bronze-fond: #F5EADB;", css);
        Assert.Contains(".rendu-vente { color: var(--bronze);", css);
        var fin = css[css.IndexOf("/* ==== Relief commun des menus et des boutons", StringComparison.Ordinal)..];
        Assert.DoesNotContain("var(--bronze)", fin);
        Assert.Contains(".ligne-scan:focus-within { border-left-color: var(--bronze-selection-bord); }", fin);
    }

    // Contour de focus (décision du titulaire du 2026-12-15) : ambre de 3 px partout, 2 px décalé de 1 px sur les champs de saisie
    [Fact]
    public void Focus_ambre_3_px_partout_2_px_sur_les_champs_de_saisie()
    {
        var css = Css;
        Assert.Contains(":focus-visible:not(.palette-recherche input) { outline: 3px solid var(--focus) !important; outline-offset: 2px; }", css);
        // 2026-12-15 : contour de focus en ambre plus foncé en thème clair (contraste ≥ 3), même ambre en sombre
        Assert.Contains("--focus: #B86408;", css);
        Assert.Contains("--ambre: #F0A040; --focus: #F0A040;", css);
        Assert.Contains("select, textarea):focus-visible:not(.palette-recherche input) {\n  outline-width: 1.5px !important; outline-offset: 1px; }", css);
        Assert.Contains("input:not([type=\"checkbox\"], [type=\"radio\"], [type=\"button\"], [type=\"submit\"]", css);
    }
}
