using Pharma.Cloud.Web.Donnees;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Refonte des écrans du central (2026-12-02, lot 2) : cinq domaines par rôle, domaine actif, menu latéral et fil d'Ariane de l'éditeur,
/// tous déduits du chemin de la page (Donnees/Navigation.cs).
/// </summary>
public class NavigationEcransTests
{
    [Fact]
    public void Cinq_domaines_par_role_chaque_ecran_d_arrivee_est_une_route_du_central()
    {
        Assert.Equal(5, Navigation.Editeur.Count);
        Assert.Equal(5, Navigation.Titulaire.Count);
        Assert.Equal(["Officines", "Comptes et codes", "Réseaux", "Tracodex Qarib", "Journal"], Navigation.Editeur.Select(d => d.Libelle));
        Assert.Equal(["Mes officines", "Vue d'ensemble", "Réseaux", "Réglages communs", "Journal"], Navigation.Titulaire.Select(d => d.Libelle));
        var routes = Directory.GetFiles(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants", "Pages"), "*.razor")
            .SelectMany(f => System.Text.RegularExpressions.Regex.Matches(File.ReadAllText(f), "@page \"/([^\"{]*)\"").Select(m => m.Groups[1].Value))
            .ToHashSet(StringComparer.Ordinal);
        foreach (var adresse in Navigation.Editeur.Concat(Navigation.Titulaire).SelectMany(d => d.Rubriques.Select(r => r.Adresse).Append(d.Adresse)))
            Assert.Contains(adresse, routes);
    }

    [Theory]
    [InlineData("", "officines")]
    [InlineData("officines", "officines")]
    [InlineData("officines/0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10/nouveau-code", "officines")]
    [InlineData("gardes", "officines")]
    [InlineData("envoi-codes", "comptes")]
    [InlineData("comptes/mot-de-passe-affiche", "comptes")]
    [InlineData("fautes-reseau", "reseaux")]
    [InlineData("noms-refuses", "reseaux")]
    [InlineData("vitrine/seuils", "vitrine")]
    [InlineData("patients", "vitrine")]
    [InlineData("patients/signalements", "vitrine")]
    [InlineData("mon-journal", "journal")]
    public void Domaine_actif_de_l_editeur(string chemin, string cle) => Assert.Equal(cle, Navigation.DomaineEditeur(chemin)?.Cle);

    [Theory]
    [InlineData("mes-officines", "mes-officines")]
    [InlineData("mes-officines/ensemble", "ensemble")]
    [InlineData("mes-officines/reglages", "reglages")]
    [InlineData("rattacher", "mes-officines")]
    [InlineData("mes-officines/0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10", "mes-officines")]
    [InlineData("mes-officines/0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10/ordres", "mes-officines")]
    [InlineData("mes-officines/0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10/entraide-votes", "reseaux")]
    [InlineData("reseaux", "reseaux")]
    [InlineData("mon-journal", "journal")]
    public void Domaine_actif_du_titulaire(string chemin, string cle) => Assert.Equal(cle, Navigation.DomaineTitulaire(chemin)?.Cle);

    [Fact]
    public void Aucun_domaine_pour_un_ecran_hors_navigation()
    {
        Assert.Null(Navigation.DomaineEditeur("mot-de-passe"));
        Assert.Null(Navigation.DomaineTitulaire("mot-de-passe"));
        Assert.Null(Navigation.DomaineEditeur("officinesxx"));   // un début de nom ne suffit pas
    }

    [Fact]
    public void Menu_lateral_seulement_sur_un_ecran_de_premier_niveau_d_un_domaine_a_plusieurs_rubriques()
    {
        Assert.True(Navigation.MenuLateral(Navigation.DomaineEditeur("fautes-reseau"), "fautes-reseau"));
        Assert.True(Navigation.MenuLateral(Navigation.DomaineEditeur(""), ""));
        // La fiche d'une officine porte son propre menu de rubriques ; le journal n'a qu'un écran ; Tracodex Qarib (annuaire et « ordonnance et réservation », lot C7) a un menu
        Assert.False(Navigation.MenuLateral(Navigation.DomaineEditeur("officines/0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10"), "officines/0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10"));
        Assert.True(Navigation.MenuLateral(Navigation.DomaineEditeur("vitrine"), "vitrine"));
        Assert.False(Navigation.MenuLateral(Navigation.DomaineEditeur("vitrine/seuils"), "vitrine/seuils"));
        Assert.False(Navigation.MenuLateral(Navigation.DomaineEditeur("mon-journal"), "mon-journal"));
    }

    [Fact]
    public void Fil_d_ariane_de_l_editeur()
    {
        Assert.Empty(Navigation.FilEditeur("officines"));   // écran d'arrivée : pas de fil
        Assert.Equal(["Réseaux", "Fautes graves"], Navigation.FilEditeur("fautes-reseau").Select(m => m.Libelle));
        var fiche = Navigation.FilEditeur("officines/0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10/revoquer-serveur");
        Assert.Equal(["Officines", "Fiche de l'officine", "Révoquer le serveur"], fiche.Select(m => m.Libelle));
        Assert.Equal("officines/0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10", fiche[1].Adresse);
        Assert.Null(fiche[2].Adresse);   // la page courante n'est pas un lien
        Assert.Equal(["Tracodex Qarib", "Seuils"], Navigation.FilEditeur("vitrine/seuils").Select(m => m.Libelle));
        // Un identifiant faux ne devient jamais un lien
        Assert.Equal(["Officines", "Écran"], Navigation.FilEditeur("officines/pas-un-guid/x").Select(m => m.Libelle));
    }
}
