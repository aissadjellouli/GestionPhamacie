using Pharma.Application.Caisse;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>
/// Aperçu de la vente : part de chaque ligne en tiers payant (2026-12-01). Amoxicilline fictive : 350 DA, tarif 350, 80 % (280 par boîte).
/// </summary>
public class PartsParLigneApercuTests
{
    private static Encaisser Cas(bool majorable)
    {
        var volets = new VoletsChifaEnMemoire();
        volets.Codes["07607"] = new ProduitChifa(2, "Amoxicilline", 350);
        var indicateurs = new IndicateursChifaEnMemoire();
        indicateurs.ParProduit[2] = new IndicateursMajorationChifa(majorable, false);
        return new Encaisser(new CatalogueEnMemoire(), new PatientsEnMemoire(), new VentesEspion(), new SessionsEnMemoire(), new DroitsFactices("caisse.vendre"),
            new HorlogeFixe(CatalogueEnMemoire.Aujourdhui), new ScansEnMemoire(), voletsChifa: volets, indicateursChifa: indicateurs);
    }

    private static CommandeVente Commande(bool tiersPayant, bool dix = false) =>
        new([new LigneCommande(2, 20, 2)], tiersPayant, tiersPayant ? 1 : null, tiersPayant ? 80 : null, 12,
            new OrdonnanceSaisie(1, CatalogueEnMemoire.Aujourdhui, null), 0, ModePaiement.Especes, 100_000m,
            FactureeParChifa: tiersPayant, NumeroFactureChifa: tiersPayant ? "06931126" : null, Majoration10: dix);

    [Theory]
    [InlineData(true, false)]    // 20 % produit local
    [InlineData(false, true)]    // 10 % demandée
    public async Task Parts_des_lignes_egales_aux_totaux_de_l_apercu(bool majorable, bool dix)
    {
        var a = await Cas(majorable).CalculerAsync(Commande(true, dix), 5);
        var parts = Assert.Single(a.PartsLignes!);
        Assert.Equal(a.PartOrganisme, parts.PartOrganisme);
        Assert.Equal(a.PartPatient, parts.PartPatient);
        Assert.Equal(a.MajorationChifa!.Montant, parts.Majoration);
        Assert.Equal(a.MajorationChifa.DuParLaCaisse, parts.PartOrganisme + parts.Majoration + a.MajorationChifa.Fae);   // FAE sur la facture
        Assert.Equal(majorable, parts.Majorable20);
        Assert.Equal(majorable ? 112m : 56m, parts.Majoration);
    }

    [Fact]
    public async Task Vente_libre_sans_parts_par_ligne()
    {
        Assert.Null((await Cas(false).CalculerAsync(Commande(false), 5)).PartsLignes);
    }
}
