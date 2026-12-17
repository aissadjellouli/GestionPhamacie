using Pharma.Cloud.Web.Donnees;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Menu de la fiche d'une officine en deux niveaux (titulaire, 2026-12-17 : « le menu vertical est trop chargé ») : 6 groupes à gauche,
/// les rubriques du groupe en pastilles ; chaque rubrique dans un seul groupe, aucune oubliée, adresses inchangées.
/// </summary>
public class MenuOfficineTests
{
    [Fact]
    public void Chaque_rubrique_dans_un_seul_groupe_et_aucune_oubliee()
    {
        var cles = Rubriques.Groupes.SelectMany(g => g.Cles).ToList();
        Assert.Equal(cles.Count, cles.Distinct().Count());
        Assert.Equal(Rubriques.Toutes.Select(r => r.Cle).Order(), cles.Order());
        Assert.Equal(6, Rubriques.Groupes.Count);
        Assert.Equal("resume", Rubriques.Groupes[0].Cles.Single());
    }

    [Fact]
    public void Groupe_d_une_rubrique_et_cle_inconnue()
    {
        Assert.Equal("Intégrité", Rubriques.GroupeDe(Rubriques.Trouver("anomalies")).Titre);
        Assert.Equal("Résumé", Rubriques.GroupeDe(Rubriques.Trouver("inconnue")).Titre);
    }
}
