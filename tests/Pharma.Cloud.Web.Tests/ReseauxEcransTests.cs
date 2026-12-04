using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Réseau d'officines RS3a (script central 047) : écrans du titulaire (réseaux par défaut, charte) et leurs actions réservés au
/// titulaire, refusés à l'éditeur ; chaque statut des fonctions du 047 a un message à l'écran ; formulaires protégés.
/// </summary>
public class ReseauxEcransTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Sql() => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "047_reseau_charte_reseaux_defaut.sql"));

    [Fact]
    public void Ecrans_et_actions_des_reseaux_au_titulaire_seulement()
    {
        var id = Guid.NewGuid();
        foreach (var c in new[] { $"/mes-officines/{id}/reseaux", $"/mes-officines/{id}/charte", $"/actions/mes-officines/{id}/charte",
                                  $"/actions/mes-officines/{id}/adhesion", $"/actions/mes-officines/{id}/depart" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        Assert.Equal("/acces-refuse", ControleAcces.Redirection($"/actions/mes-officines/{id}/reseaux", S("titulaire")));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection($"/mes-officines/{id}/adhesion", S("titulaire")));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection("/mes-officines/pas-un-guid/reseaux", S("titulaire")));
    }

    [Fact]
    public void Chaque_statut_du_047_a_un_message()
    {
        // Statuts rendus par les fonctions de décision (CASE … THEN '<statut>'), hors codes de confirmation
        var statuts = Regex.Matches(Sql(), @"THEN '([a-z_]+)'").Select(m => m.Groups[1].Value)
            // Hors statuts : motifs d'indisponibilité, code du réseau national, mot du journal des accès
            .Where(s => s is not ("wilaya" or "commune" or "daira_a_confirmer" or "dz" or "inconnu")).Distinct().ToList();
        Assert.Contains("charte", statuts);
        Assert.Contains("localisation", statuts);
        foreach (var s in statuts.Append("refuse"))
            Assert.NotNull(Messages.Erreur("reseau_" + s));
        foreach (var s in new[] { "charte_signee", "reseau_rejoint", "reseau_quitte" })
            Assert.True(Messages.Succes.ContainsKey(s), s);
    }

    [Fact]
    public void Formulaires_proteges_et_niveaux_de_l_ecran_identiques_a_la_base()
    {
        var racine = Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web");
        foreach (var page in new[] { "ReseauxOfficine.razor", "CharteReseau.razor" })
        {
            var texte = File.ReadAllText(Path.Combine(racine, "Composants", "Pages", page));
            Assert.Equal(Regex.Matches(texte, "<form method=\"post\"").Count, Regex.Matches(texte, "<AntiforgeryToken />").Count);
            Assert.Contains("<ChampCode ", texte);   // champ « code » et bouton « Envoyer un code » (design n° 6)
        }
        var actions = File.ReadAllText(Path.Combine(racine, "Points", "ActionsEcrans.cs"));
        Assert.Contains("niveau is \"national\" or \"region\" or \"wilaya\" or \"daira\" or \"commune\"", actions);
        Assert.Contains("niveau IN ('national', 'region', 'wilaya', 'daira', 'commune')", Sql());
    }
}
