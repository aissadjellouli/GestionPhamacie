using System.Reflection;
using Pharma.Application.Achats;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Stock;
using Pharma.Domain.Achats;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests;

/// <summary>Port dont tout appel échoue : le contrôle « pharmacie fermée » doit refuser avant d'écrire quoi que ce soit.</summary>
public class AppelInterdit<T> : DispatchProxy where T : class
{
    public static T Creer() => Create<T, AppelInterdit<T>>();
    protected override object? Invoke(MethodInfo? targetMethod, object?[]? args) =>
        throw new InvalidOperationException($"{typeof(T).Name}.{targetMethod?.Name} appelé malgré l’inventaire complet « pharmacie fermée ».");
}

/// <summary>
/// Inventaire complet « pharmacie fermée » (décision du titulaire du 2026-12-11) : aucun mouvement de stock hors du comptage. Avant :
/// seules les ventes étaient refusées ; sorties, corrections de quantité, échanges, réceptions, retours, inventaires hors campagne passaient.
/// « Pharmacie ouverte » : tout reste permis.
/// </summary>
public class InventaireCompletFermeTests
{
    private static async Task<CampagnesEnMemoire> FermeeAsync()
    {
        var c = new CampagnesEnMemoire();
        await c.CommencerAsync("fermee", 1);
        return c;
    }

    private static void MessageClair(RegleMetierException e)
    {
        Assert.StartsWith("Inventaire complet en cours, pharmacie fermée : ", e.Message);
        Assert.EndsWith("à la clôture de l’inventaire.", e.Message);
    }

