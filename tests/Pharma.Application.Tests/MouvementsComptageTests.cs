using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Stock;

namespace Pharma.Application.Tests;

/// <summary>Mouvements notés pendant le comptage (script 234) : liste et réponses en mémoire.</summary>
internal sealed class MouvementsComptageEnMemoire : IMouvementsComptage
{
    public List<MouvementPendantComptage> Liste { get; } = [];
    public JournalDansTransaction? Journal { get; private set; }

    public Task<IReadOnlyList<MouvementPendantComptage>> ListerAsync(long inventaireId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MouvementPendantComptage>>(Liste.ToList());

    public Task RepondreAsync(long inventaireId, long mouvementId, string reponse, int comptees, long utilisateurId, JournalDansTransaction journal,
        CancellationToken ct = default)
    {
        var i = Liste.FindIndex(m => m.Id == mouvementId);
        Liste[i] = Liste[i] with { Reponse = reponse, Comptees = comptees };
        Journal = journal;
        return Task.CompletedTask;
    }

    public static MouvementPendantComptage Vente(long id, long ligne, int quantite, string? reponse = null, int? comptees = null, bool auto = false) =>
        new(id, ligne, 1, "Amlodipine", "L102", quantite, quantite < 0 ? ["vente"] : ["retour_client"], "10:42", reponse, comptees, auto);
}

/// <summary>
/// Décision du titulaire du 2026-12-11 : pendant un inventaire en cours, une vente (ou une entrée) d'un lot en cours de comptage est
/// prise en compte : l'employé dit s'il avait compté les boîtes, la réponse corrige l'écart. Avant : l'écart comptait deux fois la
/// boîte vendue déjà comptée (compte avant la vente, stock théorique relu après).
/// </summary>
public class MouvementsComptageTests
{
    [Fact]
    public async Task Avant_la_correction_une_boite_vendue_deja_comptee_faisait_un_faux_ecart_maintenant_la_question_bloque_la_cloture()
    {
        // Amlodipine : 8 en rayon, l'employé en compte 8 (dont 2 déjà comptées vendues ensuite) ; stock relu au dernier compte : 6
        var depot = new InventairesEnMemoire();
        depot.Detail = depot.Detail with { Lignes = [InventairesEnMemoire.Ligne(2, 102, "Amlodipine", compte: 8, theorique: 6, prix: 200)] };
        var mouvements = new MouvementsComptageEnMemoire();
        mouvements.Liste.Add(MouvementsComptageEnMemoire.Vente(40, 2, -2));

        var refus = await Assert.ThrowsAsync<RegleMetierException>(() =>
            new TerminerInventaire(depot, new DroitsFactices("stock.ajuster"), mouvements: mouvements).ExecuterAsync(5, 2));
        Assert.Equal(RegleMouvementsComptage.ChampQuestions, refus.Champ);
        Assert.Null(depot.Decisions);

        var r = await new RepondreMouvementComptage(depot, mouvements, new DroitsFactices("stock.ajuster"))
            .ExecuterAsync(5, 40, RegleMouvementsComptage.Comptees, null, 2);
        Assert.Equal(-2, r.Correction);
        Assert.Equal("inventaire_mouvement_pendant_comptage", mouvements.Journal!.Action);
        Assert.Equal(-2, mouvements.Journal.Details!["correction"]);

        await new TerminerInventaire(depot, new DroitsFactices("stock.ajuster"), mouvements: mouvements).ExecuterAsync(5, 2);
        // 8 comptées − 2 vendues déjà comptées − 6 en stock = 0 : conforme (avant : +2 boîtes, faux excédent)
        Assert.Equal(0, depot.Decisions!.Single().Ecart);
        Assert.Equal(DecisionEcart.Conforme, depot.Decisions.Single().Decision);
    }

