using Pharma.Application.Achats;
using Pharma.Application.Commun;
using Pharma.Application.Referentiels;
using Pharma.Domain.Achats;
using Pharma.Domain.Commun;
using Pharma.Domain.Referentiels;

namespace Pharma.Application.Tests;

/// <summary>Durée minimale de péremption à la réception (script 255, décision du titulaire du 2026-12-15).</summary>
public class PeremptionMinimaleReceptionTests
{
    private static readonly DateOnly Aujourdhui = new(2026, 12, 15);

    private sealed class ReglageEnMemoire(int mois) : IReglageReception
    {
        public int Mois { get; private set; } = mois;
        public JournalDansTransaction? Journal { get; private set; }
        public Task<int> PeremptionMinMoisAsync(CancellationToken ct = default) => Task.FromResult(Mois);
        public Task EnregistrerPeremptionMinMoisAsync(int mois, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            (Mois, Journal) = (mois, journal);
            return Task.CompletedTask;
        }
    }

    private static MotifsActifs Motifs()
    {
        var depot = new MotifsEnMemoire();
        depot.Motifs.Add(new MotifReglable(50, RegleMotifs.ReceptionPeremptionCourte, "besoin_urgent", "Besoin urgent d’un patient", true, false, 10));
        depot.Motifs.Add(new MotifReglable(51, RegleMotifs.ReceptionPeremptionCourte, "autre", "Autre (préciser)", true, true, 999));
        return new MotifsActifs(depot);
    }

    private static Receptionner Reception(AchatsEnMemoire achats, JournalEspion journal, int mois = 6) =>
        new(achats, new DroitsFactices("achats.receptionner", "prix.modifier"), new HorlogeFixe(Aujourdhui), journal,
            reglage: new ReglageEnMemoire(mois), motifs: Motifs());

    private static SaisieReception Saisie(DateOnly peremption, string? code = null, string? texte = null) =>
        new(1, null, "BL-255", null, [new LigneReceptionSaisie(1, "x", "L1", peremption, 5, 100m)],
            MotifPeremptionCode: code, MotifPeremptionTexte: texte);

    [Fact]
    public async Task Lot_court_sans_motif_refuse_avec_le_champ_du_motif()
    {
        var achats = new AchatsEnMemoire();
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() =>
            Reception(achats, new JournalEspion()).ExecuterAsync(Saisie(Aujourdhui.AddMonths(2)), 5));
        Assert.Equal(RegleAchats.ChampMotifPeremption, ex.Champ);
        Assert.Contains("minimum 6 mois", ex.Message);
        Assert.Null(achats.ReceptionRecue);
    }

    [Fact]
    public async Task Lot_court_avec_motif_entre_et_s_inscrit_au_journal()
    {
        var achats = new AchatsEnMemoire();
        var journal = new JournalEspion();
        await Reception(achats, journal).ExecuterAsync(Saisie(Aujourdhui.AddMonths(2), "besoin_urgent"), 5);
        Assert.NotNull(achats.ReceptionRecue);
        var i = journal.Actions.IndexOf(Receptionner.ActionPeremptionCourte);
        Assert.True(i >= 0);
        Assert.Equal(("besoin_urgent", (object?)6), ((string?)journal.Details[i]["motif_code"], journal.Details[i]["minimum_mois"]));
    }

    [Fact]
    public async Task Autre_sans_precision_refuse()
    {
        var achats = new AchatsEnMemoire();
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            Reception(achats, new JournalEspion()).ExecuterAsync(Saisie(Aujourdhui.AddMonths(2), "autre"), 5));
        Assert.Null(achats.ReceptionRecue);
    }

    [Fact]
    public async Task Motif_hors_liste_refuse() =>
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            Reception(new AchatsEnMemoire(), new JournalEspion()).ExecuterAsync(Saisie(Aujourdhui.AddMonths(2), "inconnu"), 5));

    [Fact]
    public async Task Lot_long_ou_controle_desactive_sans_motif_ni_journal()
    {
        var journal = new JournalEspion();
        await Reception(new AchatsEnMemoire(), journal).ExecuterAsync(Saisie(Aujourdhui.AddYears(1)), 5);
        await Reception(new AchatsEnMemoire(), journal, mois: 0).ExecuterAsync(Saisie(Aujourdhui.AddMonths(1)), 5);
        Assert.DoesNotContain(Receptionner.ActionPeremptionCourte, journal.Actions);
    }

    [Fact]
    public async Task Lot_deja_perime_reste_refuse_meme_avec_motif()
    {
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() =>
            Reception(new AchatsEnMemoire(), new JournalEspion()).ExecuterAsync(Saisie(Aujourdhui, "besoin_urgent"), 5));
        Assert.Contains("périmé", ex.Message);
    }

    [Fact]
    public async Task Ecart_valide_plus_tard_ne_redemande_pas_le_motif_et_journalise_celui_de_la_facture()
    {
        // Relecture du 2026-12-16 : contrôle fait à la saisie de la facture ; un lot devenu court depuis entre sans motif
        var achats = new AchatsEnMemoire();
        var journal = new JournalEspion();
        await Reception(achats, journal).ExecuterDepuisComptageAsync(Saisie(Aujourdhui.AddMonths(2)), 5, 77, peremptionControlee: true);
        Assert.NotNull(achats.ReceptionRecue);
        Assert.DoesNotContain(Receptionner.ActionPeremptionCourte, journal.Actions);

        var avecMotif = new JournalEspion();
        await Reception(new AchatsEnMemoire(), avecMotif).ExecuterDepuisComptageAsync(Saisie(Aujourdhui.AddMonths(2), "besoin_urgent"), 5, 78,
            peremptionControlee: true);
        Assert.Contains(Receptionner.ActionPeremptionCourte, avecMotif.Actions);

        // Facture d'une livraison comptée sans écart : contrôle du jour, comme une réception directe
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            Reception(new AchatsEnMemoire(), new JournalEspion()).ExecuterDepuisComptageAsync(Saisie(Aujourdhui.AddMonths(2)), 5, 79));
    }

    [Fact]
    public async Task Achat_a_un_confrere_exempte()
    {
        var achats = new AchatsEnMemoire();
        await Reception(achats, new JournalEspion()).ExecuterAchatConfrereAsync(Saisie(Aujourdhui.AddMonths(2)), 5);
        Assert.NotNull(achats.ReceptionRecue);
    }

    [Fact]
    public async Task Reglage_reserve_aux_reglages_borne_et_journalise()
    {
        var reglage = new ReglageEnMemoire(6);
        await Assert.ThrowsAnyAsync<Exception>(() =>
            new ReglerPeremptionReception(reglage, new DroitsFactices("achats.receptionner")).EnregistrerAsync(3, 5));
        var regler = new ReglerPeremptionReception(reglage, new DroitsFactices("admin.parametres"));
        await Assert.ThrowsAsync<RegleMetierException>(() => regler.EnregistrerAsync(61, 5));
        Assert.Equal(6, reglage.Mois);

        await regler.EnregistrerAsync(3, 5);
        Assert.Equal(3, reglage.Mois);
        Assert.Equal(ReglerPeremptionReception.ActionReglage, reglage.Journal!.Action);
        Assert.Equal((object?)6, reglage.Journal.Details["avant"]);
        Assert.Equal((object?)3, reglage.Journal.Details["apres"]);
    }
}
