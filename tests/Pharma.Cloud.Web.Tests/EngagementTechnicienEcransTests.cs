using System.Text.RegularExpressions;
using Npgsql;
using Pharma.Cloud.Web.Composants.Pages;
using Pharma.Cloud.Web.Composants.Partages;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Lot « export », scripts centraux 132 et 133 : engagement de confidentialité du technicien (acceptation liée à l'empreinte du texte exact, loi 26-02),
/// bandeau de la nomenclature du mois sur l'accueil de l'éditeur. Accès (technicien seulement pour l'engagement), un message pour chaque statut de la
/// base, formulaires gardés, affichage du texte brut, parcours sur une base jetable.
/// </summary>
public class EngagementTechnicienEcransTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);
    private static string Racine(params string[] chemin) => Path.Combine([Depot.Racine(), .. chemin]);
    private static string Source(params string[] chemin) => File.ReadAllText(Racine(["src", "Pharma.Cloud.Web", .. chemin]));
    private static string Script132 => File.ReadAllText(Racine("database", "migration", "cloud", "132_engagement_confidentialite_intervenant.sql"));
    private static readonly string[] Actions = ["/actions/interventions/engagement", "/actions/interventions/engagement-apercu"];

    [Fact]
    public void Les_actions_de_l_engagement_sont_pour_le_technicien_seulement()
    {
        foreach (var c in Actions)
        {
            Assert.Null(ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
    }

    [Fact]
    public void Chaque_action_est_mappee_verifie_la_session_et_limite_le_debit()
    {
        var source = Source("Points", "ActionsEngagementTechnicien.cs");
        var posts = Regex.Matches(source, @"MapPost\(""(/[^""]+)""").Select(m => "/actions" + m.Groups[1].Value).Order();
        Assert.Equal(Actions.Order(), posts);
        Assert.Contains("ActionsEngagementTechnicien.Mapper(g);", Source("Points", "ActionsEcrans.cs"));
        Assert.Equal(2, Regex.Matches(source, @"ctx\.Session\(\) is not \{ Technicien: true \}\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Equal(2, Regex.Matches(source, @"\.RequireRateLimiting\(""code""\)").Count);
        // La case est exigée par le serveur, pas seulement par le navigateur ; l'adresse du client accompagne l'acceptation
        Assert.Contains("accepte != \"oui\"", source);
        Assert.Contains("ctx.Connection.RemoteIpAddress", source);
    }

    [Fact]
    public void Les_formulaires_ont_leur_jeton_des_champs_gardables_et_aucun_style_en_ligne()
    {
        var page = Source("Composants", "Pages", "InterventionsTechnicien.razor");
        Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<AntiforgeryToken />").Count);
        Assert.Contains("action=\"actions/interventions/engagement-apercu\"", page);
        Assert.Contains("action=\"actions/interventions/engagement\"", page);
        foreach (Match m in Regex.Matches(page, @"<(?:input|select|textarea)\b[^>]*\bname=""([^""@]+)"""))
            if (m.Groups[1].Value is not ("code" or "retour" or "formulaire" or "action"))
                Assert.True(SaisiesGardees.Gardable(m.Groups[1].Value), m.Groups[1].Value);
        Assert.True(SaisiesGardees.FormulaireValide(ActionsEngagementTechnicien.FormulaireApercu));
        Assert.True(SaisiesGardees.FormulaireValide(ActionsEngagementTechnicien.FormulaireAccepter));
        // La société saisie revient après le refus ou l'aperçu (jamais dans l'adresse)
        Assert.Contains("ok is \"code_envoye\" or \"engagement_apercu\"", Source("Points", "ActionsEcrans.cs"));
        foreach (var p in new[] { page, Source("Composants", "Partages", "TexteEngagementAffiche.razor"), Source("Composants", "Pages", "Officines.razor") })
        {
            Assert.DoesNotContain("style=\"", p);
            Assert.DoesNotContain("@onclick", p);
        }
    }

    [Theory]
    [InlineData("version")]
    [InlineData("societe")]
    [InlineData("texte_change")]
    [InlineData("aucune")]
    public void Chaque_statut_de_la_base_a_son_message(string statut)
    {
        Assert.True(Messages.Erreurs.ContainsKey("engagement_" + statut), statut);
        Assert.Equal("engagement_" + statut, ActionsEngagementTechnicien.Cle(statut));
        Assert.Contains($"'{statut}'", Script132);
    }

    [Fact]
    public void Un_statut_inconnu_et_les_cas_de_l_ecran_ont_un_message()
    {
        Assert.Equal("engagement_refuse", ActionsEngagementTechnicien.Cle("zzz"));
        Assert.Equal("engagement_refuse", ActionsEngagementTechnicien.Cle(null));
        Assert.NotNull(Messages.Erreur("engagement_case"));
        Assert.NotNull(Messages.Erreur("engagement_refuse"));
        Assert.NotNull(Messages.Reussite("engagement_accepte"));
        // Affectation refusée par la base : message clair sur l'écran de l'éditeur
        Assert.NotNull(Messages.Erreur("matinter_engagement"));
        Assert.Contains("'engagement'", Script132);
    }

    [Fact]
    public void Le_technicien_a_une_session_sans_controle_pour_l_engagement_et_avec_controle_pour_le_reste()
    {
        var s = Script132;
        Assert.Contains("CREATE OR REPLACE FUNCTION cloud_ecran_technicien_session(", s);
        foreach (var f in new[] { "cloud_ecran_techengagement_etat", "cloud_ecran_techengagement_texte", "cloud_ecran_techengagement_accepter" })
        {
            var debut = s.IndexOf("CREATE OR REPLACE FUNCTION " + f + "(", StringComparison.Ordinal);
            Assert.True(debut > 0, f);
            Assert.Contains("cloud_ecran_technicien_session(p_empreinte_jeton)", s[debut..s.IndexOf("END $$;", debut, StringComparison.Ordinal)]);
        }
        Assert.Contains("NOT cloud_engagement_a_jour(v.compte_id)", s);
    }

    [Fact]
    public void Le_texte_brut_est_decoupe_en_titre_paragraphes_et_listes_sans_html()
    {
        var blocs = TexteEngagementAffiche.Decouper("Titre\n\nPremier paragraphe :\n- un\n- deux\n\n<b>Second</b>\r\n- trois\n");
        Assert.Collection(blocs,
            b => Assert.True(b.Titre && b.Lignes[0] == "Titre"),
            b => Assert.True(!b.Titre && !b.Liste && b.Lignes[0] == "Premier paragraphe :"),
            b => Assert.Equal(["un", "deux"], b.Lignes),
            b => Assert.Equal("<b>Second</b>", b.Lignes[0]),
            b => Assert.Equal(["trois"], b.Lignes));
        Assert.Empty(TexteEngagementAffiche.Decouper(" \n\n "));
    }

    [Fact]
    public void Le_technicien_voit_la_version_la_date_et_l_empreinte_acceptees_et_peut_relire_le_texte()
    {
        var page = Source("Composants", "Pages", "InterventionsTechnicien.razor");
        foreach (var champ in new[] { "acceptee_version", "acceptee_le", "acceptee_empreinte", "acceptee_texte", "acceptee_societe" })
            Assert.Contains($"E(\"{champ}\")", page);
        Assert.Contains("J'ai lu et j'accepte cet engagement", page);
        // Rien d'autre que l'engagement tant qu'il n'est pas accepté : les interventions ne sont lues qu'après
        Assert.True(page.IndexOf("if (!AJour)", StringComparison.Ordinal) < page.IndexOf("Depot.TechInterAsync", StringComparison.Ordinal));
        Assert.Contains("Depot.TechEngagementEtatAsync", page);
    }

    [Fact]
    public void L_editeur_voit_pour_chaque_technicien_la_version_et_la_date_acceptees()
    {
        var t = new TableEcran(["id", "nom", "version_en_vigueur", "acceptee_version", "acceptee_le", "a_jour"],
            [[Guid.NewGuid(), "A", 2, 2, new DateTime(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc), true],
             [Guid.NewGuid(), "B", 2, 1, new DateTime(2026, 12, 1, 10, 0, 0, DateTimeKind.Utc), false],
             [Guid.NewGuid(), "C", 2, null, null, false]], 3);
        Assert.StartsWith("engagement v2 accepté le", MaterielInterventions.Engagement(t, t.Lignes[0]));
        Assert.Equal("engagement : v1 acceptée, v2 à accepter", MaterielInterventions.Engagement(t, t.Lignes[1]));
        Assert.Equal("engagement non accepté", MaterielInterventions.Engagement(t, t.Lignes[2]));
    }

    // ------------------------------------------------------------------ nomenclature du mois (bandeau de l'éditeur)

    [Fact]
    public void Le_mois_du_bandeau_s_ecrit_en_lettres()
    {
        Assert.Equal("décembre 2026", Officines.MoisTexte(new DateOnly(2026, 12, 1)));
        Assert.Equal("décembre 2026", Officines.MoisTexte(new DateTime(2026, 12, 1)));
        Assert.Equal("ce mois-ci", Officines.MoisTexte(null));
        var page = Source("Composants", "Pages", "Officines.razor");
        Assert.Contains("Depot.NomenclatureRappelAsync", page);
        Assert.Contains("\"deposee\") is false", page);
    }

    [FactBaseCentrale]
    public async Task Base_bandeau_de_la_nomenclature_pour_l_editeur_seulement()
    {
        using var b = BaseCentraleJetable.Creer();
        Assert.NotNull(b);
        var (editeur, jeton) = await Connecter(b, "editeur.nomenclature", "editeur");
        var (titulaire, jetonT) = await Connecter(b, "titulaire.nomenclature", "titulaire");
        var ct = CancellationToken.None;
        var t = await editeur.NomenclatureRappelAsync(jeton, ct);
        Assert.Single(t.Lignes);
        Assert.Equal(false, t.Valeur(t.Lignes[0], "deposee"));
        await b.ExecuterAsync("INSERT INTO referentiel_fichier (nature, libelle, fichier, contenu, empreinte, octets, auteur) VALUES ('nomenclature', 'Du mois', 'm.xlsx', '\\x504b0304'::bytea, repeat('f', 64), 4, 'tests')");
        t = await editeur.NomenclatureRappelAsync(jeton, ct);
        Assert.Equal(true, t.Valeur(t.Lignes[0], "deposee"));
        var refus = await Assert.ThrowsAsync<PostgresException>(() => titulaire.NomenclatureRappelAsync(jetonT, ct));
        Assert.Equal("42501", refus.SqlState);
    }

    private static async Task<(DepotEcrans Depot, string Empreinte)> Connecter(BaseCentraleJetable b, string identifiant, string role)
    {
        await b.ExecuterAsync($"SELECT cloud_compte_distant_creer('{identifiant}', 'Compte {identifiant}', '{role}', $1, NULL, 'm@exemple.invalid', 'tests')",
            BCrypt.Net.BCrypt.HashPassword("Essai-Mot-De-Passe-132", 12));
        await b.ExecuterAsync($"UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant = '{identifiant}'");
        var depot = new DepotEcrans(NpgsqlDataSource.Create(b.ConnexionEcrans));
        var ct = CancellationToken.None;
        var codes = new Codes.CodesSecondFacteur();
        var (compte, _) = await depot.DebutConnexionAsync(identifiant, ct);
        var j1 = Jetons.Nouveau();
        await depot.FinConnexionAsync(compte, true, Jetons.Empreinte(j1), ct);
        await depot.CreerCodeAsync(Jetons.Empreinte(j1), "connexion", codes.Empreinte("connexion", "111111")!, "fichier", null, ct);
        var j2 = Jetons.Nouveau();
        Assert.Equal(("ok", "ouverte"), await depot.ValiderCodeConnexionAsync(Jetons.Empreinte(j1), codes.Empreinte("connexion", "111111"), Jetons.Empreinte(j2), ct));
        return (depot, Jetons.Empreinte(j2));
    }
}
