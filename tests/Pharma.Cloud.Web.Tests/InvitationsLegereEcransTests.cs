using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Lot 6 H2-7 (« go all H2 » du 2026-12-11, script central 128, Q9) : invitations des postes. Écran et action à l'éditeur seul ; liste
/// paginée filtrée côté base ; traitement une fois (prise en charge ou écartée avec raison), saisie gardée ; chaque statut a son message ;
/// wilaya toujours « code · nom » ; aucun style en ligne.
/// </summary>
public class InvitationsLegereEcransTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);
    private static string Source(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), "src", "Pharma.Cloud.Web", .. chemin]));
    private static string Page => Source("Composants", "Pages", "LegereInvitations.razor");
    private static string Actions => Source("Points", "ActionsInvitationsLegere.cs");
    private static string Sql => File.ReadAllText(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "128_invitation_officine_legere.sql"));

    [Fact]
    public void Ecran_et_traitement_a_l_editeur_seulement()
    {
        foreach (var c in new[] { "/legeres/invitations", "/actions/legeres/invitations/traiter" })
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
        Assert.Contains("if (ctx.Session() is not { Editeur: true }) return Results.Redirect(\"/acces-refuse\");", Actions);
        Assert.Contains(Navigation.Ecrans(Navigation.Editeur.Single(d => d.Cle == "officines")), r => r.Adresse == "legeres/invitations" && r.Libelle == "Invitations des postes");
        Assert.Equal("Invitations des postes", Navigation.FilEditeur("legeres/invitations").Last().Libelle);
        Assert.Equal(2, Regex.Matches(Sql, @"SELECT \* INTO v FROM cloud_ecran_editeur\(p_empreinte_jeton\);").Count);
    }

    [Fact]
    public void Chaque_statut_a_son_message()
    {
        foreach (var statut in new[] { "inconnu", "etat", "raison", "deja", "refuse" })
            Assert.True(Messages.Erreurs.ContainsKey("invitation_" + statut), statut);
        Assert.True(Messages.Succes.ContainsKey("invitation_traitee") && Messages.Succes.ContainsKey("invitation_ecartee"));
        Assert.Equal("invitation_raison", ActionsInvitationsLegere.Cle("raison"));
        Assert.Equal("invitation_refuse", ActionsInvitationsLegere.Cle("autre"));
    }

    [Fact]
    public void Liste_paginee_filtree_cote_base_saisie_gardee_sans_style()
    {
        Assert.Contains("Depot.LegereInvitationsAsync(jeton, Etat, PageCourante, Taille", Page);
        Assert.Contains("<PaginationEcran", Page);
        Assert.Contains("<input type=\"hidden\" name=\"formulaire\" value=\"@FT\" />", Page);
        Assert.Contains("Saisie.Texte(FT, \"raison\")", Page);
        Assert.Contains("<ZoneTexte Id=\"raison\"", Page);
        Assert.Contains("@Table.Valeur(l, \"wilaya_code\") · @Table.Valeur(l, \"wilaya\")", Page);
        Assert.DoesNotContain("style=", Page);
        Assert.Contains("OFFSET (v_page - 1) * v_taille LIMIT v_taille", Sql);
    }
}
