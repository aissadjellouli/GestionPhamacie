using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Script central 062 (lot RS4) : écran de l'ÉDITEUR « Recherche dans les réseaux » (interrupteur « RS4 activé », faux par défaut) réservé
/// à l'éditeur ; chaque statut de la fonction de changement a un message ; formulaire protégé, code de confirmation, menu.
/// </summary>
public class RechercheReseauxEditeurTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Sql() => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "062_reseau_rs4_zone_entraide.sql"));

    [Fact]
    public void Ecran_et_action_de_l_editeur_seulement()
    {
        foreach (var c in new[] { "/recherche-reseaux", "/actions/recherche-reseaux/regler", "/actions/recherche-reseaux/limites" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
    }

    [Fact]
    public void Chaque_statut_du_changement_a_un_message()
    {
        // Statuts rendus par cloud_ecran_editeur_reseau_rs4_regler : format, inchange, puis ceux du code de confirmation
        var corps = Sql()[Sql().IndexOf("FUNCTION cloud_ecran_editeur_reseau_rs4_regler", StringComparison.Ordinal)..];
        var choix = Regex.Match(corps, @"r := CASE(.*?)END;", RegexOptions.Singleline).Groups[1].Value;
        var statuts = Regex.Matches(choix, @"THEN '([a-z_]+)'").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Contains("format", statuts);
        Assert.Contains("inchange", statuts);
        Assert.Contains("conditions", statuts);   // activation sans la case R1 à R5 : refusée par la base
        foreach (var s in statuts) Assert.NotNull(Messages.Erreur("rs4_" + s));
        Assert.NotNull(Messages.Erreur("rs4_refuse"));
        // Statuts rendus par cloud_ecran_editeur_reseau_rs4_limites
        var lim = Sql()[Sql().IndexOf("FUNCTION cloud_ecran_editeur_reseau_rs4_limites", StringComparison.Ordinal)..];
        var statutsLimites = Regex.Matches(Regex.Match(lim, @"r := CASE(.*?)END;", RegexOptions.Singleline).Groups[1].Value, @"THEN '([a-z_]+)'").Select(m => m.Groups[1].Value).Distinct().ToList();
        foreach (var s in new[] { "format", "limite_jour", "limite_minute", "essais", "plafond", "resultats", "inchange" }) Assert.Contains(s, statutsLimites);
        foreach (var s in statutsLimites) Assert.NotNull(Messages.Erreur("rs4_" + s));
        Assert.True(Messages.Succes.ContainsKey("rs4_limites"));
        foreach (var s in new[] { "rs4_active", "rs4_desactive" }) Assert.True(Messages.Succes.ContainsKey(s), s);
        Assert.Equal("faux", ActionsReseauEditeur.Cle("rs4_", "faux"));
        Assert.Equal("rs4_refuse", ActionsReseauEditeur.Cle("rs4_", "imprevu"));
    }

    [Fact]
    public void Page_protegee_avec_code_de_confirmation_et_menu_de_l_editeur()
    {
        var racine = Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants");
        var page = File.ReadAllText(Path.Combine(racine, "Pages", "RechercheReseaux.razor"));
        Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<AntiforgeryToken />").Count);
        Assert.Contains("<ChampCode ", page);
        Assert.Contains("name=\"conditions\"", page);   // case « Les conditions R1 à R5 sont levées » (vérifiée en base)
        Assert.Contains("Saisie.Texte(\"recherche-reseaux-limites\"", page);   // saisie gardée après un refus
        Assert.Equal(2, Regex.Matches(page, "<ChampCode ").Count);
        Assert.Contains("Saisie.OkAffiche(Ok)", page);
        // Faux par défaut : la page n'active rien d'elle-même (le formulaire envoie « non » quand c'est actif, « oui » sinon)
        Assert.Contains("value=\"@(Actif ? \"non\" : \"oui\")\"", page);
        // Refonte du central (lot 2) : écran d'arrivée du domaine « Réseaux » de l'éditeur
        Assert.Equal("recherche-reseaux", Pharma.Cloud.Web.Donnees.Navigation.Editeur.Single(d => d.Cle == "reseaux").Adresse);
    }

    [Fact]
    public void Interrupteur_faux_par_defaut_dans_le_script()
    {
        Assert.Matches(@"active\s+boolean NOT NULL DEFAULT false", Sql());
    }
}
