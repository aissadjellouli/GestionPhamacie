using Pharma.Application.Caisse;
using Pharma.Application.Mobile;
using Pharma.Application.Psychotropes;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Alerte « données en plus non lues » du Data Matrix à la caisse et à l'inventaire (2026-12-14) : même texte qu'à la réception, non
/// bloquante, sans changer ce qui est lu ; un lot, une série ou une péremption non lus ne sont jamais déduits.
/// </summary>
public class AlerteDataMatrixScanTests
{
    private const char Gs = (char)29;
    private const string Gtin = "06130000000107";
    private static readonly DateOnly Peremption = new(2028, 1, 31);

    /// <summary>Lot et péremption lus ; la série peut être cachée dans l'AI 240 sans séparateur : elle n'est pas lue.</summary>
    private static readonly string SerieCachee = "01" + Gtin + "17280131" + "10SIN4-26" + Gs + "240REF21SERIE01";
    /// <summary>Péremption lue ; le lot peut être caché dans l'AI 240 sans séparateur : il n'est pas lu.</summary>
    private static readonly string LotCache = "01" + Gtin + "17280131" + "240REF10SIN4-26";
    /// <summary>Lot lu ; la péremption peut être cachée dans l'AI 240 sans séparateur : elle n'est pas lue.</summary>
    private static readonly string PeremptionCachee = "01" + Gtin + "10SIN4-26" + Gs + "240REF17280131";

    // ---- Texte commun ----

    [Fact]
    public void Texte_de_l_alerte_identique_au_serveur_et_au_poste()
    {
        Assert.Equal(Gs1DataMatrix.AlerteDonneesNonLues, LectureDataMatrix.AlerteDonneesNonLues);
        Assert.Equal("Données en plus non lues : vérifiez le lot, la série et la péremption sur la boîte.", LectureDataMatrix.AlerteDonneesNonLues);
        Assert.Equal("Sintrom 4 mg cp : " + LectureDataMatrix.AlerteDonneesNonLues, LectureDataMatrix.Alerte("Sintrom 4 mg cp"));
        Assert.Equal(LectureDataMatrix.AlerteDonneesNonLues, LectureDataMatrix.Alerte(null));
    }

    [Theory]
    [MemberData(nameof(CodesAmbigus))]
    public void Codes_d_essai_ambigus(string code)
    {
        Assert.True(Gs1DataMatrix.DonneesNonLuesDans(code));
    }

    public static TheoryData<string> CodesAmbigus => [SerieCachee, LotCache, PeremptionCachee];

    // ---- Caisse : scan au comptoir ----

    private static ControlerBoiteCaisse Caisse(MobileEnMemoire m) =>
        new(m, new DroitsFactices("caisse.vendre"), new HorlogeFixe(MobileEnMemoire.Aujourdhui));

    [Fact]
    public async Task Caisse_boite_servie_avec_l_alerte_et_la_serie_non_lue_jamais_deduite()
    {
        var m = new MobileEnMemoire();
        var scan = await Caisse(m).LireAsync(SerieCachee, 3);
        Assert.True(scan.DonneesNonLues);
        Assert.Equal(70, scan.Boite!.Lot.LotId);   // non bloquant : la boîte est servie comme avant
        Assert.Equal((Gtin, (string?)"SIN4-26", (string?)null, (DateOnly?)Peremption), m.DernierDataMatrix);
    }

    [Fact]
    public async Task Caisse_lot_non_lu_aucun_lot_designe_mais_l_alerte_reste()
    {
        var m = new MobileEnMemoire { ParDataMatrix = new(7, null, "produit", null) };
        var scan = await Caisse(m).LireAsync(LotCache, 3);
        Assert.Null(scan.Boite);                  // la caisse cherche le produit, comme pour un code du fabricant
        Assert.True(scan.DonneesNonLues);
        Assert.Null(m.DernierDataMatrix!.Value.Lot);
        Assert.Equal(Peremption, m.DernierDataMatrix!.Value.Peremption);
    }

    [Fact]
    public async Task Caisse_peremption_non_lue_jamais_deduite()
    {
        var m = new MobileEnMemoire();
        var scan = await Caisse(m).LireAsync(PeremptionCachee, 3);
        Assert.True(scan.DonneesNonLues);
        Assert.Equal(((string?)"SIN4-26", (DateOnly?)null), (m.DernierDataMatrix!.Value.Lot, m.DernierDataMatrix.Value.Peremption));
    }

