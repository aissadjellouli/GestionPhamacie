using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests.Stock;

/// <summary>
/// Décisions du titulaire du 2026-12-09 : prix d'achat proposé à la réception d'un produit venu d'un confrère (modifiable avec le droit
/// « modifier un prix »), réception à la Caisse sur la vente en attente (droit de vendre), stock avant et après l'entrée, échanges sans
/// paiement non compensés.
/// </summary>
public partial class EchangesOfficinesTests
{
    // ---------------------------------------------------------------- Prix d'achat proposé

    [Fact]
    public void Prix_d_achat_propose_dernier_prix_d_achat_sinon_prix_public()
    {
        Assert.Equal(118m, RegleEchanges.PrixAchatPropose(118m, 195m));
        Assert.Equal(250m, RegleEchanges.PrixAchatPropose(null, 250m));
        Assert.Null(RegleEchanges.PrixAchatPropose(null, null));
    }

    [Fact]
    public async Task Echange_recu_prix_d_achat_propose_modifiable_avec_le_droit_journalise()
    {
        var (cas, b, _) = Creer();
        var ligne = Recue(1, "p1", new(2027, 3, 31));
        await Assert.ThrowsAsync<DroitRefuseException>(() =>
            cas.ExecuterAsync(new SaisieEchange(10, "recu", "achat", null, [ligne with { PrixAchatLot = 120m }]), Assistant));
        // Même prix que le proposé : aucun droit en plus
        await cas.ExecuterAsync(new SaisieEchange(10, "recu", "achat", null, [ligne with { PrixAchatLot = 118m }]), Assistant);
        Assert.Null(b.Journal!.Details["prix_achat_modifies"]);
        await cas.ExecuterAsync(new SaisieEchange(10, "recu", "achat", null, [ligne with { PrixAchatLot = 120.004m }]), Titulaire);
        Assert.Equal((118m, 120m), (b.Ecrit!.Lignes[0].PrixUnitaire, b.Ecrit.Lignes[0].PrixAchatLot));
        Assert.Contains("Doliprane 1 g", (string)b.Journal!.Details["prix_achat_modifies"]!);
    }

