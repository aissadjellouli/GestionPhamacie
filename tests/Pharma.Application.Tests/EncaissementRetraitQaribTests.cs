using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests;

/// <summary>
/// Tracodex Qarib, lot E3 : l'encaissement d'un retrait suit EXACTEMENT les règles de la caisse. Le droit « patients.retirer » s'ajoute, rien ne se retire : session de caisse,
/// ordonnance, droit de délivrer un psychotrope, vente sans ordonnance restent exigés ; la réservation est transmise à l'enregistrement (même transaction que la vente).
/// </summary>
public class EncaissementRetraitQaribTests
{
    private const string Reservation = "0b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b11";

    private static Encaisser Cas(VentesEspion ventes, SessionsEnMemoire? sessions, params string[] droits) =>
        new(new CatalogueEnMemoire(), new PatientsEnMemoire(), ventes, sessions ?? new SessionsEnMemoire(), new DroitsFactices(droits), new HorlogeFixe(CatalogueEnMemoire.Aujourdhui),
            new ScansEnMemoire());

    private static CommandeVente Retrait(long produit = 2, long lot = 20, string? reservation = Reservation) =>
        CaisseApplicationTests.Commande(produit, lot) with { ReservationQarib = reservation };

    [Fact]
    public async Task Le_retrait_est_transmis_a_l_enregistrement_avec_la_vente()
    {
        var ventes = new VentesEspion();
        var r = await Cas(ventes, null, "caisse.vendre", Permissions.PatientsRetirer).ExecuterAsync(Retrait(), 5, "Caisse 1");
        Assert.Equal(Reservation, ventes.Recu!.ReservationQarib);
        Assert.Equal(1, ventes.Enregistrements);
        Assert.Equal("T-000001", r.Numero);
    }

    [Fact]
    public async Task Une_vente_ordinaire_ne_porte_aucune_reservation_et_n_exige_pas_le_droit_de_retrait()
    {
        var ventes = new VentesEspion();
        await Cas(ventes, null, "caisse.vendre").ExecuterAsync(CaisseApplicationTests.Commande(2, 20), 5, "Caisse 1");
        Assert.Null(ventes.Recu!.ReservationQarib);
    }

    [Fact]
    public async Task Sans_le_droit_patients_retirer_le_retrait_est_refuse_et_rien_n_est_enregistre()
    {
        var ventes = new VentesEspion();
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() => Cas(ventes, null, "caisse.vendre").ExecuterAsync(Retrait(), 5, "Caisse 1"));
        Assert.Equal(Permissions.PatientsRetirer, e.Permission);
        Assert.Null(ventes.Recu);
    }

    [Theory]
    [InlineData("pas-un-identifiant")]
    [InlineData("")]
    [InlineData("0b3c8c1e1f4e4a549d5e3a6c2f0a7b11")]   // sans tirets : le central ne reconnaît que la forme canonique
    public async Task Une_reservation_mal_formee_est_refusee_sur_son_champ(string reservation)
    {
        var ventes = new VentesEspion();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => Cas(ventes, null, "caisse.vendre", Permissions.PatientsRetirer).ExecuterAsync(Retrait(reservation: reservation), 5, "Caisse 1"));
        Assert.Equal("reservation", e.Champ);
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Sans_caisse_ouverte_le_retrait_est_refuse_comme_toute_vente()
    {
        var ventes = new VentesEspion();
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() =>
            Cas(ventes, new SessionsEnMemoire { Ouverte = null }, "caisse.vendre", Permissions.PatientsRetirer).ExecuterAsync(Retrait(), 5, "Caisse 1"));
        Assert.Contains("Ouvrez la caisse", ex.Message);
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Un_produit_de_liste_I_sans_ordonnance_reste_refuse_malgre_le_retrait()
    {
        var ventes = new VentesEspion();
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() =>
            Cas(ventes, null, "caisse.vendre", Permissions.PatientsRetirer).ExecuterAsync(Retrait(9, 90), 5, "Caisse 1"));
        Assert.Equal("caisse.vendre_sans_ordonnance", e.Permission);
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Un_psychotrope_reste_refuse_sans_le_droit_de_delivrer_malgre_le_retrait()
    {
        var ventes = new VentesEspion();
        var ordonnance = new OrdonnanceSaisie(1, CatalogueEnMemoire.Aujourdhui, null);
        await Assert.ThrowsAsync<DroitRefuseException>(() =>
            Cas(ventes, null, "caisse.vendre", Permissions.PatientsRetirer)
                .ExecuterAsync(Retrait(7, 70) with { PatientId = 3, Ordonnance = ordonnance }, 5, "Caisse 1"));
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Un_psychotrope_delivre_avec_le_droit_s_inscrit_au_registre_meme_dans_un_retrait()
    {
        var ventes = new VentesEspion();
        var ordonnance = new OrdonnanceSaisie(1, CatalogueEnMemoire.Aujourdhui, "ORD-1", "0123456789abcdef0123456789abcdef.jpg", DureeTraitementJours: 30);
        await Cas(ventes, null, "caisse.vendre", "psychotropes.delivrer", Permissions.PatientsRetirer)
            .ExecuterAsync(Retrait(7, 70) with { PatientId = 3, Ordonnance = ordonnance }, 5, "Caisse 1");
        Assert.Contains(7L, ventes.Recu!.ProduitsSousRegistre);
        Assert.Equal(Reservation, ventes.Recu.ReservationQarib);
    }

    [Fact]
    public async Task Le_meme_panier_renvoye_ne_cree_pas_une_seconde_vente_ni_une_seconde_ligne_de_retrait()
    {
        var ventes = new VentesEspion();
        var cle = Guid.NewGuid();
        var cas = Cas(ventes, null, "caisse.vendre", Permissions.PatientsRetirer);
        await cas.ExecuterAsync(Retrait() with { CleEncaissement = cle }, 5, "Caisse 1");
        await cas.ExecuterAsync(Retrait() with { CleEncaissement = cle }, 5, "Caisse 1");
        Assert.Equal(1, ventes.Enregistrements);
    }
}
