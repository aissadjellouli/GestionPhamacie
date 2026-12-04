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

    private static string Sql() => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "053_reseau_votes_plaintes_sanctions.sql"));

    [Fact]
    public void Votes_et_plaintes_au_titulaire_dossiers_a_l_editeur()
    {
        var id = Guid.NewGuid();
        foreach (var c in new[] { $"/mes-officines/{id}/entraide-votes", $"/actions/mes-officines/{id}/vote-proposer", $"/actions/mes-officines/{id}/vote-voter",
                                  $"/actions/mes-officines/{id}/vote-repondre", $"/actions/mes-officines/{id}/plainte-porter", $"/actions/mes-officines/{id}/faute-grave" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        foreach (var c in new[] { "/dossiers-reseau", "/actions/dossiers-reseau/12/decision", "/fautes-reseau", "/actions/fautes-reseau/12/decision" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
        }
        Assert.Equal("/acces-refuse", ControleAcces.Redirection($"/actions/mes-officines/{id}/vote-supprimer", S("titulaire")));
    }

    [Fact]
    public void Chaque_statut_du_053_a_un_message()
    {
        // Scripts 058 et 060 : « rappel » (expulsion sans rappel à l'ordre) et « intitule_indisponible » (remplace nom_officine et nom_pris)
        foreach (var s in new[] { "refuse", "reseau", "petit", "objet", "vise", "raison", "deja_ce_mois", "deja_ouvert", "intitule", "nom_refuse", "rappel",
                                  "intitule_indisponible", "visibilite", "meme", "vote", "choix", "deja_vote", "pas_vise", "deja_repondu", "texte" })
            Assert.NotNull(Messages.Erreur("vote_" + s));
        Assert.Null(Messages.Erreur("vote_nom_officine"));
        Assert.Null(Messages.Erreur("vote_nom_pris"));
        Assert.StartsWith("L'expulsion n'est possible qu'après un rappel à l'ordre", Messages.Erreur("vote_rappel"));
        Assert.Contains("demande pour faute grave", Messages.Erreur("vote_rappel"));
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
            if (s is "nom_officine" or "nom_pris") continue;   // remplacés par « intitule_indisponible » (script 058, message vote_intitule_indisponible)
            if (s is "limites" or "essais_quantites" or "sans_reciprocite" or "plainte" or "rappel" or "suspension" or "dossier" or "national" or "confirmee"
                or "infirmee" or "non_verifiable" or "deposee" or "recue" or "adopte" or "rejete" or "entraide" or "exclu" or "sous_reseaux") continue;
            Assert.True(Messages.Erreur("vote_" + s) is not null || Messages.Erreur("plainte_" + s) is not null || Messages.Erreur("dossierreseau_" + s) is not null,
                $"statut sans message : {s}");
        }
        Assert.Equal("Notification du réseau d'officines", Rubriques.Afficher("type", "reseau_message"));
    }

    [Fact]
    public void Chaque_statut_du_060_a_un_message()
    {
        // Demande pour faute grave (membre) : statuts de cloud_ecran_titulaire_reseau_faute_grave
        foreach (var s in new[] { "refuse", "reseau", "petit", "vise", "motif", "texte", "deja_ouverte" })
            Assert.NotNull(Messages.Erreur("faute_" + s));
        // Décision de l'éditeur : statuts de cloud_ecran_editeur_reseau_faute_decider
        foreach (var s in new[] { "faute", "decision", "texte", "reseau" })
            Assert.NotNull(Messages.Erreur("fautediteur_" + s));
        Assert.True(Messages.Succes.ContainsKey("faute_ok"));
        Assert.True(Messages.Succes.ContainsKey("fautediteur_ok"));
        Assert.Equal("Vous n'êtes pas membre de ce réseau.", Messages.Erreur("faute_reseau"));
        Assert.Equal("Moins de 3 membres : pas de vote possible.", Messages.Erreur("faute_petit"));
        Assert.Equal("Membre visé invalide.", Messages.Erreur("faute_vise"));
        Assert.Equal("Une demande est déjà en cours contre ce membre.", Messages.Erreur("faute_deja_ouverte"));
        Assert.Equal("Demande transmise à l'éditeur ; le vote ne s'ouvrira que si la faute est prouvée.", Messages.Succes["faute_ok"]);
        Assert.Equal("Demande inconnue ou déjà décidée.", Messages.Erreur("fautediteur_faute"));
        Assert.Equal("Décision enregistrée.", Messages.Succes["fautediteur_ok"]);
        // Chaque statut écrit par les deux fonctions du 060 est couvert
        var sql = File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "060_reseau_groupe_confirme_faute_grave.sql"));
        foreach (var (debut, fin, prefixe) in new[] { ("FUNCTION cloud_ecran_titulaire_reseau_faute_grave", "END $$;", "faute_"),
                                                      ("FUNCTION cloud_ecran_editeur_reseau_faute_decider", "END $$;", "fautediteur_") })
        {
            var corps = sql[sql.IndexOf(debut, StringComparison.Ordinal)..];
            corps = corps[..corps.IndexOf(fin, StringComparison.Ordinal)];
            foreach (Match m in Regex.Matches(corps, @"WHEN [^\n]*THEN '([a-z_]+)'"))
                Assert.NotNull(Messages.Erreur(prefixe + m.Groups[1].Value));
        }
    }

    [Fact]
    public void Votes_sous_quatre_votants_sans_decompte_et_sans_plantage_sur_NULL()
    {
        // La base rend pour, contre et abstentions NULL sous 4 votants possibles (059, F4) : la page affiche « Adopté » ou « Rejeté » seulement
        var page = PageVotes();   // balisage et logique (EntraideVotes.razor.cs, refonte du central)
        Assert.Contains("Votes.Valeur(l, \"pour\") is int pour", page);
        Assert.DoesNotContain("{Votes.Valeur(l, \"pour\")} pour", page);
        // Plaintes : « autre_pharmacie » NULL côté cible (F5)
        Assert.Contains("Plaintes.Valeur(l, \"autre_pharmacie\") ?? ", page);
        // Suivi des demandes pour faute grave : colonne « motif_faute » (et non « motif »)
        Assert.Contains("Fautes.Valeur(l, \"motif_faute\")", page);
        Assert.DoesNotContain("Fautes.Valeur(l, \"motif\")", page);
        var fautes = File.ReadAllText(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants", "Pages", "FautesReseau.razor"));
        Assert.Contains("Table.Valeur(l, \"motif_faute\")", fautes);
    }

    [Fact]
    public void Formulaires_proteges_et_vote_secret()
    {
        var racine = Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web");
        foreach (var page in new[] { "EntraideVotes.razor", "DossiersReseau.razor", "FautesReseau.razor" })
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
        // Refonte du central (lot 2) : rubrique du domaine « Réseaux » de l'éditeur
        Assert.Contains(Pharma.Cloud.Web.Donnees.Navigation.Editeur.Single(d => d.Cle == "reseaux").Rubriques, r => r.Adresse == "dossiers-reseau");
    }

    [Fact]
    public void Votes_lisibles_objet_demandeur_masque_pour_une_expulsion_et_faits()
    {
        // Script central 074 (décisions du titulaire du 2026-11-30) : la base écrit l'objet, le demandeur et les faits ; pour une expulsion,
        // le demandeur n'est jamais transmis à l'écran (filtré dans la fonction, pas seulement à l'affichage)
        var sql = File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "074_reseau_votes_objet_demandeur.sql"));
        var votes = sql[sql.IndexOf("CREATE FUNCTION cloud_ecran_titulaire_reseau_votes", StringComparison.Ordinal)..];
        votes = votes[..votes.IndexOf("END $$;", StringComparison.Ordinal)];
        Assert.Contains("WHEN x.objet = 'expulsion' THEN 'Un membre du réseau'", votes);
        Assert.True(votes.IndexOf("WHEN x.objet = 'expulsion' THEN 'Un membre du réseau'", StringComparison.Ordinal)
                    < votes.IndexOf("cloud_reseau_officine_nom_wilaya(x.demande_officine)", StringComparison.Ordinal), "masque avant le nom du demandeur");
        Assert.DoesNotContain("reseau_vote_decompte", votes);
        foreach (var texte in new[] { "Renommer le réseau « %s » en « %s »", "Rendre le réseau privé", "Rendre le réseau public", "'Exclure '", "'votre officine'",
                                      "Automatique (paliers de signalements)", "'Votre officine'" })
            Assert.Contains(texte, votes);
        var page = PageVotes();   // balisage et logique (EntraideVotes.razor.cs, refonte du central)
        Assert.Contains("<th scope=\"col\">Demandé par</th>", page);
        Assert.Contains("\"objet_libelle\"", page);
        Assert.Contains("\"demandeur\"", page);
        Assert.Contains("\"faits\"", page);
        Assert.Contains("\"motif_vote\"", page);
        Assert.DoesNotContain("demande_officine", page);
        // Liste « Voter » : même libellé que le tableau
        Assert.Contains("$\"{Votes.Valeur(l, \"intitule\")} · {Objet(l)}\"", page);
    }

    private static string PageVotes() => string.Concat(new[] { "EntraideVotes.razor", "EntraideVotes.razor.cs" }
        .Select(f => File.ReadAllText(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants", "Pages", f))));
}
