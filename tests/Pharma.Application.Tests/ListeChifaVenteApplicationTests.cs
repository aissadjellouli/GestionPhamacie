using Pharma.Application.Caisse;
using Pharma.Application.Chifa;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>Liste CHIFA de la vente (passerelle, lot P1, 2026-12-01) : aperçu de la caisse et ticket.</summary>
public class ListeChifaVenteApplicationTests
{
    private sealed class Produits(params ProduitControleChifa[] produits) : IProduitsControleChifa
    {
        public Task<IReadOnlyList<ProduitControleChifa>> LireAsync(IReadOnlyCollection<long> ids, DateOnly aujourdhui, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ProduitControleChifa>>(produits.Where(p => ids.Contains(p.ProduitId)).ToList());
    }

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc => new(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc);
        public DateOnly Aujourdhui => new(2026, 12, 1);
    }

    private static readonly ProduitControleChifa Ordinaire = new(1, "Doliprane", true, 100, "07607", true, "DOLIPRANE 500", 10);
    private static readonly ProduitControleChifa Psy = new(2, "Xanax", true, 100, "00002", true, "XANAX 0,5", 10, 0, true);
    private static readonly ProduitControleChifa SansCode = new(3, "Sans code", true, 100, null, false, null, 10);
    private static readonly ProduitControleChifa Libre = new(4, "Parapharmacie", false, null, null, false, null, 10);

    private static ListerChifaVente Cas(params string[] droits) => new(new Produits(Ordinaire, Psy, SansCode, Libre), new DroitsFactices(droits), new Horloge());

    [Fact]
    public async Task Apercu_liste_ordre_quantite_duree_et_exclusions()
    {
        var liste = await Cas(Permissions.CaisseVendre).ExecuterAsync(
            [new EntreeListeChifa(2, 2), new EntreeListeChifa(1, 3), new EntreeListeChifa(4, 1), new EntreeListeChifa(3, 1)], 28, 1);
        Assert.Equal([2L, 1L, 3L], liste.Select(l => l.ProduitId));
        Assert.Equal(28, liste[0].DureeJours);   // psychotrope : durée de l'ordonnance
        Assert.Null(liste[1].DureeJours);        // autre produit : durée inconnue de la caisse
        Assert.Equal(3, liste[1].Quantite);
        Assert.Null(liste[2].CodeCnas);          // sans code : signalé, jamais inventé
    }

    [Fact]
    public async Task Apercu_sans_le_droit_de_vendre_refuse() =>
        await Assert.ThrowsAsync<DroitRefuseException>(() => Cas().ExecuterAsync([new EntreeListeChifa(1, 1)], null, 1));

    [Fact]
    public async Task Apercu_panier_vide_ou_trop_long()
    {
        Assert.Empty(await Cas(Permissions.CaisseVendre).ExecuterAsync([], null, 1));
        var trop = Enumerable.Range(1, ControlerVenteChifa.LignesMax + 1).Select(i => new EntreeListeChifa(i, 1)).ToList();
        await Assert.ThrowsAsync<RegleMetierException>(() => Cas(Permissions.CaisseVendre).ExecuterAsync(trop, null, 1));
    }

    private static TicketVente Vente(string? organisme, string statut = "validee") => new("T-000001", DateTime.UtcNow, "Vendeur", "Caisse 1", statut, organisme, 80,
        [new LigneTicket("Doliprane", 3, 100, 300, 240, ProduitId: 1), new LigneTicket("Xanax", 2, 100, 200, 160, ProduitId: 2, DureeJours: 30),
         new LigneTicket("Consultation", 1, 50, 50, 0, TauxTva: 0), new LigneTicket("Parapharmacie", 1, 10, 10, 0, ProduitId: 4)],
        560, 0, 400, 160, "especes", null, null, null, null);

    private static ObtenirTicket Ticket(TicketVente v) =>
        new(new TicketsEnMemoire(v), new PharmacieFactice(), null, new Horloge(), null, new Produits(Ordinaire, Psy, SansCode, Libre));

    [Fact]
    public async Task Ticket_cnas_porte_la_liste_chifa_sans_prestation_ni_non_remboursable()
    {
        var t = await Ticket(Vente("CNAS")).ExecuterAsync(1);
        Assert.NotNull(t.ListeChifa);
        Assert.Equal([1L, 2L], t.ListeChifa!.Select(l => l.ProduitId));
        Assert.Equal((3, (int?)null), (t.ListeChifa[0].Quantite, t.ListeChifa[0].DureeJours));
        Assert.Equal((2, (int?)30), (t.ListeChifa[1].Quantite, t.ListeChifa[1].DureeJours));
    }

    [Theory]
    [InlineData("MDN", "validee")]
    [InlineData(null, "validee")]
    [InlineData("CNAS", "annulee")]
    public async Task Ticket_sans_liste_hors_cnas_casnos_ou_si_annulee(string? organisme, string statut) =>
        Assert.Null((await Ticket(Vente(organisme, statut)).ExecuterAsync(1)).ListeChifa);

    [Fact]
    public async Task Ticket_casnos_porte_aussi_la_liste() =>
        Assert.NotNull((await Ticket(Vente("CASNOS")).ExecuterAsync(1)).ListeChifa);
}
