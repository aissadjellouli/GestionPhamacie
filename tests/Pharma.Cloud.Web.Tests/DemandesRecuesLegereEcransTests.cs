using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Pharma.Cloud.Web.Composants.Partages;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// H2-2 (« go all H2 » du 2026-12-11, script central 122) : page « Demandes reçues de confrères » du titulaire d'une officine légère ;
/// réponse sans code (Q2) ; quantités saisies mises en forme pour la base ; raisons de refus lues dans la base ; compteur lu hors du contrôle
/// d'accès (session non prolongée) ; chaque statut a son message ; wilaya jamais en code seul ; aucun style en ligne ; bandeau hors du flux.
/// </summary>
public class DemandesRecuesLegereEcransTests
{
    private static readonly Guid Officine = Guid.Parse("0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10");
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);
    private static string Source(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), "src", "Pharma.Cloud.Web", .. chemin]));
    private static string Page => Source("Composants", "Pages", "DemandesRecuesLegere.razor");
    private static string Actions => Source("Points", "ActionsDemandesRecues.cs");
    private static string Sql => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "122_reponse_officine_legere.sql"));

    [Fact]
    public void Page_et_action_au_titulaire_seulement()
    {
        foreach (var c in new[] { $"/mes-officines/{Officine:D}/demandes-recues", $"/actions/mes-officines/{Officine:D}/demande-repondre" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        // Réponse (H2-2) et remise (H2-3) : titulaire seulement
        Assert.Equal(2, Regex.Matches(Actions, @"ctx\.Session\(\) is not \{ Editeur: false \}\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Contains("ActionsDemandesRecues.Mapper(g);", Source("Points", "ActionsEcrans.cs"));
        Assert.Contains("ActionsDemandesRecues.MapperCompteur(app);", Source("Points", "ActionsEcrans.cs"));
    }

    [Fact]
    public void Reponse_sans_code_Q2()
    {
        // Le seul champ de code de la page est celui de la remise (H2-3, action « echange ») ; la réponse n'en a pas
        Assert.Single(Regex.Matches(Page, "<ChampCode "));
        Assert.Contains("<ChampCode Action=\"echange\"", Page);
        var repondre = Regex.Match(Actions, @"demande-repondre"".*?\}\);", RegexOptions.Singleline).Value;
        Assert.NotEmpty(repondre);
        Assert.DoesNotContain("EmpreinteAction", repondre);
        Assert.Contains("p_accepte boolean,\n    p_raison text, p_autre text, p_quantites jsonb) RETURNS text", Sql.Replace("\r\n", "\n"));
        Assert.DoesNotContain("cloud_ecran_controler_code", Sql);
    }

    [Fact]
    public void Compteur_lu_hors_du_controle_d_acces_sans_prolonger_la_session()
    {
        Assert.True(ActionsDemandesRecues.EstCompteur($"/mes-officines/{Officine:D}/demandes-recues/compteur", out var o));
        Assert.Equal(Officine, o);
        Assert.False(ActionsDemandesRecues.EstCompteur($"/mes-officines/{Officine:D}/demandes-recues", out _));
        Assert.False(ActionsDemandesRecues.EstCompteur($"/mes-officines/pas-un-guid/demandes-recues/compteur", out _));
        Assert.False(ActionsDemandesRecues.EstCompteur($"/officines/{Officine:D}/demandes-recues/compteur", out _));
        // Le contrôle d'accès (qui prolonge la session) n'est pas appelé pour le compteur ; la base revérifie la session sans la prolonger
        var controle = Source("Securite", "SessionsEcrans.cs");
        Assert.True(controle.IndexOf("ActionsDemandesRecues.EstCompteur", StringComparison.Ordinal) < controle.IndexOf(".SessionAsync(empreinte", StringComparison.Ordinal));
        Assert.Contains(".RequireRateLimiting(\"compteur\")", Actions);
        Assert.Contains("o.AddPolicy(\"compteur\"", Source("ServeurEcrans.cs"));
        Assert.DoesNotContain("UPDATE session_distante", Regex.Match(Sql, @"FUNCTION cloud_ecran_titulaire_legere_demandes_compteur.*?END \$\$;", RegexOptions.Singleline).Value);
        Assert.DoesNotContain("journaliser", Regex.Match(Sql, @"FUNCTION cloud_ecran_titulaire_legere_demandes_compteur.*?END \$\$;", RegexOptions.Singleline).Value);
    }

    [Fact]
    public void Quantites_saisies_mises_en_forme_pour_la_base()
    {
        static IFormCollection F(params (string, string)[] v) => new FormCollection(v.ToDictionary(x => x.Item1, x => new StringValues(x.Item2)));
        Assert.Equal("[{\"rang\":1,\"quantite\":2},{\"rang\":2,\"quantite\":0}]", ActionsDemandesRecues.Quantites(F(("q1", "2"), ("q2", " 0 ")), 2));
        Assert.Null(ActionsDemandesRecues.Quantites(F(("q1", "2")), 2));
        Assert.Null(ActionsDemandesRecues.Quantites(F(("q1", "-1")), 1));
        Assert.Null(ActionsDemandesRecues.Quantites(F(("q1", "1000")), 1));
        Assert.Null(ActionsDemandesRecues.Quantites(F(("q1", "2,5")), 1));
        Assert.Null(ActionsDemandesRecues.Quantites(F(), 0));
        Assert.Null(ActionsDemandesRecues.Quantites(F(), 21));
    }

    [Fact]
    public void Lignes_et_quantites_accordees_lues_dans_le_json_de_la_base()
    {
        var lignes = ActionsDemandesRecues.Lignes("[{\"rang\": 1, \"produit\": \"DOLIPRANE\", \"num_enregistrement\": \"N-1\", \"code_barre\": null, \"quantite\": 3}]");
        Assert.Equal(new ActionsDemandesRecues.Ligne(1, "DOLIPRANE", "N-1", null, 3), Assert.Single(lignes));
        Assert.Empty(ActionsDemandesRecues.Lignes(null));
        Assert.Empty(ActionsDemandesRecues.Lignes("pas du json"));
        Assert.Equal(2, ActionsDemandesRecues.Accordees("[{\"rang\": 1, \"quantite\": 2}]")[1]);
        Assert.Empty(ActionsDemandesRecues.Accordees(null));
    }

    [Fact]
    public void Chaque_statut_de_la_base_a_son_message()
    {
        foreach (var s in new[] { "refuse", "inconnue", "service", "expiree", "fige", "relation", "choix", "raison", "quantites" })
        {
            Assert.Equal("demande_recue_" + s, ActionsDemandesRecues.Cle(s));
            Assert.Contains($"'{s}'", Sql);
        }
        Assert.Equal("demande_recue_refuse", ActionsDemandesRecues.Cle("inattendu"));
        foreach (var ok in new[] { "demande_recue_acceptee", "demande_recue_refusee" })
            Assert.NotNull(Messages.Reussite(ok));
    }

    [Fact]
    public void Filtre_d_etat_et_raisons_de_refus_identiques_a_la_base()
    {
        var sql109 = File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "109_demandes_entre_officines.sql"));
        Assert.Contains("etat IN ('envoyee', 'acceptee', 'refusee', 'remise', 'annulee', 'expiree', 'recue')", sql109);
        Assert.Equal(["acceptee", "annulee", "envoyee", "expiree", "recue", "refusee", "remise"], ActionsDemandesRecues.Etats.Select(e => e.Cle).Order());
        // Raisons de refus : même liste fixe que la base (le serveur web ne lit que des fonctions cloud_ecran_*)
        Assert.Contains("VALUES " + string.Join(", ", ActionsDemandesRecues.RaisonsRefus.Select(r => $"('{r.Cle}', '{r.Libelle}')")), Regex.Replace(Sql, @"\s+", " "));
        Assert.Contains("ActionsDemandesRecues.RaisonsRefus", Page);
        Assert.Contains("name=\"raison\"", Page);
        Assert.Contains("<ZoneTexte Id=\"raison-autre\" Nom=\"autre\" Max=\"200\" />", Page);
    }

    [Fact]
    public void Wilaya_avec_son_nom_aucun_style_en_ligne_fil_d_ariane_lien_et_bandeau()
    {
        Assert.Contains("$\"{code} · {nom}\"", Page);
        foreach (var s in new[] { Page, Actions, Source("Composants", "Partages", "AlerteDemandesLegere.razor") })
            Assert.DoesNotContain("style=", s);
        Assert.Equal("Demandes reçues de confrères", FilAriane.Construire($"mes-officines/{Officine:D}/demandes-recues", "Pharmacie L").Last().Libelle);
        Assert.Contains("/demandes-recues\")\" title=\"Demandes reçues de confrères\">Demandes reçues</a>", Source("Composants", "Partages", "FicheLegereTitulaire.razor"));
        // Bandeau flottant : hors du flux de la page (jamais de défilement), même texte côté serveur et côté script
        Assert.Matches(@"\.alerte-demandes \{ position: fixed;", Source("wwwroot", "css", "app.css"));
        Assert.Equal("1 demande de confrère à traiter", AlerteDemandesLegere.Texte(1));
        Assert.Equal("3 demandes de confrères à traiter", AlerteDemandesLegere.Texte(3));
        var js = Source("wwwroot", "js", "ecrans.js");
        Assert.Contains("\"1 demande de confrère à traiter\" : n + \" demandes de confrères à traiter\"", js);
        Assert.Contains("r.status === 401", js);
    }

    [Fact]
    public void Aucune_donnee_du_patient_ni_stock_dans_la_liste()
    {
        var liste = Regex.Match(Sql, @"FUNCTION cloud_ecran_titulaire_legere_demandes\(.*?END \$\$;", RegexOptions.Singleline).Value;
        Assert.DoesNotContain("patient_id", liste);
        Assert.DoesNotContain("stock", liste, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("prix", liste, StringComparison.OrdinalIgnoreCase);
    }
}
