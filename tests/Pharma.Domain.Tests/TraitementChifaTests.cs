using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

/// <summary>Durée et posologie Chifa (lot 2 du connecteur Chifa, script 261, décisions du titulaire du 2026-12-16).</summary>
public class TraitementChifaTests
{
    private static readonly PosologieChifa TroisParJour = new(1, "comprimé", 3);

    private static ProduitControleChifa P(long id, bool sousRegistre = false, int? contenance = null, int? dureeDefaut = null,
        PosologieChifa? posologie = null) =>
        new(id, $"Produit {id}", true, 100, $"0000{id}", true, $"CNAS {id}", 10, 0, sousRegistre, contenance, dureeDefaut, posologie);

    [Fact]
    public void Durees_proposees_et_borne()
    {
        Assert.Equal([3, 7, 10, 14, 21], RegleTraitementChifa.DureesProposees);
        Assert.True(RegleTraitementChifa.DureeValide(null));
        Assert.True(RegleTraitementChifa.DureeValide(3650));
        Assert.False(RegleTraitementChifa.DureeValide(0));
        Assert.False(RegleTraitementChifa.DureeValide(3651));
    }

    [Theory]
    [InlineData(5, 30, 10, 7, 5, "vendeur")]
    [InlineData(null, 30, 10, 7, 30, "ordonnance")]
    [InlineData(null, null, 10, 7, 10, "produit")]
    [InlineData(null, null, null, 7, 7, "general")]
    [InlineData(null, null, null, null, null, null)]
    public void Duree_vendeur_puis_ordonnance_puis_produit_puis_general(int? vendeur, int? ordonnance, int? produit, int? general, int? attendue, string? source) =>
        Assert.Equal((attendue, source), RegleTraitementChifa.Duree(vendeur, ordonnance, produit, general));

    [Fact]
    public void Texte_de_la_posologie()
    {
        Assert.Equal("1 comprimé × 3 par jour", TroisParJour.Texte);
        Assert.Equal("0.5 sachet × 2 par jour", new PosologieChifa(0.50m, "sachet", 2).Texte);
    }

    [Theory]
    [InlineData(0, "comprimé", 3)]
    [InlineData(101, "comprimé", 3)]
    [InlineData(1.005, "comprimé", 3)]
    [InlineData(1, "comprimé", 0)]
    [InlineData(1, "comprimé", 25)]
    [InlineData(1, "  ", 3)]
    [InlineData(1, "une unité dont le nom est bien trop long", 3)]
    public void Posologie_hors_bornes_refusee(double parPrise, string unite, int parJour) =>
        Assert.Throws<RegleMetierException>(() => RegleTraitementChifa.Verifier(new PosologieChifa((decimal)parPrise, unite, parJour)));

    [Fact]
    public void Verification_nettoie_l_unite_et_complete_la_source()
    {
        var t = RegleTraitementChifa.Verifier(new TraitementChifa(1, 7, new PosologieChifa(1, "  gélule ", 2), "inconnue"));
        Assert.Equal("gélule", t.Posologie!.Unite);
        Assert.Equal(RegleTraitementChifa.SourceVendeur, t.SourceDuree);
        Assert.Null(RegleTraitementChifa.Verifier(new TraitementChifa(1, null, null, "produit")).SourceDuree);
        Assert.Equal("produit", RegleTraitementChifa.Verifier(new TraitementChifa(1, 7, null, "produit")).SourceDuree);
        Assert.Throws<RegleMetierException>(() => RegleTraitementChifa.Verifier(new TraitementChifa(1, 0, null)));
    }

    [Theory]
    [InlineData(1, "Quantité insuffisante")]   // 1 cp × 3 × 10 j = 30 cp = 2 boîtes de 20
    [InlineData(2, null)]
    [InlineData(3, "Quantité supérieure")]
    public void Quantite_comparee_a_la_posologie_et_a_la_duree(int boites, string? debut)
    {
        var a = RegleTraitementChifa.AvertissementQuantite(boites, TroisParJour, 10, 20);
        if (debut is null) Assert.Null(a);
        else
        {
            Assert.StartsWith(debut, a);
            Assert.Contains("1 comprimé × 3 par jour pendant 10 j = 30 comprimé, soit 2 boîtes de 20", a);
        }
    }

