using Pharma.Application.Commun;
using Pharma.Application.Rapports;
using Pharma.Application.Securite;
using Pharma.Domain.Rapports;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests;

/// <summary>
/// Rapport « Par vendeur » (2026-12-07) : chiffre d'affaires, remises, dons, bénéficiaires, ventes annulées (les siennes et celles qu'il a
/// annulées) ; réservé au titulaire, en plus du droit des rapports.
/// </summary>
public class VentesParVendeurTests
{
    private static readonly PeriodeRapport Mois = PeriodeRapport.Calculer(TypePeriode.Mois, new DateOnly(2026, 12, 7));

    private sealed class Depot : IVentesParVendeur
    {
        public bool Lu { get; private set; }
        public Task<IReadOnlyList<ActiviteVendeur>> ParVendeurAsync(DateOnly du, DateOnly au, CancellationToken ct = default)
        {
            Lu = true;
            return Task.FromResult<IReadOnlyList<ActiviteVendeur>>([
                new(2, "Amel", 10, 9000, 2, 300, 1, 50, 3, 1, 400, 0, 0),
                new(3, "Samir", 20, 15000, 0, 0, 4, 900, 2, 2, 700, 1, 250),
                new(1, "Titulaire", 0, 0, 0, 0, 0, 0, 0, 0, 0, 2, 850)]);   // n'a rien vendu, mais a annulé deux ventes
        }
    }

    [Fact]
    public async Task Sans_le_droit_des_rapports_refus_sans_lecture()
    {
        var depot = new Depot();
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new ObtenirVentesParVendeur(depot, new DroitsFactices(Permissions.CaisseVendre) { Titulaire = true }).ExecuterAsync(Mois, 7));
        Assert.Equal(Permissions.RapportsVentes, e.Permission);
        Assert.False(depot.Lu);
    }

    [Fact]
    public async Task Un_employe_qui_n_est_pas_le_titulaire_est_refuse_sans_lecture()
    {
        var depot = new Depot();
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new ObtenirVentesParVendeur(depot, new DroitsFactices(Permissions.RapportsVentes, Permissions.PatientsHistorique)).ExecuterAsync(Mois, 7));
        Assert.Equal(PermissionServiceExtensions.MarqueTitulaire, e.Permission);
        Assert.False(depot.Lu);
    }

    [Fact]
    public async Task Titulaire_vendeurs_du_plus_gros_chiffre_au_plus_petit_et_total()
    {
        var r = await new ObtenirVentesParVendeur(new Depot(), new DroitsFactices(Permissions.RapportsVentes) { Titulaire = true }).ExecuterAsync(Mois, 7);

        Assert.Equal(["Samir", "Amel", "Titulaire"], r.Vendeurs.Select(v => v.Employe));
        Assert.Equal((2, 250m), (r.Vendeurs[0].AnnuleesVendues, r.Vendeurs[0].MontantAnnuleesParLui));
        // Total : sommes ; les patients bénéficiaires ne s'additionnent pas (un patient peut être servi par deux vendeurs)
        Assert.Equal(new ActiviteVendeur(0, "Total", 30, 24000, 2, 300, 5, 950, 0, 3, 1100, 3, 1100), r.Total);
    }
}
