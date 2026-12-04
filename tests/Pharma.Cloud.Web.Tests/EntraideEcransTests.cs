using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Réseaux d'entraide RS3b (script central 049) : écrans et actions réservés au titulaire, refusés à l'éditeur ; chaque statut des
/// fonctions du 049 a un message à l'écran ; formulaires protégés ; code d'invitation (forme, empreinte) et affichage unique.
/// </summary>
public class EntraideEcransTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Sql() => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "049_reseau_entraide.sql"));

    [Fact]
    public void Ecrans_et_actions_de_l_entraide_au_titulaire_seulement()
    {
        var id = Guid.NewGuid();
        var chemins = new[] { $"/mes-officines/{id}/entraide", $"/mes-officines/{id}/entraide-liste" }
            .Concat(new[] { "creer", "demander", "rejoindre", "repondre", "inviter", "quitter" }.Select(a => $"/actions/mes-officines/{id}/entraide-{a}"));
        foreach (var c in chemins)
        {
            Assert.Null(ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        Assert.Equal("/acces-refuse", ControleAcces.Redirection($"/actions/mes-officines/{id}/entraide-supprimer", S("titulaire")));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection($"/mes-officines/{id}/entraide-creer", S("titulaire")));
    }

    [Fact]
    public void Chaque_statut_du_049_a_un_message()
    {
        // Statuts des décisions : « THEN '<statut>' » dans les CASE de contrôle (hors états et sens d'une demande, mots du journal)
        var statuts = Regex.Matches(Sql(), @"THEN '([a-z_]+)'").Select(m => m.Groups[1].Value)
            .Where(s => s is not ("refusee" or "acceptee" or "accepte" or "refuse" or "ouverte" or "envoyee")).Distinct().ToList();
        foreach (var attendu in new[] { "charte", "intitule", "nom_pris", "nom_officine", "nom_refuse", "invitation", "deja_repondu" })
            Assert.Contains(attendu, statuts);
        // Script central 058 (F6) : « nom_officine » et « nom_pris » ne se distinguent plus, un seul message « intitule_indisponible »
        foreach (var s in statuts.Where(s => s is not ("nom_pris" or "nom_officine")).Append("refuse").Append("intitule_indisponible"))
            Assert.NotNull(Messages.Erreur("entraide_" + s));
        Assert.Null(Messages.Erreur("entraide_nom_pris"));
        Assert.Null(Messages.Erreur("entraide_nom_officine"));
        Assert.Equal("Cet intitulé n'est pas disponible.", Messages.Erreur("entraide_intitule_indisponible"));
        foreach (var s in new[] { "entraide_cree", "entraide_demandee", "entraide_repondu", "entraide_acceptee", "entraide_refusee",
                                  "entraide_invitation_creee", "entraide_quitte", "entraide_dissous" })
            Assert.True(Messages.Succes.ContainsKey(s), s);
    }

    [Fact]
    public void Formulaires_proteges_et_code_d_invitation_jamais_garde()
    {
        var pages = Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants", "Pages");
        foreach (var page in new[] { "EntraideOfficine.razor", "EntraideListe.razor" })
        {
            var texte = File.ReadAllText(Path.Combine(pages, page));
            Assert.Equal(Regex.Matches(texte, "<form method=\"post\"").Count, Regex.Matches(texte, "<AntiforgeryToken />").Count);
            Assert.Contains("<ChampCode ", texte);   // champ « code » et bouton « Envoyer un code » (design n° 6)
        }
        // Code d'invitation : 12 caractères sans caractère ambigu, empreinte SHA-256 identique quelle que soit la saisie ; jamais sur la
        // page du code d'activation de l'éditeur
        var code = InvitationsEntraide.Generer();
        Assert.Matches("^[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}-[A-HJ-NP-Z2-9]{4}$", code);
        Assert.Equal(InvitationsEntraide.Empreinte(code), InvitationsEntraide.Empreinte(" " + code.Replace("-", " ").ToLowerInvariant()));
        Assert.Matches("^[0-9a-f]{64}$", InvitationsEntraide.Empreinte(code)!);
        Assert.Null(InvitationsEntraide.Empreinte("ABCD-EFGH-IJK1"));   // I et 1 : hors de l'alphabet
        Assert.Null(InvitationsEntraide.Empreinte("trop court"));
        Assert.Contains("CodesAffiches.Invitation", File.ReadAllText(Path.Combine(pages, "CodeAffiche.razor")));
        // La base ne garde que l'empreinte (64 caractères hexadécimaux)
        Assert.Contains("empreinte_code   text NOT NULL UNIQUE CHECK (empreinte_code ~ '^[0-9a-f]{64}$')", Sql());
    }

    [Fact]
    public void Affichage_unique_du_code_d_invitation()
    {
        var affiches = new CodesAffiches(TimeProvider.System);
        var officine = Guid.NewGuid();
        var reference = affiches.Garder(7, officine, CodesAffiches.Invitation, "ABCD-EFGH-JKMN");
        Assert.Null(affiches.Prendre(reference, 8));                       // autre session : rien, et la référence est consommée
        reference = affiches.Garder(7, officine, CodesAffiches.Invitation, "ABCD-EFGH-JKMN");
        Assert.Equal((officine, CodesAffiches.Invitation, "ABCD-EFGH-JKMN"), affiches.Prendre(reference, 7));
        Assert.Null(affiches.Prendre(reference, 7));                       // une seule fois
    }
}
