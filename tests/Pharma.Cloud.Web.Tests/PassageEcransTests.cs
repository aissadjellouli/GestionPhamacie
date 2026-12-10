using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Script central 115 : passage en douceur vers le logiciel complet (décisions du titulaire du 2026-12-10). Titulaire léger : « Plus tard »
/// (cookie seul, 30 jours) et demande de démonstration (code « passage ») ; éditeur : demandes traitées et texte d'offre (code « legere »).
/// Ton neutre exigé : aucun mot qui juge l'outil actuel du pharmacien, aucune urgence.
/// </summary>
public class PassageEcransTests
{
    private static readonly string[] ActionsTitulaire = ["/actions/mes-officines/passage/plus-tard", "/actions/mes-officines/passage/demander"];
    private static readonly string[] ActionsEditeur = ["/actions/legeres/passage/traiter", "/actions/legeres/passage/offre"];

    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);
    private static string Source(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), "src", "Pharma.Cloud.Web", .. chemin]));
    private static string ActionsSource => Source("Points", "ActionsPassage.cs");
    private static string Fiche => Source("Composants", "Partages", "FicheLegereTitulaire.razor");
    private static string PageEditeur => Source("Composants", "Pages", "LegerePassage.razor");

    [Fact]
    public void Actions_du_titulaire_au_titulaire_et_de_l_editeur_a_l_editeur()
    {
        foreach (var c in ActionsTitulaire)
        {
            Assert.Null(ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        foreach (var c in ActionsEditeur.Append(ActionsPassage.Page))
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
        }
    }

    [Fact]
    public void Chaque_action_est_mappee_reverifie_le_role_et_les_ecritures_demandent_leur_code()
    {
        var source = ActionsSource;
        var posts = Regex.Matches(source, @"MapPost\(""(/[^""]+)""").Select(m => "/actions" + m.Groups[1].Value).Order();
        Assert.Equal(ActionsTitulaire.Concat(ActionsEditeur).Order(), posts);
        Assert.Equal(2, Regex.Matches(source, @"ctx\.Session\(\) is not \{ Editeur: false \}\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Equal(2, Regex.Matches(source, @"ctx\.Session\(\) is not \{ Editeur: true \}\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        // Écritures en base : débit « code » et code propre à l'action ; « Plus tard » n'écrit rien au central
        Assert.Equal(3, Regex.Matches(source, @"\.RequireRateLimiting\(""code""\)").Count);
        Assert.Single(Regex.Matches(source, @"codes\.EmpreinteAction\(ActionsCode\.Passage, code\)"));
        Assert.Equal(2, Regex.Matches(source, @"codes\.EmpreinteAction\(ActionsCode\.Legere, code\)").Count);
        Assert.Contains("ActionsPassage.Mapper(g);", Source("Points", "ActionsEcrans.cs"));
        Assert.NotNull(ActionsCode.Trouver(ActionsCode.Passage));
        Assert.Equal("action", ActionsCode.ObjetBase(ActionsCode.Passage));
        Assert.Contains(@"<ChampCode Action=""passage""", Fiche);
        Assert.Equal(2, Regex.Matches(PageEditeur, @"<ChampCode Action=""legere""").Count);
    }

    [Fact]
    public void Plus_tard_est_un_cookie_sur_de_30_jours_sans_donnee()
    {
        var source = ActionsSource;
        Assert.Equal(TimeSpan.FromDays(30), ActionsPassage.DureeReplie);
        Assert.Contains("HttpOnly = true", source);
        Assert.Contains("SameSite = SameSiteMode.Strict", source);
        Assert.Contains(@"Cookies.Append(CookieReplie, ""1""", source);
        var plusTard = source[source.IndexOf("/mes-officines/passage/plus-tard", StringComparison.Ordinal)..source.IndexOf("/mes-officines/passage/demander", StringComparison.Ordinal)];
        Assert.DoesNotContain("depot", plusTard);
    }

    [Fact]
    public void Chaque_statut_de_la_base_a_son_message()
    {
        foreach (var s in new[] { "refuse", "resiliee", "creneau", "message", "deja", "trop", "inconnue", "deja_traitee", "texte", "inchange" })
            Assert.Equal("passage_" + s, ActionsPassage.Cle(s));
        Assert.Equal("passage_refuse", ActionsPassage.Cle("inattendu"));
        Assert.Equal("faux", ActionsPassage.Cle("faux"));
        foreach (var ok in new[] { "passage_demandee", "passage_traitee", "passage_offre" })
            Assert.NotNull(Messages.Reussite(ok));
    }

    [Fact]
    public void Le_ton_reste_neutre_et_rien_n_est_impose()
    {
        var textes = Fiche;
        foreach (var mot in new[] { "limité", "incomplet", "votre logiciel actuel", "dépêchez", "dernier jour", "offre limitée", "urgent", "concurren" })
            Assert.DoesNotContain(mot, textes, StringComparison.OrdinalIgnoreCase);
        // Panneau neutre (jamais en couleur d'alerte), questions repliées, demande sans engagement, toujours accessible après « Plus tard »
        Assert.Contains(@"<section class=""carte passage""", Fiche);
        Assert.DoesNotContain("avertissement passage", Fiche);
        Assert.Contains(@"<details class=""passage-questions"">", Fiche);
        Assert.Contains("Sans engagement", Fiche);
        Assert.Contains("Aller plus loin avec Tracodex</a>", Fiche);
        Assert.Contains("Automatique avec le logiciel complet.", Fiche);
        Assert.Equal(["application_patient", "echanges", "reseaux"], LegereLibelles.AutomatiqueAvecComplet.Order());
    }

    [Fact]
    public void Les_creneaux_sont_une_liste_fermee_identique_a_la_base()
    {
        Assert.Equal(["matin", "apres_midi", "indifferent"], ActionsPassage.Creneaux.Select(c => c.Cle));
        var sql = File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "115_version_legere_passage.sql"));
        Assert.Contains("creneau IN ('matin', 'apres_midi', 'indifferent')", sql);
        Assert.Equal("—", ActionsPassage.Creneau("soir"));
    }

    [Fact]
    public void Un_seul_champ_retour_par_formulaire_celui_du_code()
    {
        // Régression du 2026-12-10 : un champ « retour » ajouté à côté de ChampCode (qui pose le sien) était joint par le serveur
        // (« page=1,/legeres… ») et la page de retour tombait en erreur 500 après « Envoyer un code ».
        foreach (var page in new[] { PageEditeur, Source("Composants", "Pages", "Legeres.razor"), Fiche })
            foreach (Match f in Regex.Matches(page, @"<form\b.*?</form>", RegexOptions.Singleline))
                Assert.True(Regex.Matches(f.Value, @"name=""retour""").Count + Regex.Matches(f.Value, "<ChampCode ").Count <= 1, f.Value[..Math.Min(120, f.Value.Length)]);
        Assert.Equal("/legeres/passage?page=2&etat=ouverte", ActionsPassage.ListeSansDemande("/legeres/passage?demande=0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10&page=2&etat=ouverte&erreur=x"));
        Assert.Equal("/legeres/passage?page=1", ActionsPassage.ListeSansDemande("/legeres/passage?demande=1"));
    }
}
