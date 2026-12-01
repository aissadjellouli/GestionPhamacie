using Pharma.Application.Caisse;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Stock;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>
/// Aperçu de la vente : part de chaque ligne en tiers payant (2026-12-01). Amoxicilline fictive : 350 DA, tarif 350, 80 % (280 par boîte).
/// Bandelettes fictives (exclues de la 10 %) : 500 DA, tarif 500 ; produit importé fictif : 400 DA, tarif 350 (au-dessus du tarif) ;
/// crème non remboursable 1 000 DA ; prise de tension (prestation non remboursable) 200 DA.
/// </summary>
public class PartsParLigneApercuTests
{
    private static readonly Produit Bandelettes = new() { Id = 15, NomCommercial = "Bandelettes fictives", PrixPublic = 500, Remboursable = true, TarifReference = 500 };
    private static readonly Produit Importe = new() { Id = 16, NomCommercial = "Importé fictif", PrixPublic = 400, Remboursable = true, TarifReference = 350 };

    private static Encaisser Cas(bool majorable)
    {
        var volets = new VoletsChifaEnMemoire();
        volets.Codes["07607"] = new ProduitChifa(2, "Amoxicilline", 350);
        var indicateurs = new IndicateursChifaEnMemoire();
        indicateurs.ParProduit[2] = new IndicateursMajorationChifa(majorable, false);
        indicateurs.ParProduit[15] = new IndicateursMajorationChifa(false, true);
        var catalogue = new CatalogueEnMemoire().AvecProduit(Bandelettes).AvecProduit(Importe)
            .AvecLot(new Lot { Id = 150, ProduitId = 15, NumeroLot = "BA1", QuantiteDisponible = 10, DatePeremption = CatalogueEnMemoire.Aujourdhui.AddDays(300) })
            .AvecLot(new Lot { Id = 160, ProduitId = 16, NumeroLot = "IM1", QuantiteDisponible = 10, DatePeremption = CatalogueEnMemoire.Aujourdhui.AddDays(300) });
        return new Encaisser(catalogue, new PatientsEnMemoire(), new VentesEspion(), new SessionsEnMemoire(), new DroitsFactices("caisse.vendre"),
            new HorlogeFixe(CatalogueEnMemoire.Aujourdhui), new ScansEnMemoire(), voletsChifa: volets, indicateursChifa: indicateurs);
    }

    private static readonly LigneCommande Amoxicilline2 = new(2, 20, 2);

    private static CommandeVente Commande(bool tiersPayant, bool dix = false, IReadOnlyList<LigneCommande>? lignes = null, decimal remise = 0,
        decimal taux = 80, long organisme = 1, decimal? reste = null, string? volet = null) =>
        new(lignes ?? [Amoxicilline2], tiersPayant, tiersPayant ? organisme : null, tiersPayant ? taux : null, 12,
            new OrdonnanceSaisie(1, CatalogueEnMemoire.Aujourdhui, null), remise, ModePaiement.Especes, 100_000m, ResteACharge: reste, VoletChifa: volet,
            FactureeParChifa: tiersPayant, NumeroFactureChifa: tiersPayant ? "06931126" : null, Majoration10: dix);

    /// <summary>Sommes des parts des lignes = totaux de l'aperçu ; dû par la caisse = organisme + majoration des lignes + FAE de la facture.</summary>
    private static IReadOnlyList<PartLigneVente> PartsEgalesAuxTotaux(ApercuVente a)
    {
        var parts = a.PartsLignes!;
        Assert.Equal(a.PartOrganisme, parts.Sum(p => p.PartOrganisme));
        Assert.Equal(a.PartPatient, parts.Sum(p => p.PartPatient));
        Assert.Equal(a.MajorationChifa?.Montant ?? 0, parts.Sum(p => p.Majoration));
        if (a.MajorationChifa is { } m)
            Assert.Equal(m.DuParLaCaisse, parts.Sum(p => p.PartOrganisme + p.Majoration) + m.Fae);
        return parts;
    }

    [Theory]
    [InlineData(true, false)]    // 20 % produit local
    [InlineData(false, true)]    // 10 % demandée
    public async Task Parts_des_lignes_egales_aux_totaux_de_l_apercu(bool majorable, bool dix)
    {
        var a = await Cas(majorable).CalculerAsync(Commande(true, dix), 5);
        var parts = Assert.Single(PartsEgalesAuxTotaux(a));
        Assert.Equal(majorable, parts.Majorable20);
        Assert.Equal(majorable ? 112m : 56m, parts.Majoration);
    }

