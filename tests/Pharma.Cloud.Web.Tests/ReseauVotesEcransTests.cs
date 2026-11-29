using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Réseau d'officines RS3c (script central 053) : page « Votes, signalements et plaintes » et ses actions réservées au titulaire, page
/// « Dossiers réseau » réservée à l'éditeur ; chaque statut des fonctions du 053 a un message ; formulaires protégés ; vote secret
/// (aucun bulletin rendu un par un par la base).
/// </summary>
public class ReseauVotesEcransTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Sql() => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "cloud", "053_reseau_votes_plaintes_sanctions.sql"));

    [Fact]
    public void Votes_et_plaintes_au_titulaire_dossiers_a_l_editeur()
    {
        var id = Guid.NewGuid();
        foreach (var c in new[] { $"/mes-officines/{id}/entraide-votes", $"/actions/mes-officines/{id}/vote-proposer", $"/actions/mes-officines/{id}/vote-voter",
                                  $"/actions/mes-officines/{id}/vote-repondre", $"/actions/mes-officines/{id}/plainte-porter" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        foreach (var c in new[] { "/dossiers-reseau", "/actions/dossiers-reseau/12/decision" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
        }
        Assert.Equal("/acces-refuse", ControleAcces.Redirection($"/actions/mes-officines/{id}/vote-supprimer", S("titulaire")));
    }

    [Fact]
    public void Chaque_statut_du_053_a_un_message()
    {
        foreach (var s in new[] { "refuse", "reseau", "petit", "objet", "vise", "raison", "deja_ce_mois", "deja_ouvert", "intitule", "nom_refuse", "nom_officine",
                                  "nom_pris", "visibilite", "meme", "vote", "choix", "deja_vote", "pas_vise", "deja_repondu", "texte" })
            Assert.NotNull(Messages.Erreur("vote_" + s));
        foreach (var s in new[] { "refuse", "reseau", "vise", "suspendu", "faits", "texte", "deja" })
            Assert.NotNull(Messages.Erreur("plainte_" + s));
        foreach (var s in new[] { "dossier", "decision", "texte" })
            Assert.NotNull(Messages.Erreur("dossierreseau_" + s));
        Assert.NotNull(Messages.Erreur("entraide_exclu"));
        Assert.NotNull(Messages.Erreur("reseau_exclu"));
        foreach (var s in new[] { "vote_propose", "vote_depose", "vote_reponse", "plainte_confirmee", "plainte_infirmee", "plainte_non_verifiable", "dossierreseau_decide" })
            Assert.True(Messages.Succes.ContainsKey(s), s);
        // Chaque statut écrit par les fonctions de décision du 053 est couvert par la liste ci-dessus
        // (section des écrans du 053 seulement : les fonctions du 047 et du 049 redéfinies gardent leurs messages reseau_* et entraide_*)
        var sql = Sql();
        sql = sql[sql.IndexOf("-- ---- 5. Écrans du titulaire", StringComparison.Ordinal)..sql.IndexOf("-- ---- 7. Droits", StringComparison.Ordinal)];
        foreach (Match m in Regex.Matches(sql, @"WHEN [^\n]*THEN '([a-z_]+)'"))
        {
            var s = m.Groups[1].Value;
            if (s is "limites" or "essais_quantites" or "sans_reciprocite" or "plainte" or "rappel" or "suspension" or "dossier" or "national" or "confirmee"
                or "infirmee" or "non_verifiable" or "deposee" or "recue" or "adopte" or "rejete" or "entraide" or "exclu" or "sous_reseaux") continue;
            Assert.True(Messages.Erreur("vote_" + s) is not null || Messages.Erreur("plainte_" + s) is not null || Messages.Erreur("dossierreseau_" + s) is not null,
                $"statut sans message : {s}");
        }
        Assert.Equal("Notification du réseau d'officines", Rubriques.Afficher("type", "reseau_message"));
    }

    [Fact]
    public void Formulaires_proteges_et_vote_secret()
    {
        var racine = Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web");
        foreach (var page in new[] { "EntraideVotes.razor", "DossiersReseau.razor" })
        {
            var texte = File.ReadAllText(Path.Combine(racine, "Composants", "Pages", page));
            Assert.Equal(Regex.Matches(texte, "<form method=\"post\"").Count, Regex.Matches(texte, "<AntiforgeryToken />").Count);
            Assert.Contains("<ChampCode ", texte);   // champ « code » et bouton « Envoyer un code » (design n° 6)
        }
        // Les fonctions des écrans ne rendent jamais le choix d'un bulletin (seuls les totaux, à la clôture)
        var sql = Sql();
        var votes = sql[sql.IndexOf("FUNCTION cloud_ecran_titulaire_reseau_votes", StringComparison.Ordinal)..];
        votes = votes[..votes.IndexOf("END $$;", StringComparison.Ordinal)];
        Assert.DoesNotContain("b.choix", votes);
        Assert.Contains("dossiers-reseau", File.ReadAllText(Path.Combine(racine, "Composants", "Mise", "MiseEnPage.razor")));
    }
}
