using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Composants.Pages;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Version légère, étape 1, sous-lot 1b (scripts centraux 110 et 111) : écrans de l'ÉDITEUR (création d'une officine légère et du compte de son
/// titulaire, liste et fenêtre de la fiche, interrupteurs généraux, n° d'agrément d'une officine équipée). Accès réservé à l'éditeur, code de
/// confirmation propre à l'action « legere », saisie gardée, un message pour chaque statut de la base, aucun texte saisi dans l'adresse,
/// navigation et colonne « Type » de la liste des officines.
/// </summary>
public class LegereEcransTests
{
    private static readonly string[] Ecrans = ["/legeres", "/legeres/nouvelle", "/legeres/services"];
    private static readonly string[] Actions = ["/actions/legeres/creer", "/actions/legeres/etat", "/actions/legeres/fiche", "/actions/legeres/service", "/actions/officines/agrement",
        // Script central 116 (lot MN1) : passage d'une officine légère à la version équipée
        "/actions/legeres/mise-a-niveau/preparer", "/actions/legeres/mise-a-niveau/annuler"];
    private static readonly string[] Pages = ["Legeres.razor", "LegereNouvelle.razor", "LegereServices.razor", "OfficineAgrement.razor"];

    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Racine(params string[] chemin) => Path.Combine([Depot.Racine(), .. chemin]);
    private static string Source(params string[] chemin) => File.ReadAllText(Racine(["src", "Pharma.Cloud.Web", .. chemin]));
    private static string Page(string nom) => Source("Composants", "Pages", nom);
    private static string ActionsSource => Source("Points", "ActionsLegere.cs");
    private static string Script(string nom) => File.ReadAllText(Racine("database", "migration", "cloud", nom));

    [Fact]
    public void Ecrans_et_actions_de_l_editeur_seulement()
    {
        foreach (var c in Actions.Concat(Ecrans).Append("/officines/0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10/agrement"))
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
    }

    [Fact]
    public void Les_pages_sont_declarees_et_chaque_action_est_mappee_et_utilisee()
    {
        Assert.Contains("@page \"/legeres\"", Page("Legeres.razor"));
        Assert.Contains("@page \"/legeres/nouvelle\"", Page("LegereNouvelle.razor"));
        Assert.Contains("@page \"/legeres/services\"", Page("LegereServices.razor"));
        Assert.Contains("@page \"/officines/{Id:guid}/agrement\"", Page("OfficineAgrement.razor"));
        var posts = Regex.Matches(ActionsSource, @"MapPost\(""(/[^""]+)""").Select(m => "/actions" + m.Groups[1].Value).Order();
        Assert.Equal(Actions.Order(), posts);
        Assert.Contains("ActionsLegere.Mapper(g);", Source("Points", "ActionsEcrans.cs"));
        var cibles = Pages.SelectMany(p => Regex.Matches(Page(p), @"<form method=""post"" action=""([^""]+)""").Select(m => "/" + m.Groups[1].Value)).Distinct().Order();
        Assert.Equal(Actions.Order(), cibles);
    }

