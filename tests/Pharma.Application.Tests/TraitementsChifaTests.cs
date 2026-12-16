using Pharma.Application.Chifa;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>Durée et posologie Chifa (lot 2 du connecteur Chifa, script 261) : liste de la caisse, réglages, encaissement.</summary>
public class TraitementsChifaTests
{
    private sealed class TraitementsEnMemoire : ITraitementsChifa
    {
        public int? General { get; set; }
        public Dictionary<long, DefautTraitementProduit> Defauts { get; } = [];
        public HashSet<long> Produits { get; } = [1, 2, 3];

        public Task<int?> DureeGeneraleAsync(CancellationToken ct = default) => Task.FromResult(General);
        public Task ReglerDureeGeneraleAsync(int? duree, long utilisateurId, CancellationToken ct = default) { General = duree; return Task.CompletedTask; }
        public Task<IReadOnlyList<DefautTraitementProduit>> ListerDefautsAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DefautTraitementProduit>>(Defauts.Values.ToList());
        public Task<DefautTraitementProduit?> DefautAsync(long produitId, CancellationToken ct = default) => Task.FromResult(Defauts.GetValueOrDefault(produitId));
        public Task<bool> ReglerDefautAsync(long produitId, int? duree, PosologieChifa? posologie, long utilisateurId, CancellationToken ct = default)
        {
            if (!Produits.Contains(produitId)) return Task.FromResult(false);
            if (duree is null && posologie is null) Defauts.Remove(produitId);
            else Defauts[produitId] = new DefautTraitementProduit(produitId, $"Produit {produitId}", duree, posologie);
            return Task.FromResult(true);
        }
        public Task<IReadOnlyList<TraitementChifa>> LireVenteAsync(long venteId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<TraitementChifa>>([]);
    }

    private static readonly HorlogeFixe Horloge = new(new DateOnly(2026, 12, 16));

    private static ProduitControleChifa P(long id, bool sousRegistre = false, int? dureeDefaut = null, PosologieChifa? posologie = null) =>
        new(id, $"Produit {id}", true, 100, $"0000{id}", true, $"CNAS {id}", 10, 0, sousRegistre, 20, dureeDefaut, posologie);

    [Fact]
    public async Task Liste_de_la_caisse_propose_le_reglage_et_garde_le_choix_du_vendeur()
    {
        var traitements = new TraitementsEnMemoire { General = 7 };
        var lister = new ListerChifaVente(new ProduitsControleEnMemoire(P(1, dureeDefaut: 10, posologie: new(1, "comprimé", 3)), P(2)),
            new DroitsFactices("caisse.vendre"), Horloge, traitements);

        var liste = await lister.ExecuterAsync([new EntreeListeChifa(1, 2), new EntreeListeChifa(2, 1)], null, 5);
        Assert.Equal([(int?)10, 7], liste.Select(l => l.DureeJours));
        Assert.Equal(["produit", "general"], liste.Select(l => l.SourceDuree));
        Assert.Null(liste[0].Avertissement);   // 30 comprimés = 2 boîtes de 20

        var choisie = await lister.ExecuterAsync([new EntreeListeChifa(1, 2), new EntreeListeChifa(2, 1)], null, 5, choix: [new TraitementChifa(2, 14, null)]);
        Assert.Equal((14, "vendeur"), (choisie[1].DureeJours!.Value, choisie[1].SourceDuree!));
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            lister.ExecuterAsync([new EntreeListeChifa(1, 1)], null, 5, choix: [new TraitementChifa(1, 0, null)]));
    }

    [Fact]
    public async Task Sans_reglage_la_liste_reste_comme_avant()
    {
        var lister = new ListerChifaVente(new ProduitsControleEnMemoire(P(1), P(2, sousRegistre: true)), new DroitsFactices("caisse.vendre"), Horloge);
        var liste = await lister.ExecuterAsync([new EntreeListeChifa(1, 1), new EntreeListeChifa(2, 1)], 30, 5);
        Assert.Equal([(int?)null, 30], liste.Select(l => l.DureeJours));
        Assert.True(RegleTraitementChifa.ACompleter(liste[0].DureeJours, liste[0].Posologie));
    }

