using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Simplification S1 (décision du titulaire du 2026-12-08 : « écrans et menu trop chargés ») : menu des Réglages à deux niveaux,
/// accueil des Réglages avec une carte par thème, sous-rubriques d'un écran en onglets sous le titre.
/// </summary>
public class SimplificationReglagesTests
{
    private static string Lire(params string[] chemin) =>
        File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", .. chemin]));

    private static readonly string Nav = Lire("Composants", "Mise", "NavAdmin.razor");

    /// <summary>Écrans des Réglages qui ont des sous-rubriques (dictionnaire Sous de NavAdmin).</summary>
    private static List<string> EcransAOnglets() =>
        Regex.Matches(Nav, @"\[""(?<l>admin/[^""]+)""\] = \[\(").Select(m => m.Groups["l"].Value).ToList();

    [Fact]
    public void Chaque_ecran_a_sous_rubriques_montre_ses_onglets_sous_le_titre()
    {
        var ecrans = EcransAOnglets();
        Assert.True(ecrans.Count >= 15, "sous-rubriques des Réglages non trouvées dans NavAdmin.razor");
        var pages = Directory.GetFiles(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", "Composants", "Pages"), "Admin*.razor")
            .Select(File.ReadAllText).ToList();
        var sans = ecrans.Where(l => !pages.Any(p => p.Contains($"<NavAdmin Actif=\"{l}\"") && p.Contains($"<OngletsAdmin Lien=\"{l}\" Rubrique=\"@Rubrique\" />"))).ToList();
        Assert.True(sans.Count == 0, $"Écrans sans onglets : {string.Join(", ", sans)}");
        var css = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", "wwwroot", "css", "app.css"));
        Assert.Contains(".admin-contenu > .titre-page { order: -2; }", css);
        Assert.Contains(".admin-contenu > .onglets-ecran { order: -1;", css);
    }

    [Fact]
    public void Synchronisation_onglets_regroupes_chaque_partie_une_fois()
    {
        // 9 parties qui ne tenaient pas sur une ligne (demande du titulaire du 2026-12-09) : 3 groupes en onglets, parties en bandeau dessous
        var sous = Regex.Match(Nav, @"\[""admin/synchronisation""\] = \[(?<c>\(""etat"".*?)\],\r?\n").Groups["c"].Value;
        var ids = Regex.Matches(sous, @"\(""(?<i>[^""]+)"", """).Select(m => m.Groups["i"].Value).OrderBy(x => x).ToList();
        Assert.Equal(9, ids.Count);
        var groupes = GroupesDe("admin/synchronisation");
        var ranges = Regex.Matches(groupes, @"\[(?<l>""[^\]]+"")\]").SelectMany(m => Regex.Matches(m.Groups["l"].Value, @"""(?<i>[^""]+)""")
            .Select(x => x.Groups["i"].Value)).Where(i => !i.StartsWith("admin/")).OrderBy(x => x).ToList();
        Assert.Equal(ids, ranges);
        var onglets = Lire("Composants", "Mise", "OngletsAdmin.razor");
        Assert.Contains("NavAdmin.GroupesOnglets(Lien)", onglets);
        Assert.Contains("<nav class=\"puces-ecran\"", onglets);
    }

    /// <summary>Groupes d'onglets d'un écran (bloc Groupes de NavAdmin), jusqu'à la fin de sa liste.</summary>
    private static string GroupesDe(string lien)
    {
        var bloc = Regex.Match(Nav, @"Groupes = new\(StringComparer\.Ordinal\)(?<c>.*?)\};", RegexOptions.Singleline).Groups["c"].Value;
        return Regex.Match(bloc, $@"\[""{Regex.Escape(lien)}""\] = (?<c>.*?\]\)\])", RegexOptions.Singleline).Groups["c"].Value;
    }

    [Fact]
    public void Regles_de_la_caisse_fond_par_poste_sous_ouverture_chaque_partie_une_fois()
    {
        // Recette du 2026-12-17 : la liste des fonds par poste faisait défiler « Ouverture et alertes » ; rubrique à part, groupée avec elle
        var sous = Regex.Match(Nav, @"\[""admin/caisse""\] = \[(?<c>\(""regles"".*?)\],\r?\n").Groups["c"].Value;
        var ids = Regex.Matches(sous, @"\(""(?<i>[^""]+)"", """).Select(m => m.Groups["i"].Value).OrderBy(x => x).ToList();
        Assert.Contains("fonds", ids);
        var ranges = Regex.Matches(GroupesDe("admin/caisse"), @"\[(?<l>""[^\]]+"")\]").SelectMany(m => Regex.Matches(m.Groups["l"].Value, @"""(?<i>[^""]+)""")
            .Select(x => x.Groups["i"].Value)).OrderBy(x => x).ToList();
        Assert.Equal(ids, ranges);
        Assert.Contains("(\"Ouverture et alertes\", [\"regles\", \"fonds\"])", GroupesDe("admin/caisse"));
    }

    [Fact]
    public void S4_suite_saisons_peremption_et_horaires_en_phrases_memes_champs()
    {
        // « go S4 suite » du titulaire (2026-12-09) : même présentation que les Règles de la caisse, sans perdre un champ ni une liaison
        var saisons = Lire("Composants", "Pages", "AdminSaisons.razor");
        foreach (var champ in new[] { "coefficientMin", "coefficientMax", "avanceDefautJours", "ruptureFenetreJours", "rupturePlafondJours", "anneesHistorique", "horizonJours", "ventesMinReference" })
            Assert.Contains($"data-champ=\"{champ}\"", saisons);
        Assert.Contains("<details class=\"reglages-avances\"", saisons);
        Assert.Contains("class=\"ligne-regle\"", saisons);
        var seuils = Lire("Composants", "Pages", "AdminSeuils.razor");
        Assert.Contains("<fieldset class=\"panneau carte-regles\" aria-labelledby=\"t-general\" disabled=\"@Fixe\">", seuils);
        foreach (var lien in new[] { "@bind=\"g.JoursOrange\"", "@bind=\"g.JoursRouge\"", "@bind=\"g.HorizonRisqueJours\"" }) Assert.Contains(lien, seuils);
        var horaires = Lire("Composants", "Mise", "VitrineHoraires.razor");
        Assert.Contains("class=\"ligne-regle panneau vitrine-feries\" role=\"radiogroup\" aria-label=\"Jours fériés\" data-champ=\"feries\"", horaires);
        Assert.Contains("@onclick=\"CopierOuvres\"", horaires);
        Assert.Contains("@onclick=\"ReprendreControleInterne\"", horaires);
    }

    [Fact]
    public void Le_menu_des_reglages_a_deux_niveaux_au_plus()
    {
        // Plus de thème repliable ni de sous-rubrique dans le menu : « Tous les réglages » puis les écrans du thème ; aucun texte non
        // cliquable (demande du titulaire du 2026-12-08) : le nom du thème est dans l'infobulle du retour, pas en titre
        Assert.DoesNotContain("<GroupeMenu", Nav);
        Assert.DoesNotContain("class=\"sous-rubrique", Nav);
        Assert.Contains("Tous les réglages", Nav);
        Assert.DoesNotContain("class=\"theme-courant\"", Nav);
        Assert.Contains("$\"Thème « {courant.Theme} » · revenir à tous les réglages\"", Nav);
        Assert.Contains("<IconeMenu Cle=\"admin:retour\" />", Nav);
    }

    [Fact]
    public void Chaque_theme_a_sa_phrase_d_aide_et_l_accueil_des_reglages_ses_cartes()
    {
        var themes = Regex.Matches(Nav, @"^\s*\(""(?<t>[^""]+)"", ""(?<d>[^""]*)"", \[", RegexOptions.Multiline).ToList();
        Assert.True(themes.Count >= 9, "thèmes non trouvés");
        Assert.All(themes, t => Assert.True(t.Groups["d"].Value.Length >= 20, $"thème {t.Groups["t"].Value} sans phrase d'aide"));
        var accueil = Lire("Composants", "Pages", "AdminAccueil.razor");
        Assert.Contains("@page \"/admin\"", accueil);
        Assert.Contains("class=\"carte-reglage\"", accueil);
        Assert.Contains("data-champ=\"chercher_reglage\"", accueil);
        Assert.Contains("NavAdmin.Chercher(Session, saisie)", accueil);
        // Le bouton « Réglages » de l'en-tête mène à l'accueil des Réglages ; PC non autorisé : il peut l'ouvrir aussi
        Assert.Contains("? NavAdmin.Accueil : null", Lire("Composants", "Mise", "MiseEnPage.razor"));
        Assert.Contains("chemin is \"mot-de-passe\" or \"admin\"", Lire("Services", "AdministrationSeule.cs"));
    }
}
