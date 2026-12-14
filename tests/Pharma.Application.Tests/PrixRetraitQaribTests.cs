using Pharma.Application.Caisse;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests;

/// <summary>
/// Tracodex Qarib, retrait à la caisse (décision du titulaire, 2026-12-13) : Qarib ne donne JAMAIS de prix. Le retrait d'une réservation est un
/// encaissement ordinaire, au prix de la caisse ; aucun prix « annoncé », aucune réduction automatique, aucune entrée « retrait_qarib_prix » au journal.
/// </summary>
public class PrixRetraitQaribTests
{
    private const string Reservation = "0b3c8c1e-1f4e-4a54-9d5e-3a6c2f0a7b11";

    private static Encaisser Cas(VentesEspion ventes, JournalEspion? journal = null) =>
        new(new CatalogueEnMemoire(), new PatientsEnMemoire(), ventes, new SessionsEnMemoire(), new DroitsFactices("caisse.vendre", Permissions.PatientsRetirer) { RemiseMax = 0 },
            new HorlogeFixe(CatalogueEnMemoire.Aujourdhui), new ScansEnMemoire(), journal: journal);

    private static CommandeVente Retrait(long produit, long lot, int quantite = 1) =>
        CaisseApplicationTests.Commande(produit, lot, quantite) with { ReservationQarib = Reservation };

    [Fact]
    public async Task Le_retrait_est_encaisse_au_prix_de_la_caisse_sans_reduction()
    {
        var ventes = new VentesEspion();
        var cas = Cas(ventes);
        var apercu = await cas.CalculerAsync(Retrait(11, 110), 5);
        Assert.Equal((1000m, 0m, 1000m), (apercu.MontantBrut, apercu.MontantRemise, apercu.PartPatient));

        await cas.ExecuterAsync(Retrait(11, 110), 5, "Caisse 1");
        Assert.Equal(1000m, ventes.Recu!.Vente.PartPatient);
        Assert.Equal((0m, 0m), (ventes.Recu.Vente.Lignes[0].ReductionAuto, ventes.Recu.Vente.Lignes[0].ReductionManuelle));
    }

    [Fact]
    public async Task Le_retrait_ou_la_vente_ordinaire_donnent_le_meme_prix()
    {
        var retrait = await Cas(new VentesEspion()).CalculerAsync(Retrait(11, 110, quantite: 3), 5);
        var ordinaire = await Cas(new VentesEspion()).CalculerAsync(CaisseApplicationTests.Commande(11, 110, 3), 5);
        Assert.Equal((ordinaire.MontantBrut, ordinaire.MontantRemise, ordinaire.PartPatient), (retrait.MontantBrut, retrait.MontantRemise, retrait.PartPatient));
    }

    [Fact]
    public async Task L_encaissement_n_ecrit_plus_aucun_prix_qarib_au_journal()
    {
        var journal = new JournalEspion();
        await Cas(new VentesEspion(), journal).ExecuterAsync(Retrait(11, 110), 5, "Caisse 1");
        Assert.DoesNotContain(Encaisser.ActionPrixRetraitQarib, journal.Actions);
    }
}
