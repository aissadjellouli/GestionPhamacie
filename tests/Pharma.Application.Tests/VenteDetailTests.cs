using Pharma.Application.Caisse;
using Pharma.Application.Catalogue;
using Pharma.Application.Commun;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Stock;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>Vente au détail (scripts 256 et 257) : encaissement d'unités, refus des combinaisons interdites, autorisation par le titulaire.</summary>
public class VenteDetailTests
{
    private static readonly Produit Paracetamol = new() { Id = 21, NomCommercial = "Paracétamol 500 mg", PrixPublic = 100, UnitesDetail = 20 };
    private static readonly Produit NonAutorise = new() { Id = 22, NomCommercial = "Ibuprofène", PrixPublic = 120 };
    private static readonly Lot LotParacetamol = new()
    {
        Id = 210, ProduitId = 21, NumeroLot = "PA1", QuantiteDisponible = 2, UnitesEntamees = 5, DatePeremption = CatalogueEnMemoire.Aujourdhui.AddDays(200)
    };
    private static readonly Lot LotNonAutorise = new()
    {
        Id = 220, ProduitId = 22, NumeroLot = "IB1", QuantiteDisponible = 3, DatePeremption = CatalogueEnMemoire.Aujourdhui.AddDays(200)
    };

    private static Encaisser Cas(VentesEspion ventes) =>
        new(new CatalogueEnMemoire().AvecProduit(Paracetamol).AvecProduit(NonAutorise).AvecLot(LotParacetamol).AvecLot(LotNonAutorise),
            new PatientsEnMemoire(), ventes, new SessionsEnMemoire(), new DroitsFactices("caisse.vendre"), new HorlogeFixe(CatalogueEnMemoire.Aujourdhui),
            new ScansEnMemoire());

    private static CommandeVente Commande(params LigneCommande[] lignes) =>
        new(lignes, false, null, null, null, null, 0, ModePaiement.Especes, 100_000m);

    [Fact]
    public async Task Unites_encaissees_au_prix_d_une_unite()
    {
        var ventes = new VentesEspion();
        await Cas(ventes).ExecuterAsync(Commande(new LigneCommande(21, 210, 7, Detail: true)), 5, "Caisse 1");
        var l = Assert.Single(ventes.Recu!.Vente.Lignes);
        Assert.True(l.EstDetail);
        Assert.Equal((7, 20, 5.00m), (l.Quantite, l.UnitesParBoite!.Value, l.PrixUnitaire));
        Assert.Equal(35.00m, ventes.Recu.Vente.MontantTotal);
    }

    [Fact]
    public async Task Boites_et_unites_du_meme_lot_dans_une_vente()
    {
        var ventes = new VentesEspion();
        // 2 boîtes de 20 + 5 unités : 1 boîte entière, reste 1 boîte + 5 unités = 25 unités
        await Cas(ventes).ExecuterAsync(Commande(new LigneCommande(21, 210, 1), new LigneCommande(21, 210, 25, Detail: true)), 5, "Caisse 1");
        Assert.Equal(2, ventes.Recu!.Vente.Lignes.Count);
        Assert.False(ventes.Recu.BoitesParLot?.ContainsKey(210) == true && ventes.Recu.BoitesParLot[210].Count > 0);
    }