    [Fact]
    public async Task Echange_recu_sans_aucun_prix_connu_le_prix_d_achat_se_saisit()
    {
        var (cas, b, _) = Creer();
        b.Produits[5] = new(5, "Sans prix", false, null, null);
        var ligne = Recue(5, "s1", new(2027, 3, 31), prix: 40m);
        Assert.Equal("prix_achat", (await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.ExecuterAsync(new SaisieEchange(10, "recu", "libre", null, [ligne]), Assistant))).Champ);
        Assert.Equal("prix_achat", (await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.ExecuterAsync(new SaisieEchange(10, "recu", "libre", null, [ligne with { PrixAchatLot = -1m }]), Titulaire))).Champ);
        await cas.ExecuterAsync(new SaisieEchange(10, "recu", "libre", null, [ligne with { PrixAchatLot = 35m }]), Titulaire);
        Assert.Equal(35m, b.Ecrit!.Lignes[0].PrixAchatLot);
    }

    [Fact]
    public async Task Achat_au_confrere_prix_different_du_propose_exige_le_droit()
    {
        var (cas, demandes, b, _) = CreerDemandes();
        demandes.Demandes[5] = Demande();
        b.Parametres = b.Parametres with { EntreeDemande = "achat" };
        var ligne = new LigneAchatDemande(1, "L1", Aujourdhui.AddDays(300), 2, 100m);
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.AcheterAsync(5, new SaisieAchatDemande("B1", [ligne]), Assistant));
        // Ayant droit : la saisie va jusqu'à la réception (non branchée ici)
        Assert.Equal("Réception indisponible.", (await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.AcheterAsync(5, new SaisieAchatDemande("B1", [ligne]), Titulaire))).Message);
    }

    // ---------------------------------------------------------------- Réception à la Caisse

    [Fact]
    public async Task Caisse_le_vendeur_recoit_seulement_le_produit_d_une_demande()
    {
        var (_, b, _) = Creer();
        var demandes = new DemandesFausses();
        demandes.Demandes[5] = Demande();
        var cas = new EnregistrerEchange(b, new Droits(), new Horloge(), null, demandes);
        var ligne = Recue(1, "c1", new(2027, 3, 31));
        // Sans passer par la Caisse, le vendeur n'a pas le droit d'échanger
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(new SaisieEchange(10, "recu", "achat", null, [ligne], 5), Vendeur));
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.ExecuterAsync(new SaisieEchange(10, "recu", "achat", null, [ligne]), Vendeur, depuisCaisse: true));
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.ExecuterAsync(new SaisieEchange(10, "donne", "achat", null, [Lot(101, 1)], 5), Vendeur, depuisCaisse: true));
        await cas.ExecuterAsync(new SaisieEchange(10, "recu", "achat", null, [ligne], 5), Vendeur, depuisCaisse: true);
        Assert.Equal(Permissions.CaisseVendre, b.Journal!.PermissionCode);
        Assert.Equal(true, b.Journal.Details["depuis_caisse"]);
    }

    [Fact]
    public async Task Reception_par_echange_d_une_demande_rend_le_stock_avant_et_apres()
    {
        var (gerer, demandes, b, _) = CreerDemandes();
        demandes.Demandes[5] = Demande();
        demandes.Avant[1] = 3;
        demandes.Apres[1] = 5;
        var enregistrer = new EnregistrerEchange(b, new Droits(), new Horloge(), null, demandes);
        // Confrère et sens viennent de la demande, pas de la saisie
        var arrivee = await gerer.RecevoirParEchangeAsync(5, new SaisieEchange(99, "donne", "achat", null, [Recue(1, "r1", new(2027, 3, 31))]),
            enregistrer, Vendeur, depuisCaisse: true);
        Assert.Equal((10L, "recu", (long?)5), (b.Ecrit!.ConfrereId, "recu", b.Ecrit.DemandeId));
        Assert.Equal(new StockProduit(1, "Doliprane 1 g", 3, 5), Assert.Single(arrivee.Stocks));
        Assert.Equal("produit", (await Assert.ThrowsAsync<RegleMetierException>(() => gerer.RecevoirParEchangeAsync(5,
            new SaisieEchange(10, "recu", "achat", null, [Recue(4, "r1", new(2027, 3, 31))]), enregistrer, Vendeur, depuisCaisse: true))).Champ);
        await Assert.ThrowsAsync<DroitRefuseException>(() => gerer.RecevoirParEchangeAsync(5,
            new SaisieEchange(10, "recu", "achat", null, [Recue(1, "r1", new(2027, 3, 31))]), enregistrer, Vendeur));
    }

    // ---------------------------------------------------------------- Échanges non compensés

    [Fact]
    public void Non_compenses_les_plus_recents_restent_dus_le_plus_ancien_en_partie()
    {
        EchangeValeur E(long id, decimal valeur) => new(id, $"ECH-{id}", new DateTime(2026, 12, (int)id, 8, 0, 0, DateTimeKind.Utc), "donne", valeur);
        var recentsDAbord = new[] { E(3, 100m), E(2, 80m), E(1, 50m) };
        var liste = RegleEchanges.NonCompenses(150m, recentsDAbord);
        Assert.Equal([(3L, 100m), (2L, 50m)], liste.Select(e => (e.Id, e.Reste)));
        Assert.Equal(80m, liste[1].Valeur);
        Assert.Equal(30m, Assert.Single(RegleEchanges.NonCompenses(-30m, recentsDAbord)).Reste);
        Assert.Empty(RegleEchanges.NonCompenses(0m, recentsDAbord));
        Assert.Equal(230m, RegleEchanges.NonCompenses(500m, recentsDAbord).Sum(e => e.Reste));
    }
}
