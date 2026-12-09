using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests.Stock;

/// <summary>Historique du 2026-12-09 (« go points 1 à 4 ») : totaux de la liste, historique d'un confrère, balance par produit, balance à une date.</summary>
public partial class EchangesOfficinesTests
{
    [Fact]
    public async Task Totaux_reprennent_le_filtre_de_la_liste_et_l_ecart_est_donne_moins_recu()
    {
        var b = new Faux();
        var t = await new ConsulterEchanges(b).TotauxAsync(new FiltreEchanges(10, "donne", Aujourdhui.AddDays(-30), Aujourdhui, "  Doli  "));
        Assert.Equal(300m, t.Ecart);
        Assert.Equal("Doli", b.FiltreTotaux!.Produit);
        await Assert.ThrowsAsync<RegleMetierException>(() => new ConsulterEchanges(b).TotauxAsync(new FiltreEchanges(Du: Aujourdhui, Au: Aujourdhui.AddDays(-1))));
        await Assert.ThrowsAsync<RegleMetierException>(() => new ConsulterEchanges(b).TotauxAsync(new FiltreEchanges(Sens: "autre")));
    }

    [Fact]
    public async Task Historique_exige_un_confrere_connu_et_une_periode_dans_l_ordre()
    {
        var b = new Faux();
        var h = await new ConsulterEchanges(b).HistoriqueAsync(10, Aujourdhui.AddMonths(-1), Aujourdhui, new DemandePage(1, 20));
        Assert.Equal("Pharmacie du Centre", h.Confrere);
        await Assert.ThrowsAsync<RegleMetierException>(() => new ConsulterEchanges(b).HistoriqueAsync(99, Aujourdhui, Aujourdhui, new DemandePage(1, 20)));
        await Assert.ThrowsAsync<RegleMetierException>(() => new ConsulterEchanges(b).HistoriqueAsync(10, Aujourdhui, Aujourdhui.AddDays(-1), new DemandePage(1, 20)));
    }

    [Fact]
    public async Task Balance_par_produit_et_a_une_date()
    {
        var b = new Faux();
        await new ConsulterEchanges(b).BalanceParProduitAsync(null, Aujourdhui.AddYears(-1), Aujourdhui, " Amox ", new DemandePage(1, 20));
        Assert.Equal("Amox", b.FiltreTotaux!.Produit);
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            new ConsulterEchanges(b).BalanceParProduitAsync(null, Aujourdhui, Aujourdhui.AddDays(-1), null, new DemandePage(1, 20)));
        var d = await new ConsulterEchanges(b).BalanceALaDateAsync(Aujourdhui, false, new DemandePage(1, 20));
        Assert.Equal(0, d.Totaux.SoldeFin);
    }
}
