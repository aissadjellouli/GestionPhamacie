using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Référentiels proposés par le central, lot RS3d (script central 051) : écran des écarts et proposition réservés au titulaire, refusés
/// à l'éditeur ; chaque statut de la proposition a un message à l'écran ; formulaire protégé (jeton anti-falsification, code).
/// </summary>
public class ReferentielsEcransTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Sql() => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "051_referentiels_ecarts.sql"));

    [Fact]
    public void Ecran_et_proposition_au_titulaire_seulement()
    {
        var id = Guid.NewGuid();
        foreach (var c in new[] { $"/mes-officines/{id}/referentiels", $"/actions/mes-officines/{id}/referentiel" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        Assert.Equal("/acces-refuse", ControleAcces.Redirection($"/actions/mes-officines/{id}/referentiels", S("titulaire")));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection($"/mes-officines/{id}/referentiel", S("titulaire")));
    }

    [Fact]
    public void Chaque_statut_de_la_proposition_a_un_message()
    {
        // Statuts de cloud_ecran_titulaire_proposer_referentiel (CASE … THEN '<statut>'), plus le refus d'ouverture
        var sql = Sql();
        var debut = sql.IndexOf("FUNCTION cloud_ecran_titulaire_proposer_referentiel", StringComparison.Ordinal);
        var fin = sql.IndexOf("$$;", debut, StringComparison.Ordinal);
        var statuts = Regex.Matches(sql[debut..fin], @"THEN '([a-z_]+)'").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Contains("refus_memorise", statuts);
        Assert.Contains("aucun_ecart", statuts);
        foreach (var s in statuts.Append("refuse"))
            Assert.NotNull(Messages.Erreur("referentiel_" + s));
        Assert.True(Messages.Succes.ContainsKey("referentiel_propose"));
        foreach (var s in new[] { "faux", "expire", "epuise", "aucun" }) Assert.NotNull(Messages.Erreur(s));
    }

    [Fact]
    public void Formulaire_protege_et_aucune_colonne_interdite()
    {
        var page = File.ReadAllText(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants", "Pages", "ReferentielsOfficine.razor"));
        Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<AntiforgeryToken />").Count);
        Assert.Contains("<ChampCode ", page);   // champ « code » et bouton « Envoyer un code » (design n° 6)
        // Colonnes rendues par les fonctions des écrans : jamais un nom interdit par le test SQL 031 (code, motif, nom, cible…)
        var sql = Sql();
        foreach (var f in new[] { "cloud_ecran_titulaire_referentiels", "cloud_ecran_titulaire_proposer_referentiel" })
        {
            var i = sql.IndexOf("FUNCTION " + f, StringComparison.Ordinal);
            var retour = sql[sql.IndexOf("RETURNS TABLE (", i, StringComparison.Ordinal)..sql.IndexOf(')', sql.IndexOf("RETURNS TABLE (", i, StringComparison.Ordinal))];
            foreach (var interdit in new[] { " code ", " motif ", " nom ", " cible ", " auteur ", " ligne ", " identifiant " })
                Assert.DoesNotContain(interdit, retour + " ");
        }
    }
}
