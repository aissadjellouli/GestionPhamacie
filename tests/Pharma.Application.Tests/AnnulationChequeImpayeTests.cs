using Pharma.Application.Caisse;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests;

/// <summary>
/// Annulation d'une vente payée par un chèque revenu impayé (décision du titulaire du 2026-12-16) : le chèque n'a jamais été encaissé,
/// la vente s'annule comme une vente à crédit : la dette diminue, rien n'est rendu ; ce que le patient a payé depuis suit le circuit
/// du trop-payé (solder d'autres dettes avec son accord, rembourser ou laisser en avoir).
/// </summary>
public partial class AnnulationTests
{
    private static VenteAnnulable VenteChequeImpaye(decimal solde, decimal payeDepuis) =>
        Vente(caisseOuverte: true, mode: "cheque", solde: solde) with { PatientId = 7, PayeSurVente = payeDepuis, ChequeImpaye = true };

    [Fact]
    public async Task Cheque_revenu_impaye_rien_n_est_rendu_la_dette_diminue()
    {
        // Aucune caisse ouverte : rien ne sort du tiroir
        var (cas, stock, journal) = Monter(VenteChequeImpaye(solde: 470, payeDepuis: 0), new SessionsEnMemoire { Ouverte = null });
        var r = await cas.ExecuterAsync(12, "Erreur de produit", 5, "Caisse 1", null, null);
        Assert.Equal((0m, "credit", 470m), (r.ARendre, r.Mode, r.DetteDiminuee));
        Assert.Equal((0m, 470m, false), (stock.Ecrite!.MontantRembourse, stock.Ecrite.ReductionDette, stock.Ecrite.AccordClient));
        Assert.Contains("vente_annulee", journal.Actions);
    }

    [Fact]
    public async Task Cheque_revenu_impaye_en_partie_repaye_le_paye_suit_le_circuit_du_trop_paye()
    {
        // 470 DA impayés, 300 DA repayés depuis : dette diminuée de 170, les 300 DA réellement versés sont à répartir (choix obligatoire)
        var (cas, stock, _) = Monter(VenteChequeImpaye(solde: 170, payeDepuis: 300));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(12, "Erreur", 5, "Caisse 1", null, null));
        var r = await cas.ExecuterAsync(12, "Erreur", 5, "Caisse 1", null, null, tropPayeRembourse: 300);
        Assert.Equal((300m, "especes", 170m), (r.ARendre, r.Mode, r.DetteDiminuee));
        Assert.Equal(170m, stock.Ecrite!.ReductionDette);
    }

    [Fact]
    public async Task Cheque_encaisse_le_circuit_habituel_reste_inchange()
    {
        var (cas, _, _) = Monter(Vente(caisseOuverte: true, mode: "cheque"));
        var r = await cas.ExecuterAsync(12, "Erreur", 5, "Caisse 1", null, null);
        Assert.Equal((470m, "cheque", 0m), (r.ARendre, r.Mode, r.DetteDiminuee));
    }
}
