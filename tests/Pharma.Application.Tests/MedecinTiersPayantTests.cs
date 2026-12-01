using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>Tiers payant (2026-11-15) : médecin obligatoire quand l'organisme paie une partie ; part 0 ou volet Chifa : facultatif.</summary>
public class MedecinTiersPayantTests
{
    [Theory]
    [InlineData(true, false, true)]    // tiers payant sans volet : ordonnance exigée, quelle que soit la part de l'organisme (2026-12-01)
    [InlineData(true, true, false)]    // volet Chifa scanné : ordonnance considérée comme présentée
    [InlineData(false, false, false)]  // vente libre
    public void L_ordonnance_est_exigee_en_tiers_payant_sans_volet(bool tiersPayant, bool volet, bool exige) =>
        Assert.Equal(exige, RegleMedecinTiersPayant.Exige(tiersPayant, volet));

    private static Encaisser Cas() =>
        new(new CatalogueEnMemoire(), new PatientsEnMemoire(Assure), new VentesEspion(), new SessionsEnMemoire(), new DroitsFactices("caisse.vendre"),
            new HorlogeFixe(CatalogueEnMemoire.Aujourdhui), new ScansEnMemoire());

    private static readonly Patient Assure = new() { Id = 3, Nom = "Fictif", NumAssure = "ASSURE-DEMO-3", OrganismeId = 1 };

    private static CommandeVente TiersPayant(decimal? reste = null) =>
        new([new LigneCommande(2, 20, 1)], true, 1, 80, Assure.Id, null, 0, ModePaiement.Especes, null, reste);

    [Fact]
    public async Task Au_taux_sans_medecin_le_serveur_refuse()
    {
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => Cas().ExecuterAsync(TiersPayant(), 5, "Caisse 1"));
        Assert.Equal("nom_medecin", e.Champ);
        Assert.Contains("médecin prescripteur", e.Message);
    }

    [Fact]
    public async Task Reste_saisi_inferieur_au_total_l_organisme_paie_le_medecin_est_exige()
    {
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => Cas().ExecuterAsync(TiersPayant(reste: 50), 5, "Caisse 1"));
        Assert.Equal("nom_medecin", e.Champ);
    }

    [Fact]
    public async Task Sans_part_de_l_organisme_le_medecin_est_aussi_exige_depuis_le_2026_12_01()
    {
        // Reste à charge = tout le médicament (350 DA) : l'organisme ne paie rien, mais l'ordonnance reste exigée en tiers payant sans volet
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => Cas().ExecuterAsync(TiersPayant(reste: 350), 5, "Caisse 1"));
        Assert.Equal("nom_medecin", e.Champ);
        Assert.Contains("ordonnance est exigée", e.Message);
    }

    [Fact]
    public async Task Sans_date_de_prescription_le_serveur_refuse()
    {
        var commande = TiersPayant() with { Ordonnance = new OrdonnanceSaisie(4, default, null) };
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => Cas().ExecuterAsync(commande, 5, "Caisse 1"));
        Assert.Equal("date_prescription", e.Champ);
    }

    [Fact]
    public async Task Avec_medecin_et_date_le_tiers_payant_est_encaisse()
    {
        var commande = TiersPayant() with { Ordonnance = new OrdonnanceSaisie(4, CatalogueEnMemoire.Aujourdhui, null), MontantRecu = 100_000m };
        var v = await Cas().ExecuterAsync(commande, 5, "Caisse 1");
        Assert.True(v.VenteId > 0);
    }
}
