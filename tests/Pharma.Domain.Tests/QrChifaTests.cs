using Pharma.Domain.Ventes;

namespace Pharma.Domain.Tests;

public class QrChifaTests
{
    // QR lu sur un vrai volet Chifa (VIT D3, 3 boîtes à 156,48 DA)
    private const string Volet = "06930126;11/11/2026;690755003842;80;24;2;09/11/2026;07607,3,156.48;";

    [Fact]
    public void Volet_reel_lu_champ_par_champ()
    {
        Assert.True(QrChifa.TryParse(Volet, out var qr));
        Assert.Equal(("06930126", new DateOnly(2026, 11, 11), "690755003842/80"), (qr!.NumeroFacture, qr.DateFacture, qr.AssureComplet));
        Assert.Equal(("24", "2", new DateOnly(2026, 11, 9)), (qr.Champ5, qr.Champ6, qr.DateSecondaire));
        Assert.Equal(new LigneQrChifa("07607", 3, 156.48m), qr.Lignes.Single());
        Assert.Equal(469.44m, qr.MontantOrdonnance);              // « Montant Ord » imprimé sur le volet
    }

    [Fact]
    public void Plusieurs_lignes_acceptees()
    {
        Assert.True(QrChifa.TryParse("00000001;11/11/2026;123456789012;00;1;1;;07607,3,156.48;01234,1,386.94", out var qr));
        Assert.Equal(2, qr!.Lignes.Count);
        Assert.Null(qr.DateSecondaire);
    }

    // Deux autres volets réels (2026-11-15 et 2026-12-13, docs/EXEMPLE) : même format, n° d'assuré remplacés par des n° inventés.
    // 10 produits, rang 00 (l'assuré), prix à une décimale (« 600.0 ») ; Montant Ord imprimé = 15 399,91 DA.
    private const string VoletDixProduits = "07877126;13/12/2026;111111111111;00;08;0;12/12/2026;05113,3,1400.00;05625,3,600.0;07842,3,1247.24;"
        + "06001,2,264.84;07617,2,435.73;05478,1,259.70;03505,2,193.11;05475,3,535.71;08535,4,126.0;03719,1,1500.0;";
    // 5 produits, rang 80 ; prix = PPA SHP compris (vignette CO IRBEVEL : 1 717,00 + 2,50) ; Montant Ord imprimé = 6 696,73 DA.
    private const string VoletCinqProduits = "03472226;15/11/2026;222222222222;80;24;0;15/11/2026;01035,1,164.32;02746,1,203.34;05319,3,1719.50;"
        + "05849,3,290.10;07516,1,300.27;";

    [Theory]
    [InlineData(VoletDixProduits, "07877126", "111111111111/00", 10, 24, "15399.91", "08", "0", 2026, 12, 12)]
    [InlineData(VoletCinqProduits, "03472226", "222222222222/80", 5, 9, "6696.73", "24", "0", 2026, 11, 15)]
    public void Volets_reels_de_plusieurs_produits(string texte, string facture, string assure, int lignes, int boites, string montant,
        string champ5, string champ6, int an, int mois, int jour)
    {
        Assert.True(QrChifa.TryParse(texte, out var qr));
        Assert.Equal((facture, assure, lignes), (qr!.NumeroFacture, qr.AssureComplet, qr.Lignes.Count));
        Assert.Equal(boites, qr.Lignes.Sum(l => l.Quantite));                      // = « Nombre de vignettes » imprimé
        Assert.Equal(decimal.Parse(montant, System.Globalization.CultureInfo.InvariantCulture), qr.MontantOrdonnance);
        Assert.Equal((champ5, champ6, new DateOnly(an, mois, jour)), (qr.Champ5, qr.Champ6, qr.DateSecondaire!.Value));
        Assert.True(qr.DateSecondaire <= qr.DateFacture);                         // jamais après la facture : date des soins
    }

    [Fact]
    public void Prix_a_une_decimale_lu_au_centime()
    {
        Assert.True(QrChifa.TryParse(VoletDixProduits, out var qr));
        Assert.Equal(new LigneQrChifa("05625", 3, 600.00m), qr!.Lignes[1]);
        Assert.Equal(new LigneQrChifa("08535", 4, 126.00m), qr.Lignes[8]);
    }

    [Theory]
    [InlineData("")]
    [InlineData("26/F-015695")]                                            // QR d'une facture de grossiste
    [InlineData("06930126;11/11/2026;690755003842;80;24;2;09/11/2026")]     // sans ligne
    [InlineData("06930126;31/02/2026;690755003842;80;24;2;09/11/2026;07607,3,156.48")]
    [InlineData("06930126;11/11/2026;690755003842;80;24;2;09/11/2026;07607,0,156.48")]
    [InlineData("06930126;11/11/2026;690755003842;80;24;2;09/11/2026;07607,3,abc")]
    public void Autre_contenu_refuse(string texte) => Assert.False(QrChifa.TryParse(texte, out _));
}
