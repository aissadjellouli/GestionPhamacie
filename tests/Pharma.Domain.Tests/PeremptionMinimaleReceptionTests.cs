using Pharma.Domain.Achats;
using Pharma.Domain.Commun;

namespace Pharma.Domain.Tests;

/// <summary>Durée minimale de péremption à la réception (script 255, décision du titulaire du 2026-12-15).</summary>
public class PeremptionMinimaleReceptionTests
{
    private static readonly DateOnly Aujourdhui = new(2026, 12, 15);

    private static LigneReceptionSaisie Ligne(string lot, DateOnly peremption) => new(1, "Doliprane", lot, peremption, 10, 100m);

    [Fact]
    public void Lot_qui_perime_avant_six_mois_est_court()
    {
        var lots = RegleAchats.PeremptionsCourtes([Ligne("L1", Aujourdhui.AddMonths(3)), Ligne("L2", Aujourdhui.AddYears(2))], Aujourdhui, 6);
        var lot = Assert.Single(lots);
        Assert.Equal(("L1", Aujourdhui.AddMonths(3)), (lot.NumeroLot, lot.DatePeremption));
        Assert.Equal(Aujourdhui.AddMonths(3).DayNumber - Aujourdhui.DayNumber, lot.JoursRestants);
    }

    [Fact]
    public void Lot_perimant_pile_a_la_limite_est_accepte() =>
        Assert.Empty(RegleAchats.PeremptionsCourtes([Ligne("L1", Aujourdhui.AddMonths(6))], Aujourdhui, 6));

    [Fact]
    public void Lot_deja_perime_laisse_au_controle_du_lot_perime() =>
        Assert.Empty(RegleAchats.PeremptionsCourtes([Ligne("L1", Aujourdhui)], Aujourdhui, 6));

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Zero_desactive_le_controle(int mois) =>
        Assert.Empty(RegleAchats.PeremptionsCourtes([Ligne("L1", Aujourdhui.AddDays(10))], Aujourdhui, mois));

    [Theory]
    [InlineData(0)]
    [InlineData(6)]
    [InlineData(60)]
    public void Reglage_dans_les_bornes_accepte(int mois) => RegleAchats.VerifierPeremptionMinMois(mois);

    [Theory]
    [InlineData(-1)]
    [InlineData(61)]
    public void Reglage_hors_bornes_refuse(int mois) =>
        Assert.Equal("peremption_min_mois", Assert.Throws<RegleMetierException>(() => RegleAchats.VerifierPeremptionMinMois(mois)).Champ);

    [Fact]
    public void Message_nomme_le_lot_et_la_duree()
    {
        var lots = RegleAchats.PeremptionsCourtes([Ligne("L7", Aujourdhui.AddDays(40))], Aujourdhui, 6);
        var message = RegleAchats.MessagePeremptionCourte(lots, 6);
        Assert.Contains("minimum 6 mois", message);
        Assert.Contains("Doliprane, lot L7", message);
        Assert.Contains("dans 40 jours", message);
    }
}