    [Fact]
    public void Aucun_avertissement_sans_contenance_ou_pour_une_unite_non_comptee()
    {
        Assert.Null(RegleTraitementChifa.AvertissementQuantite(1, TroisParJour, 10, null));
        Assert.Null(RegleTraitementChifa.AvertissementQuantite(1, TroisParJour, null, 20));
        Assert.Null(RegleTraitementChifa.AvertissementQuantite(1, new PosologieChifa(5, "ml", 3), 10, 100));
        Assert.Equal(45, RegleTraitementChifa.UnitesNecessaires(new PosologieChifa(1.5m, "comprimé", 3), 10));
    }

    [Fact]
    public void Liste_completee_par_le_reglage_puis_le_choix_du_vendeur()
    {
        var produits = new[] { P(1, contenance: 20, dureeDefaut: 10, posologie: TroisParJour), P(2), P(3, sousRegistre: true) }
            .ToDictionary(p => p.ProduitId);
        var liste = ListeChifaVente.Construire([new EntreeListeChifa(1, 1), new EntreeListeChifa(2, 1), new EntreeListeChifa(3, 1)], produits);

        var defaut = ListeChifaVente.Completer(liste, produits, null, dureeOrdonnance: 30, dureeGenerale: 7);
        Assert.Equal((10, "produit"), (defaut[0].DureeJours!.Value, defaut[0].SourceDuree!));
        Assert.Equal(TroisParJour, defaut[0].Posologie);
        Assert.StartsWith("Quantité insuffisante", defaut[0].Avertissement);   // 30 comprimés, 1 boîte de 20
        Assert.Equal((7, "general"), (defaut[1].DureeJours!.Value, defaut[1].SourceDuree!));
        Assert.Null(defaut[1].Posologie);
        Assert.Equal((30, "ordonnance"), (defaut[2].DureeJours!.Value, defaut[2].SourceDuree!));

        var choix = new Dictionary<long, TraitementChifa>
        {
            [1] = new(1, 7, new PosologieChifa(1, "comprimé", 2)),
            [3] = new(3, 3, null)   // psychotrope : la durée de l'ordonnance reste
        };
        var choisie = ListeChifaVente.Completer(liste, produits, choix, dureeOrdonnance: 30, dureeGenerale: 7);
        Assert.Equal((7, "vendeur"), (choisie[0].DureeJours!.Value, choisie[0].SourceDuree!));
        Assert.Null(choisie[0].Avertissement);   // 1 cp × 2 × 7 j = 14 comprimés : 1 boîte de 20
        Assert.Equal("1 comprimé × 2 par jour", ListeChifaVente.TextePosologie(choisie[0]));
        Assert.Equal((30, "ordonnance"), (choisie[2].DureeJours!.Value, choisie[2].SourceDuree!));
        Assert.Null(ListeChifaVente.TextePosologie(choisie[1]));
    }

    /// <summary>
    /// Boîtes du traitement (2026-12-16) : 1 comprimé par jour pendant 90 jours, boîtes de 30 : 3 boîtes, quel que soit le nombre servi
    /// (la caisse les prend sur plusieurs lots) ; inconnu sans posologie.
    /// </summary>
    [Fact]
    public void Boites_du_traitement_calculees()
    {
        var produits = new[] { P(1, contenance: 30), P(2, contenance: 30) }.ToDictionary(p => p.ProduitId);
        var liste = ListeChifaVente.Construire([new EntreeListeChifa(1, 2), new EntreeListeChifa(2, 1)], produits);
        var choix = new Dictionary<long, TraitementChifa> { [1] = new(1, 90, new PosologieChifa(1, "comprimé", 1), "vendeur") };

        var r = ListeChifaVente.Completer(liste, produits, choix, dureeOrdonnance: null, dureeGenerale: 7);

        Assert.Equal(3, r.Single(l => l.ProduitId == 1).BoitesTraitement);
        Assert.Null(r.Single(l => l.ProduitId == 2).BoitesTraitement);
    }

