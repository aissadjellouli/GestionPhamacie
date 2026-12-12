using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// H2-1 (« go all H2 » du 2026-12-11, script central 121) : page « Mises en relation » du titulaire d'une officine légère ; accepter (code
/// « relation »), refuser (sans code), retirer (code « relation ») ; actions au titulaire seulement ; chaque statut de la base a son message ;
/// wilaya jamais en code seul ; aucun style en ligne ; filtre d'état identique à la base.
/// </summary>
public class RelationsLegereEcransTests
{
    private static readonly Guid Officine = Guid.Parse("0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10");
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);
    private static string Source(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), "src", "Pharma.Cloud.Web", .. chemin]));
    private static string Page => Source("Composants", "Pages", "RelationsLegere.razor");
    private static string Actions => Source("Points", "ActionsRelations.cs");

    [Fact]
    public void Page_et_actions_au_titulaire_seulement()
    {
        foreach (var c in new[] { $"/mes-officines/{Officine:D}/relations", $"/actions/mes-officines/{Officine:D}/relation-repondre",
                     $"/actions/mes-officines/{Officine:D}/relation-retirer" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        Assert.Equal(2, Regex.Matches(Actions, @"ctx\.Session\(\) is not \{ Editeur: false \}\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Contains("ActionsRelations.Mapper(g);", Source("Points", "ActionsEcrans.cs"));
    }

    [Fact]
    public void Accepter_et_retirer_demandent_le_code_relation_refuser_non()
    {
        Assert.NotNull(ActionsCode.Trouver(ActionsCode.Relation));
        Assert.Equal("action", ActionsCode.ObjetBase(ActionsCode.Relation));
        Assert.Equal(2, Regex.Matches(Actions, @"\.RequireRateLimiting\(""code""\)").Count);
        Assert.Contains("accepte == true ? codes.EmpreinteAction(ActionsCode.Relation, code) : null", Actions);
        Assert.Single(Regex.Matches(Actions, @"codes\.EmpreinteAction\(ActionsCode\.Relation, code\), id, r,"));
        Assert.Equal(2, Regex.Matches(Page, @"<ChampCode Action=""relation""").Count);
        // Un seul champ « retour » par formulaire (régression du 2026-12-10)
        foreach (Match f in Regex.Matches(Page, @"<form\b.*?</form>", RegexOptions.Singleline))
            Assert.True(Regex.Matches(f.Value, @"name=""retour""").Count + Regex.Matches(f.Value, "<ChampCode ").Count <= 1);
    }

    [Fact]
    public void Chaque_statut_de_la_base_a_son_message()
    {
        foreach (var s in new[] { "refuse", "service", "inconnue", "fige", "choix" })
            Assert.Equal("relation_" + s, ActionsRelations.Cle(s));
        Assert.Equal("relation_refuse", ActionsRelations.Cle("inattendu"));
        Assert.Equal("faux", ActionsRelations.Cle("faux"));
        foreach (var ok in new[] { "relation_acceptee", "relation_refusee", "relation_retiree" })
            Assert.NotNull(Messages.Reussite(ok));
    }

    [Fact]
    public void Filtre_d_etat_identique_a_la_base_et_adresse_de_retour_sans_la_relation()
    {
        Assert.Equal(["demandee", "acceptee", "refusee", "retiree"], ActionsRelations.Etats.Select(e => e.Cle));
        var sql = File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "121_relations_officine_legere.sql"));
        Assert.Contains("etat IN ('demandee', 'acceptee', 'refusee', 'retiree')", sql);
        Assert.Equal("/x?page=2&etat=acceptee", ActionsRelations.SansRelation("/x?relation=0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10&page=2&etat=acceptee"));
        Assert.Equal("/x?page=1", ActionsRelations.SansRelation("/x?relation=1"));
    }

    [Fact]
    public void Wilaya_avec_son_nom_aucun_style_en_ligne_fil_d_ariane_et_lien_depuis_la_fiche()
    {
        Assert.Contains("$\"{code} · {nom}\"", Page);
        Assert.DoesNotContain("style=", Page);
        Assert.DoesNotContain("style=", Actions);
        Assert.Equal("Mises en relation", FilAriane.Construire($"mes-officines/{Officine:D}/relations", "Pharmacie L").Last().Libelle);
        Assert.Contains("/relations\")\" title=\"Mises en relation avec des confrères\">Mises en relation</a>", Source("Composants", "Partages", "FicheLegereTitulaire.razor"));
    }
}
