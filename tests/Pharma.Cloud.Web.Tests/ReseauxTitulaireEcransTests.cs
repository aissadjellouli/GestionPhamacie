using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Script central 056 : menu « Réseaux » du titulaire (page /reseaux, résumé des réseaux de chaque officine, liens directs) ; refusé à
/// l'éditeur ; lecture par la seule fonction cloud_ecran_titulaire_reseaux_resume ; accès par le seul droit « reseaux » (script 055).
/// </summary>
public class ReseauxTitulaireEcransTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Fichier(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), .. chemin]));

    [Fact]
    public void Page_des_reseaux_au_titulaire_seulement()
    {
        Assert.Null(ControleAcces.Redirection("/reseaux", S("titulaire")));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection("/reseaux", S("editeur")));
        Assert.Equal("/connexion", ControleAcces.Redirection("/reseaux", null));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection("/reseaux/autre", S("titulaire")));
    }

    [Fact]
    public void Lien_du_menu_du_titulaire_et_liens_directs_vers_chaque_ecran()
    {
        var menu = Fichier("src", "Pharma.Cloud.Web", "Composants", "Mise", "MiseEnPage.razor");
        var titulaire = menu[menu.IndexOf("Navigation des écrans du titulaire", StringComparison.Ordinal)..];
        Assert.Contains("href=\"reseaux\"", titulaire);
        var page = Fichier("src", "Pharma.Cloud.Web", "Composants", "Pages", "ReseauxTitulaire.razor");
        Assert.Contains("@page \"/reseaux\"", page);
        foreach (var cible in new[] { "/reseaux\")", "/charte\")", "/entraide\")", "/entraide-votes\")" })
            Assert.Contains(cible, page);
        // Sans droit : la ligne dit où l'accorder (jamais une page « Refusé »)
        Assert.Contains("Administration › Synchronisation › Accès à distance", page);
    }

    [Fact]
    public void Lecture_par_la_fonction_du_056_et_acces_par_le_droit_reseaux()
    {
        var depot = Fichier("src", "Pharma.Cloud.Web", "Donnees", "DepotEcrans.cs");
        Assert.Contains("cloud_ecran_titulaire_reseaux_resume($1)", depot);
        var sql = Fichier("database", "cloud", "056_resume_reseaux_titulaire.sql");
        Assert.Contains("('reseaux' = ANY (x.droits)) AS o_acces", sql);
        Assert.DoesNotContain("'ordres' = ANY", sql);
        Assert.Contains("cloud_ecran_titulaire(p_empreinte_jeton)", sql);
    }
}
