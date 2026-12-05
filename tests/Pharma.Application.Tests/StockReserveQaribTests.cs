using Pharma.Application.Patients.Qarib;

namespace Pharma.Application.Tests;

/// <summary>Script 215 : le stock réservé pour une ordonnance Tracodex Qarib est retiré de la vente ; « J'ai » est décidé d'après le stock libre.</summary>
public class StockReserveQaribTests
{
    private static readonly string Dossier = Guid.NewGuid().ToString("D");

    [Fact]
    public void J_ai_reste_coche_seulement_si_le_stock_libre_couvre_la_quantite()
    {
        var lignes = new List<LigneProposee> { new(1, 2, true, 100m), new(2, 3, true, 50m), new(3, 1, false, null) };
        var stock = new Dictionary<long, int> { [1] = 5, [2] = 1, [3] = 9 };

        var r = RegleStockReserveQarib.AppliquerStock(lignes, stock);

        Assert.True(r[0].EnStock);
        Assert.Equal(100m, r[0].Prix);
        Assert.False(r[1].EnStock);      // 1 sur 3 : à compléter dans une autre officine
        Assert.Null(r[1].Prix);          // plus de prix annoncé pour une ligne à compléter
        Assert.False(r[2].EnStock);      // décochée par le pharmacien : jamais recochée par le serveur
    }

    [Fact]
    public void Un_produit_sans_lot_est_en_rupture()
    {
        var r = RegleStockReserveQarib.AppliquerStock([new LigneProposee(7, 1, true, 10m)], new Dictionary<long, int>());
        Assert.False(r[0].EnStock);
    }

    [Fact]
    public void Seules_les_lignes_j_ai_sont_mises_de_cote()
    {
        var a = RegleStockReserveQarib.AMettreDeCote([new LigneProposee(1, 2, true, 1m), new LigneProposee(2, 4, false, null)]);
        var l = Assert.Single(a);
        Assert.Equal((1L, 2), (l.ProduitId, l.Quantite));
    }

    [Fact]
    public void Le_miroir_regroupe_les_lignes_par_produit_et_ecarte_les_identifiants_invalides()
    {
        var expire = new DateTime(2026, 12, 6, 9, 45, 0, DateTimeKind.Utc);
        var valide = new ReservationCentrale(Guid.NewGuid().ToString("D"), Dossier, "principale", "Karim", "E3QC", expire,
            [new LigneRetraitCentrale(1, 10, 1, 485m), new LigneRetraitCentrale(2, 10, 2, 485m), new LigneRetraitCentrale(3, 11, 0, 1m)]);
        var invalide = valide with { ReservationId = "pas-un-guid" };

        var m = RegleStockReserveQarib.Miroir([valide, invalide]);

        var r = Assert.Single(m);
        Assert.Equal(expire, r.ExpireLeUtc);
        var l = Assert.Single(r.Lignes);   // quantité nulle écartée, lignes du même produit cumulées
        Assert.Equal((10L, 3), (l.ProduitId, l.Quantite));
    }

    [Fact]
    public void La_mise_de_cote_provisoire_dure_24_heures_comme_la_reservation()
    {
        Assert.Equal(TimeSpan.FromHours(24), RegleStockReserveQarib.DelaiProvisoire);
    }
}