    [Fact]
    public async Task Caisse_refus_porte_aussi_l_alerte()
    {
        var m = new MobileEnMemoire { ParDataMatrix = new(7, 70, "boite", "vendue") };
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => Caisse(m).LireAsync(SerieCachee, 3));
        Assert.Contains("plus en stock", ex.Message);
        Assert.EndsWith(Gs1DataMatrix.AlerteDonneesNonLues, ex.Message);
    }

    [Fact]
    public async Task Caisse_sans_donnees_en_plus_aucune_alerte()
    {
        var m = new MobileEnMemoire();
        Assert.False((await Caisse(m).LireAsync(MobileEnMemoire.DataMatrix, 3)).DonneesNonLues);
        Assert.False((await Caisse(m).LireAsync(MobileEnMemoire.Ean, 3)).DonneesNonLues);
        // ExecuterAsync rend toujours la même boîte que LireAsync
        Assert.Equal(70, (await Caisse(m).ExecuterAsync(SerieCachee, 3))!.Lot.LotId);
        var refus = await Assert.ThrowsAsync<RegleMetierException>(() =>
            Caisse(new MobileEnMemoire { ParDataMatrix = new(7, 70, "boite", "vendue") }).LireAsync(MobileEnMemoire.DataMatrix, 3));
        Assert.DoesNotContain(Gs1DataMatrix.AlerteDonneesNonLues, refus.Message);
    }

    // ---- Caisse : remboursement sans ticket (boîte rapportée) ----

    private static (RechercherVenteParBoite Cas, MobileEnMemoire Codes, VentesParBoiteEnMemoire Ventes) Remboursement()
    {
        var codes = new MobileEnMemoire { ParDataMatrix = new(7, null, "produit", null) };
        var ventes = new VentesParBoiteEnMemoire();
        var vendue = new VenteAnnulable(12, "T-000012", new DateTime(2026, 11, 6, 10, 0, 0), "Vendeur Fictif", null, 300, 300, 0, "especes", "validee",
            false, false, []);
        return (new RechercherVenteParBoite(codes, ventes, new AnnulationsEnMemoire(vendue), new HorlogeFixe(MobileEnMemoire.Aujourdhui)), codes, ventes);
    }

    [Fact]
    public async Task Remboursement_lot_non_lu_alerte_et_recherche_sans_lot()
    {
        var (cas, codes, ventes) = Remboursement();
        var r = await cas.ExecuterAsync(LotCache, null, null, null);
        Assert.True(r.DonneesNonLues);
        Assert.Null(r.Lot);
        Assert.Null(codes.DernierDataMatrix!.Value.Lot);
        Assert.Null(ventes.Demande!.Value.NumeroLot);   // ventes du produit, jamais d'un lot déduit
    }

    [Fact]
    public async Task Remboursement_lot_tape_par_le_caissier_garde_avec_l_alerte()
    {
        var (cas, _, ventes) = Remboursement();
        var r = await cas.ExecuterAsync(LotCache, null, null, " sin4-26 ");
        Assert.True(r.DonneesNonLues);
        Assert.Equal("SIN4-26", ventes.Demande!.Value.NumeroLot);
    }

    [Fact]
    public async Task Remboursement_code_inconnu_refus_avec_l_alerte()
    {
        var (cas, codes, _) = Remboursement();
        codes.ParDataMatrix = null;
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(SerieCachee, null, null, null));
        Assert.StartsWith("Code inconnu", ex.Message);
        Assert.EndsWith(Gs1DataMatrix.AlerteDonneesNonLues, ex.Message);
        Assert.Equal("code_boite", ex.Champ);
    }

    [Fact]
    public async Task Remboursement_sans_donnees_en_plus_aucune_alerte()
    {
        var (cas, _, _) = Remboursement();
        Assert.False((await cas.ExecuterAsync(MobileEnMemoire.DataMatrix, null, null, null)).DonneesNonLues);
        Assert.False((await cas.ExecuterAsync(MobileEnMemoire.Ean, null, null, null)).DonneesNonLues);
    }

    // ---- Inventaire : comptage d'un rayon, des produits sensibles et des psychotropes (trimestriel) ----

    [Theory]
    [InlineData("C")]
    [InlineData(CommencerInventaireSensibles.Rayon)]
    [InlineData(InventairePsychotropes.Rayon)]
    public async Task Inventaire_boite_comptee_avec_l_alerte(string rayon)
    {
        var depot = new InventairesEnMemoire();
        depot.Detail = depot.Detail with { Rayon = rayon };
        var r = await new ScannerBoiteInventaire(depot, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, PeremptionCachee, 2);
        Assert.True(r.DonneesNonLues);
        Assert.Equal((2L, 7), (r.LigneId, r.Compte));   // non bloquant : la boîte est comptée comme avant
    }

    [Fact]
    public async Task Inventaire_lot_non_designe_refus_avec_l_alerte()
    {
        var depot = new InventairesEnMemoire { LotScanne = null };
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() =>
            new ScannerBoiteInventaire(depot, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, LotCache, 2));
        Assert.StartsWith("Ce code ne désigne pas un lot précis", ex.Message);
        Assert.EndsWith(Gs1DataMatrix.AlerteDonneesNonLues, ex.Message);
    }

    [Fact]
    public async Task Inventaire_sans_donnees_en_plus_aucune_alerte()
    {
        var cas = new ScannerBoiteInventaire(new InventairesEnMemoire(), new DroitsFactices("stock.ajuster"));
        Assert.False((await cas.ExecuterAsync(5, MobileEnMemoire.DataMatrix, 2)).DonneesNonLues);
        Assert.False((await cas.ExecuterAsync(5, "2000000000077", 2)).DonneesNonLues);
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() =>
            new ScannerBoiteInventaire(new InventairesEnMemoire { LotScanne = null }, new DroitsFactices("stock.ajuster")).ExecuterAsync(5, "2000000000077", 2));
        Assert.Equal("Ce code ne désigne pas un lot précis : saisissez la quantité à la main.", ex.Message);
    }
}
