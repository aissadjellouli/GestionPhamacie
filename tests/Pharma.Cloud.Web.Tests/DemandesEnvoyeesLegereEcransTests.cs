using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Primitives;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// H2-5 (« go all H2 » du 2026-12-11, script central 126) : l'officine légère demande des produits à un confrère équipé relié et suit ses
/// demandes envoyées. Accès au titulaire seulement ; produits choisis dans le référentiel du central (n° seulement, jamais de texte libre) ;
/// sans code (Q2) ; demande en cours portée par l'adresse ; saisie gardée ; chaque statut a son message ; tableaux paginés côté base ;
/// annulation avec raison (ZoneTexte) ; wilaya jamais en code seul ; aucun style en ligne.
/// </summary>
public class DemandesEnvoyeesLegereEcransTests
{
    private static readonly Guid Officine = Guid.Parse("0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10");
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);
    private static string Source(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), "src", "Pharma.Cloud.Web", .. chemin]));
    private static string Demander => Source("Composants", "Pages", "DemanderConfrere.razor");
    private static string Envoyees => Source("Composants", "Pages", "DemandesEnvoyeesLegere.razor");
    private static string Actions => Source("Points", "ActionsDemandesEnvoyeesLegere.cs");
    private static string Sql => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "126_demandes_envoyees_officine_legere.sql"));

    [Fact]
    public void Pages_et_actions_au_titulaire_seulement()
    {
        foreach (var c in new[] { $"/mes-officines/{Officine:D}/demander", $"/mes-officines/{Officine:D}/demandes-envoyees",
                                  $"/actions/mes-officines/{Officine:D}/demande-envoyer", $"/actions/mes-officines/{Officine:D}/demande-envoyee-annuler",
                                  $"/actions/mes-officines/{Officine:D}/demande-envoyee-recue" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        Assert.Equal("Demander à un confrère", FilAriane.Construire($"mes-officines/{Officine:D}/demander", "Pharmacie L").Last().Libelle);
        Assert.Equal("Demandes envoyées", FilAriane.Construire($"mes-officines/{Officine:D}/demandes-envoyees", "Pharmacie L").Last().Libelle);
        Assert.Equal(3, Regex.Matches(Actions, @"if \(ctx\.Session\(\) is not \{ Editeur: false \}\) return Results\.Redirect\(""/acces-refuse""\);").Count);
        Assert.Contains("/demandes-envoyees\")\" title=\"Demandes envoyées à des confrères\">Envoyées</a>", Source("Composants", "Partages", "FicheLegereTitulaire.razor"));
        // Base : écrans seulement (aucun droit à l'API ni à PUBLIC)
        Assert.DoesNotContain("TO pharma_cloud_api", Sql);
    }

    [Fact]
    public void Sans_code_et_produits_du_referentiel_seulement()
    {
        Assert.DoesNotContain("ChampCode", Demander);
        Assert.DoesNotContain("ChampCode", Envoyees);
        Assert.DoesNotContain("EmpreinteAction", Actions);
        Assert.DoesNotContain("cloud_ecran_controler_code", Sql);
        Assert.Equal("""[{"produit":12,"quantite":3},{"produit":45,"quantite":1}]""", ActionsDemandesEnvoyeesLegere.Json([(12, 3), (45, 1)]));
        // La base exclut psychotropes, stupéfiants et retirés de la recherche et les refuse à l'envoi
        Assert.Contains("'psychotrope'", Sql);
        Assert.Contains("'retire'", Sql);
    }

    [Fact]
    public void Demande_en_cours_portee_par_l_adresse()
    {
        Assert.Equal([(12L, 3), (45L, 1)], ActionsDemandesEnvoyeesLegere.Panier("12-3.45-1"));
        Assert.Equal([(12L, 3)], ActionsDemandesEnvoyeesLegere.Panier("12-3.12-5.x-1.7-0.8-1000.-1-2.9"));
        Assert.Empty(ActionsDemandesEnvoyeesLegere.Panier(null));
        var vingt = string.Join('.', Enumerable.Range(1, 25).Select(i => $"{i}-1"));
        Assert.Equal(ActionsDemandesEnvoyeesLegere.ProduitsMax, ActionsDemandesEnvoyeesLegere.Panier(vingt).Count);
        Assert.Equal("12-3.45-1", ActionsDemandesEnvoyeesLegere.Texte([(12, 3), (45, 1)]));
    }

    [Fact]
    public void Lignes_du_formulaire_controlees()
    {
        static FormCollection F(params (string, string[])[] champs) => new(champs.ToDictionary(c => c.Item1, c => new StringValues(c.Item2)));
        Assert.Equal([(12L, 3), (45L, 1)], ActionsDemandesEnvoyeesLegere.LignesSaisies(F(("p", ["12", "45"]), ("q12", ["3"]), ("q45", [" 1 "]))));
        Assert.Null(ActionsDemandesEnvoyeesLegere.LignesSaisies(F()));
        Assert.Null(ActionsDemandesEnvoyeesLegere.LignesSaisies(F(("p", ["12"]))));
        Assert.Null(ActionsDemandesEnvoyeesLegere.LignesSaisies(F(("p", ["12"]), ("q12", ["0"]))));
        Assert.Null(ActionsDemandesEnvoyeesLegere.LignesSaisies(F(("p", ["12"]), ("q12", ["1000"]))));
        Assert.Null(ActionsDemandesEnvoyeesLegere.LignesSaisies(F(("p", ["12", "12"]), ("q12", ["1"]))));
        Assert.Null(ActionsDemandesEnvoyeesLegere.LignesSaisies(F(("p", ["Doliprane"]), ("qDoliprane", ["1"]))));
    }

    [Fact]
    public void Saisie_gardee_apres_un_refus()
    {
        Assert.Contains("Saisie.Choisi(FEnvoyer, \"confrere\", cle)", Demander);
        Assert.Contains("Saisie.Choisi(FEnvoyer, \"patient\", \"attend\")", Demander);
        Assert.Contains("Saisie.Texte(FEnvoyer, $\"q{pid}\")", Demander);
        Assert.Contains("<input type=\"hidden\" name=\"formulaire\" value=\"@FEnvoyer\" />", Demander);
        Assert.Contains("?l={Texte(panier)}&erreur={Cle(statut)}", Actions);
        Assert.Contains("Valeur=\"@Saisie.Texte(FAnnuler, \"raison\")\"", Envoyees);
        Assert.Contains("<input type=\"hidden\" name=\"formulaire\" value=\"@FAnnuler\" />", Envoyees);
    }

    [Fact]
    public void Chaque_statut_a_son_message_et_etats_identiques_a_la_base()
    {
        foreach (var s in new[] { "refuse", "service", "destinataire", "relation", "lignes", "psychotrope", "retire", "patient", "limite", "ouvertes",
                                  "inconnue", "fige", "raison" })
        {
            Assert.Equal("demande_envoyee_" + s, ActionsDemandesEnvoyeesLegere.Cle(s));
            Assert.Contains($"'{s}'", Sql);
        }
        Assert.Equal("demande_envoyee_quantites", ActionsDemandesEnvoyeesLegere.Cle("quantites"));
        Assert.Equal("demande_envoyee_refuse", ActionsDemandesEnvoyeesLegere.Cle("inattendu"));
        foreach (var ok in new[] { "demande_envoyee", "demande_envoyee_annulee", "demande_envoyee_recue" })
            Assert.NotNull(Messages.Reussite(ok));
        Assert.Equal(["envoyee", "acceptee", "remise", "recue", "refusee", "annulee", "expiree"], ActionsDemandesEnvoyeesLegere.Etats.Select(e => e.Cle));
        Assert.Equal(("Remise", "attention"), (ActionsDemandesEnvoyeesLegere.Libelle("remise"), ActionsDemandesEnvoyeesLegere.Pastille("remise")));
    }

    [Fact]
    public void Remise_lue_avec_ses_lots()
    {
        var r = ActionsDemandesEnvoyeesLegere.Remise("""[{"rang":1,"lot":"L1","peremption":"2027-06-30","quantite":3}]""");
        Assert.Equal([new ActionsDemandesEnvoyeesLegere.LotRemis(1, "L1", "30/06/2027", 3)], r);
        Assert.Empty(ActionsDemandesEnvoyeesLegere.Remise("pas du json"));
        Assert.Empty(ActionsDemandesEnvoyeesLegere.Remise(null));
    }

    [Fact]
    public void Tableaux_pagines_cote_base_annulation_en_zone_de_texte_wilaya_avec_son_nom_aucun_style()
    {
        Assert.Single(Regex.Matches(Demander, "<PaginationEcran "));
        Assert.Single(Regex.Matches(Envoyees, "<PaginationEcran "));
        Assert.Contains("Depot.TitulaireLegereProduitsAsync(jeton, Id, t, PageCourante, Taille, ct)", Demander);
        Assert.Contains("Depot.TitulaireLegereDemandesEnvoyeesAsync(jeton, Id, Etat, PageCourante, Taille, ct)", Envoyees);
        Assert.Contains("<ZoneTexte Id=\"raison-annulation\" Nom=\"raison\" Min=\"3\" Max=\"200\"", Envoyees);
        Assert.Single(Regex.Matches(Envoyees, "<FenetreFiche "));
        Assert.Contains("$\"{code} · {nom}\"", Demander);
        Assert.Contains("$\"{code} · {nom}\"", Envoyees);
        Assert.DoesNotContain("style=", Demander);
        Assert.DoesNotContain("style=", Envoyees);
        var depot = Source("Donnees", "DepotEcrans.cs");
        foreach (var f in new[] { "produits", "produits_choisis", "demande_envoyer", "demandes_envoyees", "demande_annuler", "demande_recue" })
            Assert.Contains($"cloud_ecran_titulaire_legere_{f}(", depot);
    }
}
