using Pharma.Application.Commun;
using Pharma.Application.Fiscal;
using Pharma.Application.Patients;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Domain.Factures;

namespace Pharma.Application.Tests;

/// <summary>
/// Lot « petits correctifs de conformité » (décisions du titulaire du 2026-12-13) : droit de timbre réglé par le titulaire (journal avant /
/// après), anonymisation des patients inactifs (désactivée par défaut, titulaire seul, nombre seulement au journal), alerte TVA 0 % hors
/// nomenclature (non bloquante), mention du report d'une facture remplacée.
/// </summary>
public class ConformiteDecembre2026Tests
{
    private sealed class TimbreEnMemoire : IDroitTimbreDepot
    {
        public bool? Factures, Tickets;
        public bool EditeurFactures, EditeurTickets;
        public int Ecritures;
        public Task<ReglageDroitTimbre> LireAsync(CancellationToken ct = default) =>
            Task.FromResult(new ReglageDroitTimbre(Factures ?? EditeurFactures, Tickets ?? EditeurTickets, Factures, Tickets, EditeurFactures, EditeurTickets));
        public Task EnregistrerAsync(bool? factures, bool? tickets, long utilisateurId, CancellationToken ct = default)
        {
            (Factures, Tickets) = (factures, tickets);
            Ecritures++;
            return Task.CompletedTask;
        }
    }

    private sealed class AnonymisationEnMemoire : IAnonymisationPatients
    {
        public ReglageAnonymisation Reglage = new(false, 6, null, null);
        public int Candidats = 3, Anonymises;
        public Task<ReglageAnonymisation> LireAsync(CancellationToken ct = default) => Task.FromResult(Reglage);
        public Task EnregistrerAsync(bool active, int annees, long utilisateurId, CancellationToken ct = default)
        {
            Reglage = Reglage with { Active = active, Annees = annees };
            return Task.CompletedTask;
        }
        public Task<int> ExecuterAsync(bool simulation, long? utilisateurId, CancellationToken ct = default)
        {
            if (!simulation) Anonymises += Candidats;
            return Task.FromResult(Candidats);
        }
    }

    [Fact]
    public async Task Droit_de_timbre_desactive_par_defaut_et_choix_du_titulaire_journalise()
    {
        var depot = new TimbreEnMemoire();
        Assert.False((await new ConsulterDroitTimbre(depot).ExecuterAsync()).Factures);
        var journal = new JournalEspion();
        await Assert.ThrowsAsync<DroitRefuseException>(() => new ModifierDroitTimbre(depot, new DroitsFactices(), journal).ExecuterAsync(true, null, 5));
        var titulaire = new ModifierDroitTimbre(depot, new DroitsFactices { Titulaire = true }, journal);
        await titulaire.ExecuterAsync(true, null, 5);
        var r = await depot.LireAsync();
        Assert.True(r.Factures);
        Assert.False(r.Tickets);
        Assert.Equal("droit_timbre_reglage", Assert.Single(journal.Actions));
        Assert.Contains("désactivé", journal.Details[0]["avant"]!.ToString());
        Assert.Contains("choix du titulaire : activé", journal.Details[0]["apres"]!.ToString());
        // Même choix : rien d'écrit
        await titulaire.ExecuterAsync(true, null, 5);
        Assert.Equal(1, depot.Ecritures);
    }

    [Fact]
    public async Task Anonymisation_desactivee_par_defaut_titulaire_seul_et_journal_sans_nom()
    {
        var depot = new AnonymisationEnMemoire();
        var journal = new JournalEspion();
        var employe = new AnonymiserPatientsInactifs(depot, new DroitsFactices(), journal);
        var titulaire = new AnonymiserPatientsInactifs(depot, new DroitsFactices { Titulaire = true }, journal);

        await Assert.ThrowsAsync<DroitRefuseException>(() => employe.ExecuterAsync(true, 5));
        Assert.Equal(3, await titulaire.ExecuterAsync(true, 5));                 // simulation : rien de modifié
        await Assert.ThrowsAsync<RegleMetierException>(() => titulaire.ExecuterAsync(false, 5));
        Assert.Equal(0, await titulaire.ExecuterAutomatiqueAsync());              // tâche : rien tant que désactivée
        Assert.Equal(0, depot.Anonymises);
        await Assert.ThrowsAsync<RegleMetierException>(() => titulaire.ReglerAsync(true, 5, 5));
        await titulaire.ReglerAsync(true, 8, 5);
        Assert.Equal(3, await titulaire.ExecuterAsync(false, 5));
        Assert.Equal(3, depot.Anonymises);
        Assert.Equal(["anonymisation_reglage", "patients_anonymises"], journal.Actions);
        Assert.Equal(3, journal.Details[1]["nombre"]);
        Assert.Single(journal.Details[1]);
    }

    [Theory]
    [InlineData(0, false, true)]
    [InlineData(0, true, false)]
    [InlineData(9, false, false)]
    [InlineData(19, false, false)]
    public void Alerte_tva_zero_hors_nomenclature_non_bloquante(int taux, bool dansNomenclature, bool alerte) =>
        Assert.Equal(alerte, RegleProduit.AlerteTvaExoneree(taux, dansNomenclature) is not null);

    [Fact]
    public void Mention_du_report_d_une_facture_remplacee()
    {
        Assert.StartsWith("Dont 80,00 DA", RegleFacture.CommentaireReport(null, 80m).Replace(' ', ' ').Replace(' ', ' '));
        Assert.StartsWith("Livraison — Dont", RegleFacture.CommentaireReport(" Livraison ", 1m));
    }
}