    [Fact]
    public void Encaissement_garde_les_traitements_de_la_vente_chifa_sans_bloquer()
    {
        var envoyes = new List<TraitementChifa>
        {
            new(1, 7, new PosologieChifa(1, "comprimé", 3), "produit"),
            new(9, 7, null, "vendeur"),                  // produit retiré du panier entre-temps : ignoré
            new(2, 14, null, "vendeur"),                 // psychotrope : durée de l'ordonnance
            new(3, null, null),                          // rien de renseigné : rien d'écrit
            new(1, 10, new PosologieChifa(1, "comprimé", 3), "vendeur")   // le dernier envoyé l'emporte
        };
        var retenus = TraitementsVenteChifa.Preparer(envoyes, venteChifa: true, avecOrdonnance: false, [1, 2, 3], new HashSet<long> { 2 }, dureeOrdonnance: 30)!;
        Assert.Equal([1L, 2L], retenus.Select(t => t.ProduitId));
        Assert.Equal((10, "vendeur"), (retenus[0].DureeJours!.Value, retenus[0].SourceDuree!));
        Assert.Equal((30, "ordonnance"), (retenus[1].DureeJours!.Value, retenus[1].SourceDuree!));

        Assert.Null(TraitementsVenteChifa.Preparer(envoyes, venteChifa: false, avecOrdonnance: false, [1, 2, 3], new HashSet<long>(), null));
        // Toute vente avec ordonnance (2026-12-16) : médicaments retenus par l'encaissement (ici 1 et 2 ; 3 est de la parapharmacie)
        var horsChifa = TraitementsVenteChifa.Preparer(envoyes, venteChifa: false, avecOrdonnance: true, [1, 2], new HashSet<long> { 2 }, dureeOrdonnance: 30)!;
        Assert.Equal([1L, 2L], horsChifa.Select(t => t.ProduitId));
        Assert.Throws<RegleMetierException>(() =>
            TraitementsVenteChifa.Preparer([new TraitementChifa(1, 7, new PosologieChifa(0, "comprimé", 3))], true, false, [1], new HashSet<long>(), null));
    }

    [Fact]
    public async Task Reglages_journalises_quand_ils_changent()
    {
        var traitements = new TraitementsEnMemoire();
        var journal = new JournalEspion();
        var regler = new ReglerTraitementsChifa(traitements, new DroitsFactices("admin.parametres"), journal);

        await regler.ReglerDureeGeneraleAsync(7, 5);
        await regler.ReglerDureeGeneraleAsync(7, 5);   // inchangée : rien au journal
        await regler.ReglerProduitAsync(1, 10, new PosologieChifa(1, " comprimé ", 3), 5);
        await regler.ReglerProduitAsync(1, null, null, 5);   // réglage retiré
        Assert.Equal([ReglerTraitementsChifa.ActionGeneral, ReglerTraitementsChifa.ActionProduit, ReglerTraitementsChifa.ActionProduit], journal.Actions);
        Assert.Equal((object?)"1 comprimé × 3 par jour", journal.Details[1]["posologie_apres"]);
        Assert.Empty(traitements.Defauts);
        Assert.Equal(7, traitements.General);

        await Assert.ThrowsAsync<RegleMetierException>(() => regler.ReglerDureeGeneraleAsync(0, 5));
        await Assert.ThrowsAsync<RegleMetierException>(() => regler.ReglerProduitAsync(99, 7, null, 5));   // produit introuvable
        await Assert.ThrowsAnyAsync<Exception>(() =>
            new ReglerTraitementsChifa(traitements, new DroitsFactices(), journal).ReglerDureeGeneraleAsync(10, 5));
    }

    [Fact]
    public void Choix_du_poste_identiques_a_ceux_du_serveur()
    {
        Assert.Equal(RegleTraitementChifa.DureesProposees, ChoixTraitementChifa.DureesProposees);
        Assert.Equal(RegleTraitementChifa.UnitesProposees, ChoixTraitementChifa.UnitesProposees);
        Assert.Equal(RegleTraitementChifa.DureeMax, ChoixTraitementChifa.DureeMax);
        Assert.Equal(new PosologieChifa(0.5m, "sachet", 2).Texte, new PosologieChifaDto(0.5m, "sachet", 2).Texte);
        Assert.Equal((RegleTraitementChifa.SourceVendeur, RegleTraitementChifa.SourceOrdonnance, RegleTraitementChifa.SourceProduit, RegleTraitementChifa.SourceGeneral),
            (ChoixTraitementChifa.SourceVendeur, ChoixTraitementChifa.SourceOrdonnance, ChoixTraitementChifa.SourceProduit, ChoixTraitementChifa.SourceGeneral));
    }
}
