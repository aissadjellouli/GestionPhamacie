namespace Pharma.Architecture.Tests;

/// <summary>
/// Décisions du titulaire du 2026-12-15 : « le bouton sélectionné avance légèrement, les autres reculent » (option « Relief + ombre »,
/// partout), puis « les boutons qui reculent et qui avancent doivent rester alignés ». L'effet passe par le relief seul : ombre portée
/// --ombre-choisi sur le sélectionné, relief aplati (--filet-plat) et texte à 85 % sur les autres ; aucun déplacement, aucune taille
/// qui change. Règle commune en fin de app.css du poste.
/// </summary>
public class ReliefOmbreSelectionTests
{
    private static string Css => File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", "wwwroot", "css", "app.css")).Replace("\r\n", "\n");

    private static string Bloc()
    {
        var css = Css;
        var debut = css.IndexOf("/* ==== Relief + ombre de la sélection", StringComparison.Ordinal);
        Assert.True(debut >= 0, "Bloc « Relief + ombre de la sélection » absent d'app.css.");
        var suite = css.IndexOf("/* ====", debut + 10, StringComparison.Ordinal);
        return suite < 0 ? css[debut..] : css[debut..suite];
    }

    private static string Regles(string bloc) => bloc[(bloc.IndexOf("*/", StringComparison.Ordinal) + 2)..];

    [Fact]
    public void Jeton_ombre_choisi_defini_en_clair_et_dans_les_deux_blocs_sombres()
    {
        var css = Css;
        Assert.Contains("--ombre-choisi: 0 6px 8px -4px rgba(16, 24, 40, 0.45);", css);
        Assert.Equal(2, css.Split("--ombre-choisi: 0 6px 8px -4px rgba(0, 0, 0, 0.75);").Length - 1);
    }

    [Fact]
    public void Selection_avec_ombre_autres_aplatis_et_attenues()
    {
        var regles = Regles(Bloc());
        Assert.Contains("--filet-plat: inset 2px 0 0 var(--accent), inset 0 -1px 0 var(--accent);", regles);
        Assert.Contains("box-shadow: var(--filet-choisi), var(--ombre-choisi); }", regles);
        Assert.Contains("box-shadow: var(--filet-plat); color: color-mix(in srgb, var(--accent-texte) 85%, transparent); }", regles);
        // Menu du haut : contour bronze seul gardé, ombre ajoutée
        Assert.Contains("inset 0 -3px 0 var(--bronze-selection-entete), var(--ombre-choisi); }", regles);
        // Au survol, au focus et au clic : relief normal (les voisins aplatis l'excluent)
        Assert.Contains(":not(:hover, :focus-visible, :active)", regles);
        // Mouvement réduit : sans transition
        Assert.Contains("@media (prefers-reduced-motion: reduce)", regles);
        Assert.Contains("transition: box-shadow 120ms ease", regles);
    }

    [Fact]
    public void Aucun_deplacement_ni_changement_de_taille_dans_la_regle_de_selection()
    {
        var regles = Regles(Bloc());
        Assert.DoesNotContain("transform", regles);
        Assert.DoesNotContain("translate", regles);
        Assert.DoesNotContain("margin", regles);
        Assert.DoesNotContain("border-width", regles);
        Assert.DoesNotContain("opacity", regles);
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b", regles);
        Assert.DoesNotContain("rgb(", regles);
    }
}