    [Fact]
    public async Task Sortie_de_stock_refusee_puis_permise_pharmacie_ouverte()
    {
        var c = await FermeeAsync();
        var sorties = new SortiesEnMemoire();
        var cas = new DeclarerSortieStock(sorties, new DroitsFactices("stock.declarer_perime"), campagnes: c);
        MessageClair(await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(9, 1, "perime", null, 3)));
        Assert.Null(sorties.Ecrite);
        c.EnCours = c.EnCours! with { Mode = "ouverte" };
        await cas.ExecuterAsync(9, 1, "perime", null, 3);
        Assert.NotNull(sorties.Ecrite);
    }

    [Fact]
    public async Task Correction_d_entree_quantite_refusee_prix_permis()
    {
        var c = await FermeeAsync();
        var depot = new EntreesStockEnMemoire();
        var cas = new CorrigerEntreeStock(depot, new DroitsFactices("stock.corriger_entree"), c);
        MessageClair(await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.ExecuterAsync(7, new DemandeCorrectionLot(null, null, null, null, 8, "Erreur de saisie"), 5)));
        Assert.Empty(depot.Mouvements);
        // Le PPA ne fait pas bouger le stock : permis
        await cas.ExecuterAsync(7, new DemandeCorrectionLot(200m, null, null, null, null, "Erreur de prix"), 5);
        Assert.NotNull(depot.Ecrite);
    }

    [Fact]
    public async Task Inventaires_hors_campagne_refuses_et_ecart_anterieur_non_valide()
    {
        var c = await FermeeAsync();
        var depot = new InventairesEnMemoire();
        MessageClair(await Assert.ThrowsAsync<RegleMetierException>(() =>
            new CommencerInventaireProduit(depot, new DroitsFactices { Titulaire = true }, c).ExecuterAsync(2, 1)));
        MessageClair(await Assert.ThrowsAsync<RegleMetierException>(() =>
            new CommencerInventaireSensibles(depot, new DroitsFactices("stock.ajuster"), c).ExecuterAsync(3)));
        // Écart d'un inventaire antérieur (hors campagne) : sa validation ajusterait le stock hors du comptage ; son refus reste permis
        var decider = new DeciderEcartInventaire(depot, new DroitsFactices { Titulaire = true }, new JournalEspion(), campagnes: c);
        MessageClair(await Assert.ThrowsAsync<RegleMetierException>(() => decider.ExecuterAsync(3, true, 1)));
        await decider.ExecuterAsync(3, false, 1);
        Assert.Equal([(3L, false)], depot.Decides);
    }

    [Fact]
    public async Task Echange_entre_officines_refuse_avant_toute_lecture()
    {
        var cas = new EnregistrerEchange(AppelInterdit<IEchangesOfficines>.Creer(), new DroitsFactices(Permissions.StockEchanger), campagnes: await FermeeAsync());
        MessageClair(await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.ExecuterAsync(new SaisieEchange(10, "donne", "achat", null, [new SaisieLigneEchange(100, null, null, null, 1, null)]), 3)));
        MessageClair(await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.ExecuterAsync(new SaisieEchange(10, "recu", "achat", null, [new SaisieLigneEchange(null, 4, "A", new DateOnly(2027, 3, 31), 1, null)]), 3)));
    }

    [Fact]
    public async Task Reception_et_retour_fournisseur_refuses_avant_toute_lecture()
    {
        var c = await FermeeAsync();
        var achats = AppelInterdit<IAchats>.Creer();
        var reception = new Receptionner(achats, new DroitsFactices(Permissions.AchatsReceptionner, Permissions.PrixModifier),
            new HorlogeFixe(new DateOnly(2026, 12, 11)), new JournalEspion(), campagnes: c);
        MessageClair(await Assert.ThrowsAsync<RegleMetierException>(() =>
            reception.ExecuterAsync(new SaisieReception(1, null, "BL-1", null, []), 3)));
        var retour = new PreparerRetour(achats, new DroitsFactices(Permissions.AchatsRetourFournisseur), new JournalEspion(), campagnes: c);
        MessageClair(await Assert.ThrowsAsync<RegleMetierException>(() => retour.ExecuterAsync(MotifRetour.Perime, [], 3)));
    }

    [Fact]
    public async Task Pharmacie_ouverte_ou_sans_inventaire_rien_n_est_refuse()
    {
        await StockFige.VerifierAsync(null, "x", default);
        var c = new CampagnesEnMemoire();
        await StockFige.VerifierAsync(c, "x", default);
        await c.CommencerAsync("ouverte", 1);
        await StockFige.VerifierAsync(c, "x", default);
        Assert.Null(await StockFige.FermeeAsync(c, default));
        // Message des ventes inchangé
        c.EnCours = c.EnCours! with { Mode = "fermee" };
        Assert.Equal("Inventaire complet en cours, pharmacie fermée : les ventes reprennent à la clôture de l’inventaire.",
            (await Assert.ThrowsAsync<RegleMetierException>(() => VentesSuspendues.VerifierAsync(c, default))).Message);
    }

    /// <summary>
    /// Recensement : chaque cas d'usage qui fait bouger le stock reçoit les campagnes d'inventaire et contrôle « pharmacie fermée ». Un
    /// nouveau mouvement de stock doit être ajouté ici et dans docs/regles-metier.md.
    /// </summary>
    [Theory]
    [InlineData(typeof(Pharma.Application.Caisse.Encaisser))]
    [InlineData(typeof(Pharma.Application.Caisse.PrendreEnInstance))]
    [InlineData(typeof(Pharma.Application.Caisse.SuivreInstance))]
    [InlineData(typeof(Pharma.Application.Caisse.AnnulerVente))]
    [InlineData(typeof(Pharma.Application.Caisse.EnregistrerRetourClient))]
    [InlineData(typeof(Receptionner))]
    [InlineData(typeof(PreparerRetour))]
    [InlineData(typeof(SuivreRetour))]
    [InlineData(typeof(EnregistrerEchange))]
    [InlineData(typeof(DeclarerSortieStock))]
    [InlineData(typeof(CorrigerEntreeStock))]
    [InlineData(typeof(CommencerInventaireProduit))]
    [InlineData(typeof(CommencerInventaireSensibles))]
    [InlineData(typeof(DeciderEcartInventaire))]
    [InlineData(typeof(Pharma.Application.Reprise.ChargerReprise))]
    public void Chaque_mouvement_de_stock_connait_l_inventaire_complet(Type cas)
    {
        var ctor = Assert.Single(cas.GetConstructors());
        Assert.Contains(ctor.GetParameters(), p => p.ParameterType == typeof(ICampagnesInventaire));
    }
}
