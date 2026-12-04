using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Script central 052 : écrans de l'éditeur « Noms refusés » (décision N1) et « Référence des référentiels » (décision R5) réservés à
/// l'éditeur ; chaque statut des fonctions du 052 a un message ; formulaires protégés ; catégories identiques à la base.
/// </summary>
public class ReseauEditeurEcransTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Sql() => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "052_ecrans_editeur_reseau.sql"));

    [Fact]
    public void Ecrans_et_actions_de_l_editeur_seulement()
    {
        foreach (var c in new[] { "/noms-refuses", "/reference-referentiels", "/actions/noms-refuses/ajouter", "/actions/noms-refuses/retirer",
                                  "/actions/reference/publier" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
    }

    [Fact]
    public void Chaque_statut_du_052_a_un_message()
    {
        // Statuts rendus par les fonctions d'action (CASE … THEN '<statut>')
        var statuts = Regex.Matches(Sql(), @"THEN '([a-z_]+)'").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Contains("existe", statuts);
        Assert.Contains("source", statuts);
        foreach (var s in statuts.Where(s => s != "source"))
            Assert.NotNull(Messages.Erreur("nomrefuse_" + s));
        Assert.NotNull(Messages.Erreur("reference_source"));
        foreach (var s in new[] { "nomrefuse_refuse", "reference_refuse" }) Assert.NotNull(Messages.Erreur(s));
        foreach (var s in new[] { "nomrefuse_ajoute", "nomrefuse_retire", "reference_publiee" }) Assert.True(Messages.Succes.ContainsKey(s), s);
        // Code de confirmation et statut inconnu : messages existants
        Assert.Equal("faux", ActionsReseauEditeur.Cle("nomrefuse_", "faux"));
        Assert.Equal("reference_refuse", ActionsReseauEditeur.Cle("reference_", "imprevu"));
    }

    [Fact]
    public void Categories_identiques_a_la_base_et_formulaires_proteges()
    {
        var cles = string.Join(", ", ActionsReseauEditeur.Categories.Select(c => $"'{c.Cle}'"));
        Assert.Contains($"categorie IN ({cles})", Sql());
        var racine = Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants", "Pages");
        foreach (var page in new[] { "NomsRefuses.razor", "ReferenceReferentiels.razor" })
        {
            var texte = File.ReadAllText(Path.Combine(racine, page));
            Assert.Equal(Regex.Matches(texte, "<form method=\"post\"").Count, Regex.Matches(texte, "<AntiforgeryToken />").Count);
            Assert.Contains("<ChampCode ", texte);   // champ « code » et bouton « Envoyer un code » (design n° 6)
        }
        // Refonte du central (lot 2) : écrans proposés par le menu latéral du domaine « Réseaux » de l'éditeur
        var reseaux = Pharma.Cloud.Web.Donnees.Navigation.Editeur.Single(d => d.Cle == "reseaux").Rubriques.Select(r => r.Adresse);
        Assert.Contains("noms-refuses", reseaux);
        Assert.Contains("reference-referentiels", reseaux);
    }
}