    [Theory]
    [InlineData("non_comptees", null, -2, 0)]       // vendues avant d'être comptées : rien à corriger
    [InlineData("comptees", null, -2, -2)]
    [InlineData("en_partie", 1, -2, -1)]
    [InlineData("comptees", null, 3, 0)]            // entrées déjà comptées : rien à ajouter
    [InlineData("non_comptees", null, 3, 3)]        // entrées pas encore comptées : ajoutées au compte
    [InlineData("en_partie", 2, 3, 1)]
    public void Correction_selon_la_reponse(string reponse, int? nombre, int quantite, int correction) =>
        Assert.Equal(correction, RegleMouvementsComptage.Correction(quantite, RegleMouvementsComptage.NombreCompte(reponse, nombre, quantite)));

    [Theory]
    [InlineData("en_partie", null)]
    [InlineData("en_partie", 0)]
    [InlineData("en_partie", 2)]
    [InlineData("peut_etre", null)]
    public void En_partie_exige_un_nombre_entre_1_et_q_moins_1(string reponse, int? nombre) =>
        Assert.Throws<RegleMetierException>(() => RegleMouvementsComptage.NombreCompte(reponse, nombre, -2));

    [Fact]
    public void La_question_dit_vendue_ou_entree_sans_jamais_dire_le_stock()
    {
        Assert.Equal("2 boîte(s) de ce lot vendue(s) pendant votre comptage (à 10:42) : les aviez-vous comptées ?",
            RegleMouvementsComptage.Question(-2, ["vente"], "10:42"));
        Assert.Contains("sortie(s) du stock", RegleMouvementsComptage.Question(-1, ["instance_sortie"], "10:42"));
        Assert.StartsWith("3 boîte(s) de ce lot entrée(s) en stock", RegleMouvementsComptage.Question(3, ["retour_client"], "10:42"));
    }

    [Fact]
    public async Task Reponse_automatique_des_boites_identifiees_jamais_redemandee_et_appliquee_a_la_cloture()
    {
        var depot = new InventairesEnMemoire();
        depot.Detail = depot.Detail with { Lignes = [InventairesEnMemoire.Ligne(2, 102, "Amlodipine", compte: 5, theorique: 4, prix: 200)] };
        var mouvements = new MouvementsComptageEnMemoire();
        // Boîte identifiée scannée puis vendue : comptée (automatique)
        mouvements.Liste.Add(MouvementsComptageEnMemoire.Vente(41, 2, -1, RegleMouvementsComptage.Comptees, 1, auto: true));

        var refus = await Assert.ThrowsAsync<RegleMetierException>(() => new RepondreMouvementComptage(depot, mouvements,
            new DroitsFactices("stock.ajuster")).ExecuterAsync(5, 41, RegleMouvementsComptage.NonComptees, null, 2));
        Assert.Contains("automatique", refus.Message);

        await new TerminerInventaire(depot, new DroitsFactices("stock.ajuster"), mouvements: mouvements).ExecuterAsync(5, 2);
        Assert.Equal(0, depot.Decisions!.Single().Ecart);
    }

    [Fact]
    public async Task Repondre_exige_le_droit_d_inventaire_et_un_inventaire_en_cours()
    {
        var depot = new InventairesEnMemoire();
        var mouvements = new MouvementsComptageEnMemoire();
        mouvements.Liste.Add(MouvementsComptageEnMemoire.Vente(40, 2, -2));
        await Assert.ThrowsAsync<DroitRefuseException>(() => new RepondreMouvementComptage(depot, mouvements, new DroitsFactices())
            .ExecuterAsync(5, 40, RegleMouvementsComptage.Comptees, null, 2));
        depot.Detail = depot.Detail with { Statut = "termine" };
        await Assert.ThrowsAsync<RegleMetierException>(() => new RepondreMouvementComptage(depot, mouvements, new DroitsFactices("stock.ajuster"))
            .ExecuterAsync(5, 40, RegleMouvementsComptage.Comptees, null, 2));
        Assert.Null(mouvements.Liste.Single().Reponse);
    }
}