    /// <summary>Durée lue sur l'ordonnance scannée (2026-12-16) : reprise comme un choix, affichée « ordonnance » ; psychotrope inchangé.</summary>
    [Fact]
    public void Duree_lue_sur_l_ordonnance_scannee_gardee_avec_sa_source()
    {
        var produits = new[] { P(1, contenance: 30), P(3, sousRegistre: true) }.ToDictionary(p => p.ProduitId);
        var liste = ListeChifaVente.Construire([new EntreeListeChifa(1, 3), new EntreeListeChifa(3, 1)], produits);
        var choix = new Dictionary<long, TraitementChifa>
        {
            [1] = new(1, 90, new PosologieChifa(1, "comprimé", 1), "ordonnance"),
            [3] = new(3, 90, null, "ordonnance")
        };

        var r = ListeChifaVente.Completer(liste, produits, choix, dureeOrdonnance: 30, dureeGenerale: 7);

        Assert.Equal((90, "ordonnance"), (r[0].DureeJours!.Value, r[0].SourceDuree!));
        Assert.Null(r[0].Avertissement);                                   // 90 comprimés : 3 boîtes de 30
        Assert.Equal((30, "ordonnance"), (r[1].DureeJours!.Value, r[1].SourceDuree!));   // psychotrope : durée de son ordonnance
    }
    /// <summary>Toute vente avec ordonnance (demande du titulaire du 2026-12-16) : ses médicaments, remboursables ou non ; pas la parapharmacie.</summary>
    [Fact]
    public void Traitements_de_toute_vente_avec_ordonnance_pour_les_medicaments()
    {
        var produits = new[]
        {
            P(1, contenance: 20, dureeDefaut: 10, posologie: TroisParJour),
            new ProduitControleChifa(2, "Sirop non remboursé", false, null, null, false, null, 5),
            new ProduitControleChifa(3, "Crème de soin", false, null, null, false, null, 5, Medicament: false)
        }.ToDictionary(p => p.ProduitId);
        var lignes = new[] { new EntreeListeChifa(1, 1), new EntreeListeChifa(2, 1), new EntreeListeChifa(3, 2), new EntreeListeChifa(1, 1), new EntreeListeChifa(9, 1) };
        var liste = ListeChifaVente.ConstruireTraitements(lignes, produits);
        Assert.Equal([(1L, 2), (2L, 1)], liste.Select(l => (l.ProduitId, l.Quantite)));   // regroupé, parapharmacie et inconnu exclus
        Assert.Equal([1L], ListeChifaVente.Construire(lignes, produits).Select(l => l.ProduitId));   // la liste CHIFA garde les remboursables
        var complete = ListeChifaVente.Completer(liste, produits, null, dureeOrdonnance: null, dureeGenerale: 7);
        Assert.Equal((10, "produit"), (complete[0].DureeJours!.Value, complete[0].SourceDuree!));
        Assert.Null(complete[0].Avertissement);   // 2 boîtes de 20 pour 30 comprimés
        Assert.Equal((7, "general"), (complete[1].DureeJours!.Value, complete[1].SourceDuree!));
    }

    [Fact]
    public void Texte_du_ticket_posologie_puis_duree()
    {
        Assert.Equal("1 comprimé × 3 par jour · 7 j", RegleTraitementChifa.TexteTicket(new TraitementChifa(1, 7, TroisParJour)));
        Assert.Equal("1 comprimé × 3 par jour", RegleTraitementChifa.TexteTicket(new TraitementChifa(1, null, TroisParJour)));
        Assert.Equal("durée 10 j", RegleTraitementChifa.TexteTicket(new TraitementChifa(1, 10, null)));
        Assert.Null(RegleTraitementChifa.TexteTicket(new TraitementChifa(1, null, null)));
    }
}
