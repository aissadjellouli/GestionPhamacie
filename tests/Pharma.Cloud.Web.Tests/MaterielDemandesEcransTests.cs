using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Script central 108, service matériel lot 5 : écran de l'ÉDITEUR « Demandes des officines » (demandes de devis et pannes signalées depuis le
/// poste). Accès réservé à l'éditeur, code de confirmation pour les deux écritures, saisie gardée, un message pour chaque statut de la base,
/// liste fermée des statuts identique à la contrainte, navigation.
/// </summary>
public class MaterielDemandesEcransTests
{
    private const string Ecran = "/materiel/demandes";
    private static readonly string[] Actions = ["/actions/materiel/demandes/classer", "/actions/materiel/demandes/devis"];

    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Racine(params string[] chemin) => Path.Combine([Depot.Racine(), .. chemin]);
    private static string Source(params string[] chemin) => File.ReadAllText(Racine(["src", "Pharma.Cloud.Web", .. chemin]));
    private static string Script => File.ReadAllText(Racine("database", "migration", "cloud", "108_materiel_demandes_poste.sql"));
    private static string PageSource => Source("Composants", "Pages", "MaterielDemandes.razor");
    private static string ActionsSource => Source("Points", "ActionsMaterielDemandes.cs");

    [Fact]
    public void Ecran_et_actions_de_l_editeur_seulement()
    {
        foreach (var c in Actions.Append(Ecran))
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
    }

    [Fact]
    public void La_page_est_declaree_rangee_sous_officines_et_chaque_action_est_mappee()
    {
        Assert.Contains($"@page \"{Ecran}\"", PageSource);
        Assert.Equal(MaterielLibelles.PageDemandes, Ecran);
        var posts = Regex.Matches(ActionsSource, @"MapPost\(""(/[^""]+)""").Select(m => "/actions" + m.Groups[1].Value).Order();
        Assert.Equal(Actions.Order(), posts);
        Assert.Contains("ActionsMaterielDemandes.Mapper(g);", Source("Points", "ActionsEcrans.cs"));
        var cibles = Regex.Matches(PageSource, @"<form method=""post"" action=""([^""]+)""").Select(m => "/" + m.Groups[1].Value).Order();
        Assert.Equal(Actions.Order(), cibles);
        Assert.Contains(Navigation.Ecrans(Navigation.Editeur.Single(d => d.Cle == "officines")), e => e.Adresse == "materiel/demandes");
    }

    [Fact]
    public void Chaque_action_verifie_la_session_limite_le_debit_et_demande_le_code()
    {
        var source = ActionsSource;
        Assert.Equal(Actions.Length, Regex.Matches(source, @"ctx\.Session\(\) is not \{ Editeur: true \}\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"\.RequireRateLimiting\(""code""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"codes\.EmpreinteAction\(ActionsCode\.Editeur, code\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(PageSource, @"<ChampCode Action=""editeur""").Count);
    }

    [Fact]
    public void Chaque_formulaire_a_son_jeton_et_des_champs_gardables()
    {
        var page = PageSource;
        Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<AntiforgeryToken />").Count);
        foreach (Match m in Regex.Matches(page, @"<(?:input|select|textarea)\b[^>]*\bname=""([^""@]+)"""))
            if (m.Groups[1].Value is not ("code" or "retour" or "formulaire" or "action"))
                Assert.True(SaisiesGardees.Gardable(m.Groups[1].Value), m.Groups[1].Value);
        Assert.DoesNotContain("style=\"", page);
        Assert.DoesNotContain("@onclick", page);
        Assert.DoesNotContain("@rendermode", page);
        var formulaires = Regex.Matches(page, @"private const string F\w* = ""([^""]+)"";").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(2, formulaires.Distinct().Count());
        foreach (var f in formulaires) Assert.True(SaisiesGardees.FormulaireValide(f), f);
    }

    private static string Corps(string fonction)
    {
        var debut = Script.IndexOf("CREATE OR REPLACE FUNCTION " + fonction + "(", StringComparison.Ordinal);
        Assert.True(debut >= 0, fonction);
        return Script[debut..Script.IndexOf("END $$;", debut, StringComparison.Ordinal)];
    }

    [Theory]
    [InlineData("cloud_ecran_matdemande_devis")]
    [InlineData("cloud_ecran_matdemande_classer")]
    public void Chaque_statut_de_la_base_a_son_message(string fonction)
    {
        var statuts = Regex.Matches(Corps(fonction), @"THEN '([a-z_]+)'").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(statuts);
        foreach (var s in statuts)
        {
            Assert.True(Messages.Erreurs.ContainsKey("matdemande_" + s), "matdemande_" + s);
            Assert.False(Messages.EstStatutCode(s), s);
        }
        Assert.True(Messages.Erreurs.ContainsKey("matdemande_refuse"));
        Assert.Equal("matdemande_refuse", ActionsMateriel.Cle("matdemande_", "inattendu"));
        Assert.Equal("faux", ActionsMateriel.Cle("matdemande_", "faux"));   // statuts du code : message commun
    }

    [Fact]
    public void Chaque_message_de_reussite_envoye_existe()
    {
        var cles = Regex.Matches(ActionsSource, @"\b(matdemande_[a-z_]+)\b").Select(m => m.Groups[1].Value).Where(c => !c.EndsWith("_", StringComparison.Ordinal))
            .Distinct().ToList();
        Assert.Equal(["matdemande_devis", "matdemande_classee"], cles);
        foreach (var c in cles) Assert.NotNull(Messages.Reussite(c));
    }

    [Fact]
    public void Les_statuts_d_une_demande_sont_ceux_de_la_contrainte_de_la_base()
    {
        var m = Regex.Match(Script, @"ck_materiel_demande_statut\s+CHECK \(statut IN \(([^)]*)\)");
        Assert.True(m.Success);
        Assert.Equal(Regex.Matches(m.Groups[1].Value, "'([a-z_]+)'").Select(x => x.Groups[1].Value), MaterielLibelles.StatutsDemande.Select(x => x.Cle));
    }

    [Fact]
    public void Adresse_sans_choix_garde_les_filtres()
    {
        Assert.Equal("/materiel/demandes?page=2&statut=nouvelle", ActionsMaterielDemandes.SansChoix("/materiel/demandes?demande=7&page=2&statut=nouvelle"));
        Assert.Equal("/materiel/demandes?page=1", ActionsMaterielDemandes.SansChoix("/materiel/demandes?demande=7"));
    }
}
