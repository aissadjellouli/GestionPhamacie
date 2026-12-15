namespace Pharma.Architecture.Tests;

/// <summary>
/// Groupes de boutons et d'onglets (demande du titulaire du 2026-12-14, Patients › Ordonnances Qarib : « le style du bouton est à mettre
/// à jour ») : relief commun au repos, sélection = texte et bords en bronze, fond du repos ; plus de sélection pleine ni de
/// « btn-principal » pour marquer la rubrique affichée. Aussi : clic à côté d'un panneau de la caisse → curseur dans la zone produit ;
/// À payer › Grossistes sans défilement.
/// </summary>
public class GroupesBoutonsOngletsTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin])).Replace("\r\n", "\n");
    private static string Page(string nom) => Lire("src", "Pharma.Desktop", "Composants", "Pages", nom);

    [Fact]
    public void Rubriques_en_boutons_sans_btn_principal_et_marquees_par_aria()
    {
        foreach (var page in new[] { "PatientsQarib.razor", "Echanges.razor", "ReseauStock.razor" })
        {
            var d = Page(page);
            Assert.Contains("<div class=\"actions groupe-rubriques\" role=\"group\" aria-label=\"Rubriques\">", d);
            Assert.DoesNotMatch(@"class=""btn @\(rubrique == [^)]*\? ""btn-principal""", d);
        }
        Assert.DoesNotContain("? \"btn-principal\" : null)\" aria-pressed", Page("Caisse.razor"));
    }

    [Fact]
    public void Regle_commune_relief_et_selection_bronze_a_fond_inchange()
    {
        var css = Lire("src", "Pharma.Desktop", "wwwroot", "css", "app.css");
        var i = css.IndexOf("/* ==== Groupes de boutons et d'onglets : même relief et même sélection partout", StringComparison.Ordinal);
        Assert.True(i >= 0);
        // Ce bloc seulement, jusqu'au marqueur suivant (l'effet d'appui du 2026-12-15, plus loin, pose le texte blanc du bouton principal enfoncé)
        var j = css.IndexOf("/* ====", i + 10, StringComparison.Ordinal);
        var bloc = j < 0 ? css[i..] : css[i..j];
        foreach (var s in new[] { ".groupe-rubriques > .btn:not(:disabled),", ".btn[aria-pressed]:not(.btn-principal, .btn-danger, :disabled),", ".puce:not(:disabled),",
                     ".onglets-ecran.onglets-vue button[role=\"tab\"],", ".onglets-connexion button,", ".ligne-niveau .niveaux button:not(:disabled),", ".carte-role:not(:disabled) {" })
            Assert.Contains(s, bloc);
        Assert.Contains("background: var(--menu-entree); border-color: var(--accent); color: var(--accent-texte); box-shadow: var(--filet-repos); }", bloc);
        Assert.Contains("background: var(--menu-entree); border-color: var(--bronze-selection); color: var(--bronze-selection); box-shadow: var(--filet-choisi); }", bloc);
        Assert.DoesNotContain("var(--sur-accent)", bloc);
        Assert.DoesNotContain("font-weight", bloc);
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b", bloc);
    }

    [Fact]
    public void Clic_a_cote_d_un_panneau_ramene_le_curseur_dans_la_zone_produit()
    {
        var caisse = Page("Caisse.razor");
        Assert.Contains("<div class=\"fond-attentes\" aria-hidden=\"true\" @onclick=\"FermerParClicACote\"></div>", caisse);
        Assert.Contains("private void FermerParClicACote() { panneauCaisse = null; focaliserScan = true; }", caisse);
        Assert.Contains("@onclick=\"() => { attentesOuvertes = false; focaliserScan = true; }\"", caisse);
    }

    [Fact]
    public void Grossistes_a_payer_tableau_a_140_px_au_moins()
    {
        Assert.Contains("<section class=\"tableau-cadre\" data-hauteur-min=\"140\" aria-label=\"Détail des sommes dues\">", Page("Dettes.razor"));
    }
}
