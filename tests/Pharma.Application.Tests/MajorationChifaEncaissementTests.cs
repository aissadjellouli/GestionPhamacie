using Pharma.Application.Caisse;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>Indicateurs de majoration en mémoire ; garde les codes du volet reçus.</summary>
internal sealed class IndicateursChifaEnMemoire : IIndicateursMajorationChifa
{
    public Dictionary<long, IndicateursMajorationChifa> ParProduit { get; } = [];
    public Dictionary<string, IndicateursMajorationChifa> ParCode { get; } = [];
    public IReadOnlyDictionary<long, string>? CodesRecus { get; private set; }

    public Task<IReadOnlyDictionary<long, IndicateursMajorationChifa>> ProduitsAsync(IReadOnlyCollection<long> produitIds,
        IReadOnlyDictionary<long, string> codesVolet, CancellationToken ct = default)
    {
        CodesRecus = codesVolet;
        var res = new Dictionary<long, IndicateursMajorationChifa>();
        foreach (var id in produitIds)
            if (codesVolet.TryGetValue(id, out var c) && ParCode.TryGetValue(c, out var parCode)) res[id] = parCode;
            else if (ParProduit.TryGetValue(id, out var i)) res[id] = i;
        return Task.FromResult<IReadOnlyDictionary<long, IndicateursMajorationChifa>>(res);
    }
}

/// <summary>
/// Majoration et FAE Chifa calculés à l'encaissement (décision du titulaire du 2026-12-01, script 203). Amoxicilline fictive : 350 DA,
/// tarif 350, 80 % : part de l'organisme 280 par boîte.
/// </summary>
public class MajorationChifaEncaissementTests
{
    private const string Volet = "06930126;11/11/2026;690755003842;80;24;2;09/11/2026;07607,2,350.00;";

    private static (Encaisser Cas, VentesEspion Ventes, IndicateursChifaEnMemoire Indicateurs) CasCaisse(bool majorable)
    {
        var volets = new VoletsChifaEnMemoire();
        volets.Codes["07607"] = new ProduitChifa(2, "Amoxicilline", 350);
        var indicateurs = new IndicateursChifaEnMemoire();
        indicateurs.ParProduit[2] = new IndicateursMajorationChifa(majorable, false);
        var ventes = new VentesEspion();
        var cas = new Encaisser(new CatalogueEnMemoire(), new PatientsEnMemoire(), ventes, new SessionsEnMemoire(), new DroitsFactices("caisse.vendre"),
            new HorlogeFixe(CatalogueEnMemoire.Aujourdhui), new ScansEnMemoire(), voletsChifa: volets, indicateursChifa: indicateurs);
        return (cas, ventes, indicateurs);
    }

    private static CommandeVente FactureeChifa(long organisme = 1, bool factureeChifa = true, bool dix = false, int boites = 2) =>
        new([new LigneCommande(2, 20, boites)], true, organisme, 80, 12, new OrdonnanceSaisie(1, CatalogueEnMemoire.Aujourdhui, null), 0,
            ModePaiement.Especes, 100_000m, FactureeParChifa: factureeChifa, NumeroFactureChifa: factureeChifa ? "06931126" : null, Majoration10: dix);

    [Fact]
    public async Task Produit_local_vingt_pour_cent_automatique_et_FAE()
    {
        var (cas, ventes, _) = CasCaisse(majorable: true);
        var apercu = await cas.CalculerAsync(FactureeChifa(), 5);
        Assert.Equal(RegleMajorationChifa.CodeLocal20, apercu.MajorationChifa!.Code);
        Assert.Equal(112m, apercu.MajorationChifa.Montant);   // 20 % de 560
        Assert.Equal(56m, apercu.MajorationChifa.Montant10);   // au tarif : 10 % possible, proposée
        Assert.Equal(5m, apercu.MajorationChifa.Fae);
        Assert.Equal(560m + 112m + 5m, apercu.MajorationChifa.DuParLaCaisse);
        await cas.ExecuterAsync(FactureeChifa(), 5, "Caisse 1");
        var v = ventes.Recu!.Vente;
        Assert.Equal((RegleMajorationChifa.CodeLocal20, 112m, 5m), (v.MajorationChifa!.Code, v.MajorationChifa.Montant, v.FaeChifa));
        Assert.Equal(140m, v.PartPatient);   // le patient ne paie ni majoration ni FAE
    }

    [Fact]
    public async Task Dix_pour_cent_au_choix_du_vendeur()
    {
        var (cas, ventes, _) = CasCaisse(majorable: false);
        Assert.Equal(RegleMajorationChifa.CodeAucune, (await cas.CalculerAsync(FactureeChifa(), 5)).MajorationChifa!.Code);
        await cas.ExecuterAsync(FactureeChifa(dix: true), 5, "Caisse 1");
        Assert.Equal((RegleMajorationChifa.CodeDix, 56m), (ventes.Recu!.Vente.MajorationChifa!.Code, ventes.Recu.Vente.MajorationChifa.Montant));
        Assert.True(ventes.Recu.Vente.MajorationChifa.DixDemandee);
    }

    [Fact]
    public async Task Volet_le_code_du_QR_est_le_numero_CNAS()
    {
        var (cas, ventes, indicateurs) = CasCaisse(majorable: false);
        indicateurs.ParCode["07607"] = new IndicateursMajorationChifa(true, false);
        await cas.ExecuterAsync(new CommandeVente([new LigneCommande(2, 20, 2)], true, 1, 80, 12, null, 0, ModePaiement.Especes, 100_000m, VoletChifa: Volet),
            5, "Caisse 1");
        Assert.Equal("07607", indicateurs.CodesRecus![2]);
        Assert.Equal(RegleMajorationChifa.CodeLocal20, ventes.Recu!.Vente.MajorationChifa!.Code);
    }

    [Theory]
    [InlineData(1, false)]   // CNAS mais facturée par le logiciel (pas une facture Chifa)
    [InlineData(4, false)]   // MDN (non confirmé : pas de FAE ni de majoration calculée)
    public async Task Hors_facture_Chifa_ni_majoration_calculee_ni_FAE(long organisme, bool factureeChifa)
    {
        var (cas, ventes, _) = CasCaisse(majorable: true);
        Assert.Null((await cas.CalculerAsync(FactureeChifa(organisme, factureeChifa), 5)).MajorationChifa);
        await cas.ExecuterAsync(FactureeChifa(organisme, factureeChifa), 5, "Caisse 1");
        Assert.Null(ventes.Recu!.Vente.MajorationChifa);
        Assert.Equal(0m, ventes.Recu.Vente.FaeChifa);
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(FactureeChifa(organisme, factureeChifa, dix: true) with { CleEncaissement = Guid.NewGuid() }, 5, "Caisse 1"));
        Assert.Equal("majoration_dix", ex.Champ);
    }
}