    [Theory]
    [InlineData(0, true, false, 112)]    // 20 % produit local sans remise
    [InlineData(10, true, false, 112)]   // 20 %, remise (crème, prestation) et don partiel (médicaments)
    [InlineData(0, false, true, 56)]     // 10 % : bandelettes exclues, 10 % de 560
    [InlineData(10, false, true, 56)]    // 10 %, remise et don partiel
    public async Task Quatre_lignes_remboursable_exclue_non_remboursable_prestation(int remise, bool majorable, bool dix, int majoration)
    {
        LigneCommande[] lignes = [Amoxicilline2, new(15, 150, 1), new(11, 110, 1), new(null, null, 1, TypePrestationId: 1)];
        var a = await Cas(majorable).CalculerAsync(Commande(true, dix, lignes, remise), 5);
        var parts = PartsEgalesAuxTotaux(a);
        Assert.Equal(4, parts.Count);
        Assert.Equal(960m, a.PartOrganisme);   // 560 + 400
        Assert.Equal((decimal)majoration, a.MajorationChifa!.Montant);
        Assert.Equal(960m + majoration + 5m, a.MajorationChifa.DuParLaCaisse);
        Assert.Equal(dix ? RegleMajorationChifa.CodeDix : RegleMajorationChifa.CodeLocal20, a.MajorationChifa.Code);
        Assert.Equal(((decimal)majoration, majorable), (parts[0].Majoration, parts[0].Majorable20));
        Assert.Equal((400m, 0m, true), (parts[1].PartOrganisme, parts[1].Majoration, parts[1].Exclu10));
        Assert.All(parts.Skip(2), p => Assert.Equal((0m, 0m, false, false, false), (p.PartOrganisme, p.Majoration, p.Majorable20, p.Exclu10, p.AuDessusTarif)));
        if (remise > 0)
        {
            Assert.True(a.MontantRemise > 0);   // crème et prestation
            Assert.True(a.MontantDon > 0);      // médicaments : don partiel
            Assert.Equal(1000m - 100m, parts[2].PartPatient);   // crème : 10 % de remise
            Assert.Equal(140m - 14m, parts[0].PartPatient);     // amoxicilline : don partiel de 10 % du reste à charge
        }
        else
            Assert.Equal(140m + 100m + 1000m + 200m, a.PartPatient);
    }

    [Fact]
    public async Task Reste_a_charge_saisi_avec_majoration()
    {
        // 700 DA, reste saisi 200 : organisme 500 ; 20 % produit local : 100
        var a = await Cas(majorable: true).CalculerAsync(Commande(true, reste: 200), 5);
        var p = Assert.Single(PartsEgalesAuxTotaux(a));
        Assert.Equal((500m, 200m, 100m), (p.PartOrganisme, p.PartPatient, p.Majoration));
        Assert.False(p.AuDessusTarif);
    }

    [Fact]
    public async Task Ligne_de_volet_au_dessus_du_prix_Chifa_ecart_au_prix_Chifa_et_dix_ignoree()
    {
        // Volet : prix Chifa 300, notre prix 350 ; sans le droit, le plus élevé d'office : 350 ; organisme 300 × 2 × 80 % = 480
        const string volet = "06930126;11/11/2026;690755003842;80;24;2;09/11/2026;07607,2,300.00;";
        var a = await Cas(majorable: false).CalculerAsync(Commande(true, dix: true, volet: volet), 5);
        var p = Assert.Single(PartsEgalesAuxTotaux(a));
        Assert.Equal((480m, 220m), (p.PartOrganisme, p.PartPatient));
        Assert.Equal((true, 100m, true), (p.AuDessusTarif, p.EcartTarif, p.EcartAuPrixChifa));
        Assert.Equal((RegleMajorationChifa.CodeAucune, 0m), (a.MajorationChifa!.Code, p.Majoration));   // 10 % impossible : ignorée dans l'aperçu
        Assert.Null(a.MajorationChifa.Montant10);
    }

    [Fact]
    public async Task Taux_cent_pour_cent()
    {
        var a = await Cas(majorable: true).CalculerAsync(Commande(true, taux: 100), 5);
        var p = Assert.Single(PartsEgalesAuxTotaux(a));
        Assert.Equal((700m, 0m, 140m), (p.PartOrganisme, p.PartPatient, p.Majoration));
    }

    [Fact]
    public async Task MDN_sans_majoration_parts_quand_meme_fournies()
    {
        var a = await Cas(majorable: true).CalculerAsync(Commande(true, organisme: 4), 5);
        Assert.Null(a.MajorationChifa);
        var p = Assert.Single(PartsEgalesAuxTotaux(a));
        Assert.Equal((560m, 140m, 0m, false), (p.PartOrganisme, p.PartPatient, p.Majoration, p.Majorable20));
    }

    [Fact]
    public async Task Dix_demandee_mais_impossible_ignoree_parts_egales_aux_totaux()
    {
        // Produit importé vendu 400 au-dessus du tarif 350 : 10 % impossible, ignorée dans l'aperçu ; aucune majoration
        var a = await Cas(majorable: false).CalculerAsync(Commande(true, dix: true, lignes: [Amoxicilline2, new(16, 160, 1)]), 5);
        var parts = PartsEgalesAuxTotaux(a);
        Assert.Equal((RegleMajorationChifa.CodeAucune, 0m, false), (a.MajorationChifa!.Code, a.MajorationChifa.Montant, a.MajorationChifa.DixDemandee));
        Assert.Null(a.MajorationChifa.Montant10);
        Assert.Equal((true, 50m, false), (parts[1].AuDessusTarif, parts[1].EcartTarif, parts[1].EcartAuPrixChifa));
        Assert.Equal(560m + 280m, a.PartOrganisme);
    }

    [Fact]
    public async Task Vente_libre_sans_parts_par_ligne()
    {
        Assert.Null((await Cas(false).CalculerAsync(Commande(false), 5)).PartsLignes);
    }
}
