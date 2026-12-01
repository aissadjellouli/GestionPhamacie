using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

/// <summary>Liste CHIFA de la vente (passerelle, lot P1, 2026-12-01) : ordre, produit sans code, exclusions, quantité, durée.</summary>
public class ListeChifaVenteTests
{
    private static ProduitControleChifa P(long id, string? code = "07607", bool remboursable = true, decimal? tarif = 100, bool sousRegistre = false) =>
        new(id, $"Produit {id}", remboursable, tarif, code, true, code is null ? null : $"CNAS {code}", 10, 0, sousRegistre);

    private static IReadOnlyDictionary<long, ProduitControleChifa> Catalogue(params ProduitControleChifa[] produits) => produits.ToDictionary(p => p.ProduitId);

    [Fact]
    public void Lignes_dans_l_ordre_du_panier_avec_code_nom_quantite_duree()
    {
        var liste = ListeChifaVente.Construire(
            [new EntreeListeChifa(2, 3, 30), new EntreeListeChifa(1, 1)],
            Catalogue(P(1, "00001"), P(2, "00002", sousRegistre: true)));
        Assert.Equal([2L, 1L], liste.Select(l => l.ProduitId));
        Assert.Equal(("00002", "CNAS 00002", 3, (int?)30), (liste[0].CodeCnas, liste[0].NomCnas, liste[0].Quantite, liste[0].DureeJours));
        Assert.Null(liste[1].DureeJours);
        Assert.Equal("00002 · CNAS 00002", ListeChifaVente.Designation(liste[0]));
        Assert.Equal("Qté 3 · durée 30 j", ListeChifaVente.QuantiteDuree(liste[0]));
        Assert.Equal("Qté 1 · durée —", ListeChifaVente.QuantiteDuree(liste[1]));
    }

    [Fact]
    public void Produit_sans_code_cnas_signale_sans_code_invente()
    {
        var l = Assert.Single(ListeChifaVente.Construire([new EntreeListeChifa(1, 2)], Catalogue(P(1, code: null))));
        Assert.Null(l.CodeCnas);
        Assert.True(l.SansCode);
        Assert.Equal("code CNAS à associer · Produit 1", ListeChifaVente.Designation(l));
    }

    [Fact]
    public void Non_remboursable_sans_tarif_et_inconnu_exclus()
    {
        var liste = ListeChifaVente.Construire(
            [new EntreeListeChifa(1, 1), new EntreeListeChifa(2, 1), new EntreeListeChifa(3, 1), new EntreeListeChifa(4, 1)],
            Catalogue(P(1, remboursable: false), P(2, tarif: null), P(3, "00003")));
        Assert.Equal([3L], liste.Select(l => l.ProduitId));
    }

    [Fact]
    public void Lots_d_un_meme_produit_regroupes_quantites_additionnees()
    {
        var l = Assert.Single(ListeChifaVente.Construire([new EntreeListeChifa(1, 2), new EntreeListeChifa(1, 3)], Catalogue(P(1))));
        Assert.Equal(5, l.Quantite);
    }

    [Fact]
    public void Quantite_nulle_ignoree() =>
        Assert.Empty(ListeChifaVente.Construire([new EntreeListeChifa(1, 0)], Catalogue(P(1))));

    [Theory]
    [InlineData(true, 30, 30)]
    [InlineData(true, null, null)]
    [InlineData(true, 0, null)]
    [InlineData(false, 30, null)]
    public void Duree_connue_pour_un_psychotrope_avec_duree_saisie_seulement(bool sousRegistre, int? saisie, int? attendu) =>
        Assert.Equal(attendu, ListeChifaVente.DureePourProduit(sousRegistre, saisie));
}
