using Pharma.Application.Caisse;
using Pharma.Application.Patients.Qarib;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>
/// Tracodex Qarib, retrait à la caisse (décision du titulaire, 2026-12-05) : le prix ANNONCÉ au patient est appliqué quand il est plus bas que le prix de la caisse,
/// relu par le serveur (jamais du poste) ; il suit les règles des remises (jamais en tiers payant ni sur un produit remboursable, jamais sur le SHP) et la caisse le dit.
/// </summary>
public class PrixRetraitQaribTests
{
    private const string Reservation = "0b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b11";

    private sealed class RegistreFactice(Dictionary<long, (decimal, int)>? prix) : IPrixRetraitsQarib
    {
        public void Retenir(string reservationId, IReadOnlyList<LigneRetraitOuverte> lignes, DateTime expireLeUtc) { }
        public IReadOnlyDictionary<long, (decimal Prix, int Quantite)>? Lire(string reservationId) =>
            reservationId == Reservation ? prix?.ToDictionary(x => x.Key, x => (x.Value.Item1, x.Value.Item2)) : null;
    }

    private static Encaisser Cas(VentesEspion ventes, Dictionary<long, (decimal, int)>? annonces, JournalEspion? journal = null) =>
        new(new CatalogueEnMemoire(), new PatientsEnMemoire(), ventes, new SessionsEnMemoire(), new DroitsFactices("caisse.vendre", Permissions.PatientsRetirer) { RemiseMax = 0 },
            new HorlogeFixe(CatalogueEnMemoire.Aujourdhui), new ScansEnMemoire(), journal: journal, prixRetraits: new RegistreFactice(annonces));

    private static CommandeVente Retrait(long produit, long lot, int quantite = 1) =>
        CaisseApplicationTests.Commande(produit, lot, quantite) with { ReservationQarib = Reservation };

    [Fact]
    public async Task Le_prix_annonce_plus_bas_est_applique_sans_droit_de_remise_et_le_bandeau_le_dit()
    {
        var ventes = new VentesEspion();
        var cas = Cas(ventes, new() { [11] = (800m, 1) });
        var apercu = await cas.CalculerAsync(Retrait(11, 110), 5);
        Assert.Equal((1000m, 200m, 800m), (apercu.MontantBrut, apercu.MontantRemise, apercu.PartPatient));
        var q = Assert.Single(apercu.PrixQarib!);
        Assert.Equal((PrixAnnonceStatut.Applique, 800m, 1000m, 800m), (q.Statut, q.PrixAnnonce, q.PrixCaisse, q.PrixApplique));
        Assert.Contains("appliqué", q.Message);

        await cas.ExecuterAsync(Retrait(11, 110), 5, "Caisse 1");
        Assert.Equal((800m, 200m), (ventes.Recu!.Vente.PartPatient, ventes.Recu.Vente.Lignes[0].ReductionAuto));
        Assert.Equal(0m, ventes.Recu.Vente.Lignes[0].ReductionManuelle);
    }

    [Fact]
    public async Task Le_prix_annonce_plus_eleve_ou_egal_laisse_le_prix_de_la_caisse()
    {
        var apercu = await Cas(new VentesEspion(), new() { [11] = (1200m, 1) }).CalculerAsync(Retrait(11, 110), 5);
        Assert.Equal(1000m, apercu.PartPatient);
        Assert.Equal(PrixAnnonceStatut.CaisseInferieure, apercu.PrixQarib![0].Statut);
        Assert.Equal(0m, apercu.MontantRemise);
    }

    [Fact]
    public async Task Un_produit_remboursable_garde_son_prix_reglemente_meme_si_le_prix_annonce_est_plus_bas()
    {
        var apercu = await Cas(new VentesEspion(), new() { [2] = (300m, 1) }).CalculerAsync(Retrait(2, 20), 5);
        Assert.Equal(350m, apercu.PartPatient);
        Assert.Equal(PrixAnnonceStatut.Remboursable, apercu.PrixQarib![0].Statut);
        Assert.Contains("réglementé", apercu.PrixQarib[0].Message);
    }

    [Fact]
    public async Task En_tiers_payant_le_prix_de_la_caisse_est_garde_et_le_dit()
    {
        var commande = Retrait(11, 110) with { TiersPayant = true, OrganismeId = 1, TauxTiersPayant = 80, PatientId = 3 };
        var apercu = await Cas(new VentesEspion(), new() { [11] = (800m, 1) }).CalculerAsync(commande, 5);
        Assert.Equal(1000m, apercu.MontantBrut);
        Assert.Equal(0m, apercu.MontantRemise);
        Assert.Equal(PrixAnnonceStatut.TiersPayant, apercu.PrixQarib![0].Statut);
    }

    [Fact]
    public async Task Une_reservation_inconnue_du_serveur_n_ouvre_aucun_prix_annonce()
    {
        var apercu = await Cas(new VentesEspion(), null).CalculerAsync(Retrait(11, 110), 5);
        Assert.Equal(1000m, apercu.PartPatient);
        Assert.Equal(PrixAnnonceStatut.NonVerifie, apercu.PrixQarib![0].Statut);
    }

    [Fact]
    public async Task Le_prix_annonce_ne_vaut_que_pour_les_boites_reservees()
    {
        var apercu = await Cas(new VentesEspion(), new() { [11] = (800m, 1) }).CalculerAsync(Retrait(11, 110, quantite: 3), 5);
        Assert.Equal((3000m, 200m, 2800m), (apercu.MontantBrut, apercu.MontantRemise, apercu.PartPatient));
        Assert.Equal(1, apercu.PrixQarib![0].Boites);
    }

    [Fact]
    public async Task Le_SHP_n_est_jamais_reduit()
    {
        // Sintrom (liste I) : 280 DA + SHP 2,50 DA ; prix annoncé 1 DA : la réduction s'arrête au prix hors SHP (le SHP n'est jamais réduit)
        var apercu = await Cas(new VentesEspion(), new() { [9] = (1m, 1) }).CalculerAsync(Retrait(9, 90), 5);
        Assert.Equal(2.5m, apercu.PartPatient);
        Assert.Equal(PrixAnnonceStatut.HorsShp, apercu.PrixQarib![0].Statut);
    }

    [Fact]
    public async Task Une_vente_ordinaire_n_a_aucun_prix_qarib()
    {
        var apercu = await Cas(new VentesEspion(), new() { [11] = (800m, 1) }).CalculerAsync(CaisseApplicationTests.Commande(11, 110), 5);
        Assert.Null(apercu.PrixQarib);
        Assert.Equal(1000m, apercu.PartPatient);
    }

    [Fact]
    public async Task L_encaissement_journalise_le_prix_annonce_et_le_prix_de_la_caisse()
    {
        var journal = new JournalEspion();
        var ventes = new VentesEspion();
        await Cas(ventes, new() { [11] = (800m, 1) }, journal).ExecuterAsync(Retrait(11, 110), 5, "Caisse 1");
        var i = journal.Actions.IndexOf(Encaisser.ActionPrixRetraitQarib);
        Assert.True(i >= 0);
        Assert.Equal(Reservation, journal.Details[i]["reservation"]);
        Assert.Equal(200m, journal.Details[i]["reduction_totale"]);
    }
}
