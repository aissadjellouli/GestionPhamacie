namespace Pharma.Architecture.Tests;

/// <summary>
/// Relief commun des menus et des boutons, état sélectionné en bronze (demande du titulaire du 2026-12-14) : les menus verticaux et
/// horizontaux ont le relief des boutons de la caisse ; un menu, un onglet, un bouton, une étiquette ou une puce sélectionné passe du
/// vert au bronze. Règles communes dans app.css, jetons existants seulement.
/// </summary>
public class ReliefCommunMenusBoutonsTests
{
    private static string Css => File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", "wwwroot", "css", "app.css")).Replace("\r\n", "\n");

    [Fact]
    public void Menus_verticaux_au_relief_des_boutons_et_entree_ouverte_en_bronze()
    {
        var css = Css;
        Assert.Contains(":is(.admin-nav, .nav-laterale) :is(a:not(.nav-resume), button.groupe-menu-titre) { border-color: var(--accent); box-shadow: 0 2px 0 var(--accent); color: var(--accent-texte); }", css);
        Assert.Contains(":is(.admin-nav, .nav-laterale) :is(a.active:not(.nav-resume), a[aria-current=\"page\"]:not(.nav-resume), button.groupe-menu-titre.groupe-actif) { background: var(--bronze-fond);\n  border-color: var(--bronze-selection); color: var(--bronze-selection); box-shadow: inset 3px 0 0 var(--ambre), 0 2px 0 var(--bronze-selection-bord); }", css);
    }

    [Fact]
    public void Menus_horizontaux_onglets_et_en_tete()
    {
        var css = Css;
        Assert.Contains(".onglets-ecran :is(a.actif[href], a[href][aria-current=\"page\"]) { background: var(--bronze-fond); border-color: var(--bronze-selection); border-bottom-color: var(--ambre); color: var(--bronze-selection); }", css);
        Assert.Contains(".onglets-ecran.onglets-domaine :is(a.active[href], a[href][aria-current=\"page\"], button[role=\"tab\"][aria-selected=\"true\"]) { background: var(--bronze-fond);", css);
        // En-tête vert : texte blanc gardé, relief blanc translucide, domaine ouvert en ambre
        Assert.Contains(".entete .nav :is(a, .nav-bouton) { box-shadow: inset 0 0 0 1px color-mix(in srgb, var(--sur-accent) 28%, transparent), 0 2px 0 color-mix(in srgb, var(--sur-accent) 28%, transparent); border-radius: 8px; }", css);
        Assert.Contains("box-shadow: inset 0 0 0 1px var(--ambre), 0 2px 0 var(--ambre); border-radius: 8px; }", css);
    }

    [Fact]
    public void Boutons_etiquettes_et_puces_selectionnes_en_bronze_sauf_principaux_rouges_et_desactives()
    {
        var css = Css;
        Assert.Contains(":is(.btn, .etiquette-caisse):not(.btn-principal, .btn-danger, .exige, :disabled):is([aria-pressed=\"true\"], [aria-expanded=\"true\"], [aria-current=\"page\"], [aria-current=\"true\"]),", css);
        Assert.Contains(".puce:not(:disabled):is([aria-pressed=\"true\"], [aria-selected=\"true\"], [aria-checked=\"true\"]),", css);
        Assert.Contains(".suggestions-caisse button.puce[aria-pressed=\"true\"] { background: var(--bronze-fond); border-color: var(--bronze-selection); color: var(--bronze-selection); box-shadow: 0 2px 0 var(--bronze-selection-bord); }", css);
        // Jetons existants : aucune nouvelle couleur de bronze
        Assert.Contains("--bronze: #8A5A24; --bronze-fond: #F5EADB;", css);
        var bloc = css[css.IndexOf("/* ==== Relief commun des menus et des boutons", StringComparison.Ordinal)..];
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b", bloc);
        Assert.DoesNotContain("rgb(", bloc);
    }

    [Fact]
    public void Libelle_de_la_zone_produit_ecrit_comme_le_libelle_patient()
    {
        var css = Css;
        Assert.Contains(".libelle-zone-patient { display: inline-flex; align-items: center; gap: 6px; font-size: 15px; font-weight: 700; color: var(--accent-texte); }", css);
        Assert.Contains(".entete-scan label[for=\"scan\"] { font-size: 15px; font-weight: 700; color: var(--accent-texte); line-height: 18px; }", css);
        Assert.Contains(".entete-scan label[for=\"scan\"] .icone-zone { color: var(--accent-texte); }", css);
        // Rappels de touches : style de touche gardé
        Assert.Contains("label .touche-caisse { color: var(--texte-2); border-color: var(--bordure-champ); }", css);
    }
}