    [Fact]
    public void Chaque_action_verifie_la_session_limite_le_debit_et_demande_le_code_de_son_action()
    {
        var source = ActionsSource;
        Assert.Equal(Actions.Length, Regex.Matches(source, @"ctx\.Session\(\) is not \{ Editeur: true \}( session)?\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"\.RequireRateLimiting\(""code""\)").Count);
        // Version légère : action « legere » (4, plus 2 pour la mise à niveau du script 116) ; n° d'agrément, valable pour toute officine : action « editeur » (1)
        Assert.Equal(6, Regex.Matches(source, @"codes\.EmpreinteAction\(ActionsCode\.Legere, ").Count);
        Assert.Single(Regex.Matches(source, @"codes\.EmpreinteAction\(ActionsCode\.Editeur, code\)"));
        var champs = Pages.Select(Page).SelectMany(p => Regex.Matches(p, @"<ChampCode Action=""([a-z_]+)""").Select(m => m.Groups[1].Value)).ToList();
        Assert.Equal(7, champs.Count(a => a == "legere"));
        Assert.Equal(2, champs.Count(a => a == "editeur"));
        Assert.All(champs, a => Assert.NotNull(ActionsCode.Trouver(a)));
    }

    [Fact]
    public void L_action_legere_est_dans_la_liste_fermee_avec_son_propre_courriel()
    {
        var a = ActionsCode.Trouver(ActionsCode.Legere);
        Assert.NotNull(a);
        Assert.Equal("legere", a.Cle);
        Assert.Contains("version légère", a.Objet, StringComparison.Ordinal);
        Assert.Equal("action", ActionsCode.ObjetBase(a.Cle));
    }

    [Fact]
    public void Chaque_formulaire_a_son_jeton_et_des_champs_gardables()
    {
        var formulaires = new List<string>();
        foreach (var nom in Pages)
        {
            var page = Page(nom);
            Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<AntiforgeryToken />").Count);
            Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<SoumissionParDefaut />").Count);
            foreach (Match m in Regex.Matches(page, @"<(?:input|select|textarea)\b[^>]*\bname=""([^""@]+)"""))
                if (m.Groups[1].Value is not ("code" or "retour" or "formulaire" or "action"))
                    Assert.True(SaisiesGardees.Gardable(m.Groups[1].Value), nom + " : " + m.Groups[1].Value);
            Assert.DoesNotContain("style=\"", page);
            Assert.DoesNotContain("@onclick", page);
            Assert.DoesNotContain("@rendermode", page);
            formulaires.AddRange(Regex.Matches(page, @"private const string F\w* = ""([^""]+)"";").Select(m => m.Groups[1].Value));
        }
        Assert.Equal(9, formulaires.Distinct().Count());
        foreach (var f in formulaires) Assert.True(SaisiesGardees.FormulaireValide(f), f);
    }

    [Fact]
    public void Le_mot_de_passe_provisoire_n_est_jamais_dans_l_adresse_ni_envoye_par_e_mail()
    {
        var source = ActionsSource;
        Assert.Contains("ComptesDistants.MotDePasseProvisoire()", source);
        Assert.Contains("BCrypt.Net.BCrypt.HashPassword(provisoire, Pharma.Shared.ComptesDistants.CoutBcrypt)", source);
        Assert.Contains("affiches.Garder(session.Id, \"creation\", transmis)", source);
        Assert.DoesNotContain("provisoire}", source);   // jamais interpolé dans une adresse
        Assert.Contains("/comptes/mot-de-passe-affiche?compte=", source);
    }

    private static string Corps(string script, string fonction)
    {
        var texte = Script(script);
        var debut = texte.IndexOf("CREATE OR REPLACE FUNCTION " + fonction + "(", StringComparison.Ordinal);
        Assert.True(debut >= 0, fonction);
        return texte[debut..texte.IndexOf("END $$;", debut, StringComparison.Ordinal)];
    }

    [Theory]
    [InlineData("110_version_legere_socle.sql", "cloud_ecran_legere_creer")]
    [InlineData("110_version_legere_socle.sql", "cloud_legere_fiche_refus")]
    [InlineData("110_version_legere_socle.sql", "cloud_ecran_legere_modifier")]
    [InlineData("110_version_legere_socle.sql", "cloud_ecran_legere_etat")]
    [InlineData("110_version_legere_socle.sql", "cloud_ecran_officine_agrement")]
    [InlineData("110_version_legere_socle.sql", "cloud_ecran_legere_service_regler")]
    public void Chaque_statut_de_la_base_a_son_message(string script, string fonction)
    {
        var corps = fonction == "cloud_legere_fiche_refus"
            ? Script(script)[Script(script).IndexOf("FUNCTION cloud_legere_fiche_refus(", StringComparison.Ordinal)..][..900]
            : Corps(script, fonction);
        // Seuls les refus comptent : le texte noté au journal après la réussite (« ouvert », « fermé »…) n'est pas un statut
        if (corps.IndexOf(", 'ok',", StringComparison.Ordinal) is > 0 and var fin) corps = corps[..fin];
        var statuts = Regex.Matches(corps, @"(?:THEN|SELECT|:=) '([a-z_]+)'(?:::text)?").Select(m => m.Groups[1].Value).Where(s => s != "ok").Distinct().ToList();
        Assert.NotEmpty(statuts);
        foreach (var s in statuts)
        {
            Assert.True(Messages.Erreurs.ContainsKey("legere_" + s), "legere_" + s);
            Assert.False(Messages.EstStatutCode(s), s);
        }
        Assert.True(Messages.Erreurs.ContainsKey("legere_refuse"));
        Assert.Equal("legere_refuse", ActionsLegere.Cle("inattendu"));
        Assert.Equal("faux", ActionsLegere.Cle("faux"));          // statuts du code : message commun
        Assert.Equal("autre_action", ActionsLegere.Cle("autre_action"));
    }

    [Fact]
    public void Chaque_message_de_reussite_envoye_existe()
    {
        var cles = Regex.Matches(ActionsSource, @"""(legere_[a-z_]+)""").Select(m => m.Groups[1].Value).Where(c => c != "legere_refuse").Distinct().Order().ToList();
        Assert.Equal(["legere_agrement_enregistre", "legere_etat_change", "legere_fiche_modifiee", "legere_mise_a_niveau_annulee", "legere_service_regle"], cles);
        foreach (var c in cles) Assert.NotNull(Messages.Reussite(c));
    }

    [Fact]
    public void Les_listes_fermees_suivent_la_base()
    {
        var m = Regex.Match(Script("110_version_legere_socle.sql"), @"ck_officine_legere_etat CHECK \(etat IN \(([^)]*)\)");
        Assert.True(m.Success);
        Assert.Equal(Regex.Matches(m.Groups[1].Value, "'([a-z_]+)'").Select(x => x.Groups[1].Value), LegereLibelles.Etats.Select(e => e.Cle));
        Assert.Null(LegereLibelles.Parmi(LegereLibelles.Etats, "supprimee"));
        Assert.Equal("16", LegereLibelles.Wilaya("16"));
        Assert.Null(LegereLibelles.Wilaya("1"));
        Assert.Null(LegereLibelles.Wilaya("16&x=1"));
        Assert.Equal(12, LegereLibelles.Commune("12"));
        Assert.Null(LegereLibelles.Commune("-3"));
        Assert.Null(LegereLibelles.Commune("1 2"));
        Assert.True(LegereLibelles.Ouvert("ouvrir"));
        Assert.False(LegereLibelles.Ouvert("fermer"));
        Assert.Null(LegereLibelles.Ouvert("oui"));
        Assert.Equal("application_patient", LegereLibelles.Service("application_patient"));
        Assert.Null(LegereLibelles.Service("reseaux&erreur=x"));
        Assert.Null(LegereLibelles.Service("Reseaux"));
    }

    [Fact]
    public void Etat_d_un_service_pour_l_officine()
    {
        Assert.Equal("Ouvert", LegereLibelles.EtatService(true, true));
        Assert.Equal("Fermé pour cette officine", LegereLibelles.EtatService(true, false));
        Assert.Equal("En attente de l'ouverture générale", LegereLibelles.EtatService(false, true));
        Assert.Equal("Fermé", LegereLibelles.EtatService(false, false));
    }

    [Fact]
    public void Le_retour_garde_les_filtres_et_jamais_une_autre_adresse()
    {
        var id = Guid.Parse("0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10");
        Assert.Equal("/legeres?page=2&etat=active", ActionsLegere.ListeSans("/legeres?officine=x&rubrique=etat&page=2&etat=active&wilaya_fiche=16"));
        Assert.Equal("/legeres?page=1", ActionsLegere.ListeSans("/legeres?officine=x"));
        var ok = (Microsoft.AspNetCore.Http.HttpResults.RedirectHttpResult)ActionsLegere.Resultat($"/legeres?officine={id}&rubrique=etat&page=3&erreur=faux&s=ab", id, "ok", "etat", "legere_etat_change");
        Assert.Equal($"/legeres?page=3&officine={id}&rubrique=fiche&ok=legere_etat_change", ok.Url);
        var refus = (Microsoft.AspNetCore.Http.HttpResults.RedirectHttpResult)ActionsLegere.Resultat("https://ailleurs.example/legeres?x=1", id, "motif", "etat", "x");
        Assert.Equal($"/legeres?page=1&officine={id}&rubrique=etat&erreur=legere_motif", refus.Url);
    }

    [Fact]
    public void Navigation_sous_officines_et_fil_d_ariane()
    {
        var officines = Navigation.Editeur.Single(d => d.Cle == "officines");
        Assert.Contains(officines.Rubriques, e => e.Adresse == "legeres");   // rubrique du menu latéral (découpage du 2026-12-16)
        Assert.Contains(Navigation.Onglets(officines, "legeres"), e => e.Adresse == "legeres/services" && e.Court == "Services");
        Assert.Equal("officines", Navigation.DomaineEditeur("legeres/nouvelle")?.Cle);
        Assert.True(Navigation.MenuLateral(officines, "legeres"));
        var fil = Navigation.FilEditeur("legeres/nouvelle");
        Assert.Equal(["Officines", "Version légère", "Créer une officine légère"], fil.Select(m => m.Libelle));
        Assert.Equal("Créer une officine", Navigation.FilEditeur("officines/nouvelle")[^1].Libelle);
        Assert.Equal("N° d'agrément", Navigation.FilEditeur("officines/0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10/agrement")[^1].Libelle);
    }

    [Fact]
    public void Colonne_type_dans_la_liste_des_officines()
    {
        var a = Guid.NewGuid();
        var b = Guid.NewGuid();
        var c = Guid.NewGuid();
        var table = new TableEcran(["total", "id", "libelle", "etat", "en_retard"],
            [[3L, a, "A", "active", true], [3L, b, "B", "en_attente", true], [3L, c, "C", "active", false]], 3);
        var avec = Officines.AvecType(table, new Dictionary<Guid, string> { [a] = "equipee", [b] = "legere" });
        Assert.Equal(table.Colonnes, avec.Colonnes);   // aucune colonne de plus (défilement en largeur à 1 366 × 768)
        Assert.Equal("Active", Rubriques.Afficher("etat", avec.Valeur(avec.Lignes[0], "etat")));
        Assert.Equal(true, avec.Valeur(avec.Lignes[0], "en_retard"));
        Assert.Equal("Version légère", Rubriques.Afficher("etat", avec.Valeur(avec.Lignes[1], "etat")));
        Assert.Equal(false, avec.Valeur(avec.Lignes[1], "en_retard"));
        Assert.Equal("Active", Rubriques.Afficher("etat", avec.Valeur(avec.Lignes[2], "etat")));
        Assert.Equal(3, avec.Total);
    }

    [Fact]
    public void Une_officine_legere_n_offre_ni_nouveau_code_ni_revocation_dans_sa_fiche()
    {
        var page = Page("Officine.razor");
        Assert.Contains("@if (Legere)", page);
        Assert.Contains("else if (Choisie.Cle is \"resume\" or \"codes\"", page);
        Assert.Contains("OfficineIdentiteAsync", page);
    }

    [Fact]
    public void Aucun_texte_saisi_dans_l_adresse()
    {
        var source = ActionsSource;
        Assert.DoesNotContain("EscapeDataString", source);
        // Seuls des choix de listes fermées ou des identifiants lus partent dans l'adresse
        foreach (Match m in Regex.Matches(source, @"\{(f\[""[a-z_]+""\][^}]*)\}"))
            Assert.Fail("valeur saisie dans une adresse : " + m.Value);
    }
}