    [Fact]
    public async Task Plus_d_unites_que_le_lot_refuse_et_rien_n_est_enregistre()
    {
        var ventes = new VentesEspion();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() =>
            Cas(ventes).ExecuterAsync(Commande(new LigneCommande(21, 210, 1), new LigneCommande(21, 210, 26, Detail: true)), 5, "Caisse 1"));
        Assert.Equal("detail", e.Champ);
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Produit_non_autorise_refuse_au_detail()
    {
        var ventes = new VentesEspion();
        var e = await Assert.ThrowsAsync<RegleMetierException>(() =>
            Cas(ventes).ExecuterAsync(Commande(new LigneCommande(22, 220, 2, Detail: true)), 5, "Caisse 1"));
        Assert.Contains("non autorisée", e.Message);
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Ligne_au_detail_avec_deux_boites_scannees_refusee()
    {
        var ventes = new VentesEspion();
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            Cas(ventes).ExecuterAsync(Commande(new LigneCommande(21, 210, 2, Boites: [1, 2], Detail: true)), 5, "Caisse 1"));
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Boite_scannee_d_une_ligne_au_detail_est_la_boite_ouverte_jamais_vendue_entiere()
    {
        // Script 257 : la boîte identifiée scannée est celle qu'on ouvre ; elle ne part pas avec les boîtes vendues entières
        var ventes = new VentesEspion();
        await Cas(ventes).ExecuterAsync(Commande(new LigneCommande(21, 210, 3, Boites: [77], Detail: true)), 5, "Caisse 1");
        var ligne = Assert.Single(ventes.Recu!.Vente.Lignes);
        Assert.Equal((77L, 3, 20), (ligne.BoiteOuverte!.Value, ligne.Quantite, ligne.UnitesParBoite!.Value));
        Assert.Null(ventes.Recu.BoitesParLot);
    }

    [Fact]
    public async Task Ligne_au_detail_sans_produit_refusee()
    {
        var ventes = new VentesEspion();
        await Assert.ThrowsAnyAsync<Exception>(() =>
            Cas(ventes).ExecuterAsync(Commande(new LigneCommande(null, null, 1, TypePrestationId: 1, Detail: true)), 5, "Caisse 1"));
        Assert.Null(ventes.Recu);
    }

    // ----- Autorisation par produit -----

    private sealed class DepotDetail(EtatVenteDetail? etat) : IVenteDetailProduits
    {
        public List<(long Produit, bool Autorise, JournalDansTransaction Journal)> Enregistres { get; } = [];
        public Task<EtatVenteDetail?> LireAsync(long produitId, CancellationToken ct = default) => Task.FromResult(etat);
        public Task EnregistrerAsync(long produitId, bool autorise, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            Enregistres.Add((produitId, autorise, journal));
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task Autorisation_journalisee_avec_le_droit_de_la_vente_au_detail()
    {
        var depot = new DepotDetail(new EtatVenteDetail("Paracétamol", 20, false, false));
        Assert.True(await new AutoriserVenteDetail(depot, new DroitsFactices(Permissions.CatalogueVenteDetail)).EnregistrerAsync(21, true, 5));
        var (produit, autorise, journal) = Assert.Single(depot.Enregistres);
        Assert.Equal((21L, true, AutoriserVenteDetail.ActionAutorisee), (produit, autorise, journal.Action));
        Assert.Equal(20, journal.Details!["unites_par_boite"]);
    }

    [Fact]
    public async Task Autorisation_refusee_sans_le_droit_de_la_vente_au_detail_meme_avec_les_reglages()
    {
        var depot = new DepotDetail(new EtatVenteDetail("Paracétamol", 20, false, false));
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() => new AutoriserVenteDetail(depot, new DroitsFactices("catalogue.creer", Permissions.AdminParametres)).EnregistrerAsync(21, true, 5));
        Assert.Equal(Permissions.CatalogueVenteDetail, e.Permission);
        Assert.Empty(depot.Enregistres);
    }

    [Theory]
    [InlineData(null, false, "contenance")]
    [InlineData(1, false, "contenance")]
    [InlineData(30, true, "detail")]
    public async Task Autorisation_refusee_sans_contenance_ou_pour_un_psychotrope(int? contenance, bool sousRegistre, string champ)
    {
        var depot = new DepotDetail(new EtatVenteDetail("Produit", contenance, sousRegistre, false));
        var e = await Assert.ThrowsAsync<RegleMetierException>(() =>
            new AutoriserVenteDetail(depot, new DroitsFactices(Permissions.CatalogueVenteDetail)).EnregistrerAsync(21, true, 5));
        Assert.Equal(champ, e.Champ);
        Assert.Empty(depot.Enregistres);
    }

    [Fact]
    public async Task Retrait_toujours_possible_et_sans_changement_rien_n_est_ecrit()
    {
        var autorise = new DepotDetail(new EtatVenteDetail("Alprazolam", 30, true, true));
        Assert.True(await new AutoriserVenteDetail(autorise, new DroitsFactices(Permissions.CatalogueVenteDetail)).EnregistrerAsync(7, false, 5));
        Assert.Equal(AutoriserVenteDetail.ActionRetiree, Assert.Single(autorise.Enregistres).Journal.Action);

        var deja = new DepotDetail(new EtatVenteDetail("Paracétamol", 20, false, true));
        Assert.False(await new AutoriserVenteDetail(deja, new DroitsFactices(Permissions.CatalogueVenteDetail)).EnregistrerAsync(21, true, 5));
        Assert.Empty(deja.Enregistres);
    }
}
