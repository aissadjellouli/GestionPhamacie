using Pharma.Application.Administration;
using Pharma.Application.Catalogue;
using Pharma.Application.Commun;
using Pharma.Application.Patients;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests.Patients;

/// <summary>
/// Droits des patients (loi 18-07, art. 35 ; script 243) : accès et rectification gratuits, réponse sous 10 jours (calendaires, à confirmer).
/// Droit « patients.droits_personnes », identité vérifiée obligatoire, accès clos seulement après l'édition du PDF, rectification close avec la
/// note de ce qui a été rectifié, refus motivé, journal à chaque étape sans donnée personnelle.
/// </summary>
public class DroitsPersonnesTests
{
    private const long Employe = 3;
    private static readonly DateOnly Jour = new(2026, 12, 14);
    private static readonly FichePatient Ali = new(1, "Benali", "Ali", null, null, null, null, null, false, 0);

    private sealed class Depot : IDemandesDroitsPersonnes
    {
        public List<DemandeDroitPersonne> Demandes { get; } = [];
        public int Editions { get; private set; }
        public Task<long> CreerAsync(long patientId, string nature, DateOnly recueLe, DateOnly echeanceLe, string identiteVerifiee, string? objet, long utilisateurId,
            CancellationToken ct = default)
        {
            var id = Demandes.Count + 1;
            Demandes.Add(new DemandeDroitPersonne(id, patientId, "Benali Ali", nature, recueLe, echeanceLe, identiteVerifiee, objet, RegleDroitsPersonnes.StatutRecue,
                null, null, null, null, null, DateTime.UtcNow, "Employé", 0, "dans_les_temps"));
            return Task.FromResult((long)id);
        }
        public Task<DemandeDroitPersonne?> LireAsync(long id, DateOnly aujourdhui, CancellationToken ct = default) => Task.FromResult(Demandes.FirstOrDefault(d => d.Id == id));
        public Task<Page<DemandeDroitPersonne>> PageAsync(FiltreDemandesDroits f, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<DemandeDroitPersonne>(Demandes, Demandes.Count, page.Page, page.Taille));
        public Task MarquerEditionAsync(long id, DateTime quandUtc, CancellationToken ct = default)
        {
            Editions++;
            var i = Demandes.FindIndex(d => d.Id == id);
            Demandes[i] = Demandes[i] with { AccesEditeLe = quandUtc };
            return Task.CompletedTask;
        }
        public Task<bool> CloturerAsync(long id, string statut, DateTime quandUtc, long utilisateurId, string? rectification, string? refusMotif, CancellationToken ct = default)
        {
            var i = Demandes.FindIndex(d => d.Id == id);
            if (Demandes[i].Statut != RegleDroitsPersonnes.StatutRecue) return Task.FromResult(false);
            Demandes[i] = Demandes[i] with { Statut = statut, TraiteeLe = quandUtc, Rectification = rectification, RefusMotif = refusMotif };
            return Task.FromResult(true);
        }
        public Task<CompteursDroitsPersonnes> CompterAsync(DateOnly aujourdhui, CancellationToken ct = default) => Task.FromResult(new CompteursDroitsPersonnes(0, 0));
        public Task<DonneesPatientEdition?> DonneesAsync(long patientId, CancellationToken ct = default) =>
            Task.FromResult<DonneesPatientEdition?>(patientId == 1 ? new DonneesPatientEdition("Benali Ali", [new SectionDonnees("Identité", ["Donnée", "Valeur"], [["Nom", "Benali"]])]) : null);
    }

    private sealed class Documents : IDocumentsDroitsPersonnes
    {
        public ContenuEditionDonnees? Dernier { get; private set; }
        public byte[] EditionDonnees(ContenuEditionDonnees contenu) { Dernier = contenu; return [1, 2, 3]; }
    }

    private sealed class Pharmacie : IPharmacie
    {
        public Task<IdentitePharmacie> LireAsync(CancellationToken ct = default) => Task.FromResult(new IdentitePharmacie("Pharmacie du Centre", null, null, null, null, null, "fr"));
        public Task EnregistrerAsync(IdentitePharmacie identite, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static (DroitsPersonnes Cas, Depot Depot, Documents Documents, JournalEspion Journal) Monter(params string[] droits)
    {
        var (depot, documents, journal) = (new Depot(), new Documents(), new JournalEspion());
        return (new DroitsPersonnes(depot, new FichesFamille(Ali), documents, new Pharmacie(), new DroitsFactices(droits), journal, new HorlogeFixe(Jour)), depot, documents, journal);
    }

    private const string Droit = Permissions.PatientsDroitsPersonnes;

    [Fact]
    public void Le_delai_est_de_10_jours_calendaires_et_les_etats_se_lisent_sur_l_echeance()
    {
        Assert.Equal(new DateOnly(2026, 12, 11), RegleDroitsPersonnes.Echeance(new DateOnly(2026, 12, 1)));
        var echeance = new DateOnly(2026, 12, 20);
        Assert.Equal("dans_les_temps", RegleDroitsPersonnes.Delai("recue", echeance, new DateOnly(2026, 12, 10)));
        Assert.Equal("proche", RegleDroitsPersonnes.Delai("recue", echeance, new DateOnly(2026, 12, 17)));   // 3 jours
        Assert.Equal("proche", RegleDroitsPersonnes.Delai("recue", echeance, echeance));                      // dernier jour
        Assert.Equal("en_retard", RegleDroitsPersonnes.Delai("recue", echeance, new DateOnly(2026, 12, 21)));
        Assert.Equal("close", RegleDroitsPersonnes.Delai("traitee", echeance, new DateOnly(2026, 12, 30)));
        Assert.Equal(-1, RegleDroitsPersonnes.JoursRestants(echeance, new DateOnly(2026, 12, 21)));
    }

    [Fact]
    public async Task Sans_le_droit_tout_est_refuse_et_rien_n_est_ecrit()
    {
        var (cas, depot, _, journal) = Monter(Permissions.CaisseVendre);
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.EnregistrerAsync(1, "acces", null, "CNI", null, Employe));
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ListerAsync(null, null, null, null, false, null, null, new DemandePage(), Employe));
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.EditerDonneesAsync(1, Employe));
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.TraiterAsync(1, null, Employe));
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.RefuserAsync(1, "motif", Employe));
        Assert.Empty(depot.Demandes);
        Assert.Empty(journal.Actions);
    }

    [Fact]
    public async Task L_enregistrement_calcule_l_echeance_et_journalise_sans_donnee_personnelle()
    {
        var (cas, depot, _, journal) = Monter(Droit);
        var id = await cas.EnregistrerAsync(1, "acces", new DateOnly(2026, 12, 10), "  Carte nationale d'identité présentée ", "  tout voir ", Employe);
        var d = depot.Demandes.Single();
        Assert.Equal(id, d.Id);
        Assert.Equal(new DateOnly(2026, 12, 20), d.EcheanceLe);
        Assert.Equal("Carte nationale d'identité présentée", d.IdentiteVerifiee);
        Assert.Equal("tout voir", d.Objet);
        Assert.Equal([DroitsPersonnes.ActionDemande], journal.Actions);
        Assert.DoesNotContain(journal.Details[0], x => x.Value is string s && s.Contains("Carte"));
    }

    [Fact]
    public async Task La_date_de_reception_est_aujourd_hui_par_defaut_jamais_dans_le_futur_ni_trop_ancienne()
    {
        var (cas, depot, _, _) = Monter(Droit);
        await cas.EnregistrerAsync(1, "rectification", null, "CNI", null, Employe);
        Assert.Equal(Jour, depot.Demandes.Single().RecueLe);
        Assert.Equal(Jour.AddDays(10), depot.Demandes.Single().EcheanceLe);
        var futur = await Assert.ThrowsAsync<RegleMetierException>(() => cas.EnregistrerAsync(1, "acces", Jour.AddDays(1), "CNI", null, Employe));
        Assert.Equal("recue_le", futur.Champ);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.EnregistrerAsync(1, "acces", Jour.AddDays(-61), "CNI", null, Employe));
    }

    [Theory]
    [InlineData("autre", "CNI", "nature")]
    [InlineData(null, "CNI", "nature")]
    [InlineData("acces", "  ", "identite_verifiee")]
    [InlineData("acces", null, "identite_verifiee")]
    public async Task Une_demande_incomplete_est_refusee_avec_le_champ_en_cause(string? nature, string? identite, string champ)
    {
        var (cas, depot, _, _) = Monter(Droit);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.EnregistrerAsync(1, nature, null, identite, null, Employe));
        Assert.Equal(champ, e.Champ);
        Assert.Empty(depot.Demandes);
    }

    [Fact]
    public async Task Un_patient_inconnu_est_refuse()
    {
        var (cas, _, _, _) = Monter(Droit);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.EnregistrerAsync(99, "acces", null, "CNI", null, Employe));
        Assert.Equal("patient", e.Champ);
    }

    [Fact]
    public async Task L_acces_ne_se_cloture_qu_apres_l_edition_du_pdf_et_chaque_edition_est_journalisee()
    {
        var (cas, depot, documents, journal) = Monter(Droit);
        var id = await cas.EnregistrerAsync(1, "acces", null, "CNI", null, Employe);

        await Assert.ThrowsAsync<RegleMetierException>(() => cas.TraiterAsync(id, null, Employe));

        var (pdf, nom) = await cas.EditerDonneesAsync(id, Employe);
        Assert.Equal([1, 2, 3], pdf);
        Assert.Contains("donnees_patient_1", nom);
        Assert.Equal("Benali Ali", documents.Dernier!.Patient);
        Assert.Equal(1, depot.Editions);

        await cas.TraiterAsync(id, null, Employe);
        Assert.Equal(RegleDroitsPersonnes.StatutTraitee, depot.Demandes.Single().Statut);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.TraiterAsync(id, null, Employe));   // déjà close

        // Réédition après la clôture : tracée, sans changer la demande close
        await cas.EditerDonneesAsync(id, Employe);
        Assert.Equal(1, depot.Editions);
        Assert.Equal([DroitsPersonnes.ActionDemande, DroitsPersonnes.ActionEdition, DroitsPersonnes.ActionTraitee, DroitsPersonnes.ActionEdition], journal.Actions);
    }

    [Fact]
    public async Task L_edition_ne_concerne_qu_un_acces_non_refuse()
    {
        var (cas, _, _, _) = Monter(Droit);
        var rectif = await cas.EnregistrerAsync(1, "rectification", null, "CNI", null, Employe);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.EditerDonneesAsync(rectif, Employe));
        var acces = await cas.EnregistrerAsync(1, "acces", null, "CNI", null, Employe);
        await cas.RefuserAsync(acces, "demande d'un tiers sans mandat", Employe);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.EditerDonneesAsync(acces, Employe));
    }

    [Fact]
    public async Task La_rectification_se_cloture_avec_la_note_de_ce_qui_a_ete_rectifie()
    {
        var (cas, depot, _, journal) = Monter(Droit);
        var id = await cas.EnregistrerAsync(1, "rectification", null, "CNI", "mauvais téléphone", Employe);

        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.TraiterAsync(id, "   ", Employe));
        Assert.Equal("rectification", e.Champ);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.TraiterAsync(id, new string('x', RegleDroitsPersonnes.NoteMax + 1), Employe));

        await cas.TraiterAsync(id, " Téléphone corrigé ", Employe);
        var d = depot.Demandes.Single();
        Assert.Equal((RegleDroitsPersonnes.StatutTraitee, "Téléphone corrigé"), (d.Statut, d.Rectification));
        Assert.Equal(DroitsPersonnes.ActionTraitee, journal.Actions.Last());
        Assert.DoesNotContain(journal.Details.Last(), x => x.Value is string s && s.Contains("Téléphone"));
    }

    [Fact]
    public async Task Un_refus_doit_etre_motive_et_la_demande_refusee_est_close()
    {
        var (cas, depot, _, journal) = Monter(Droit);
        var id = await cas.EnregistrerAsync(1, "acces", null, "CNI", null, Employe);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.RefuserAsync(id, " ", Employe));
        Assert.Equal("refus_motif", e.Champ);
        await cas.RefuserAsync(id, " identité non établie ", Employe);
        var d = depot.Demandes.Single();
        Assert.Equal((RegleDroitsPersonnes.StatutRefusee, "identité non établie"), (d.Statut, d.RefusMotif));
        Assert.Equal(DroitsPersonnes.ActionRefusee, journal.Actions.Last());
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.RefuserAsync(id, "encore", Employe));
    }

    [Theory]
    [InlineData("inconnu", null)]
    [InlineData(null, "autre")]
    public async Task Les_filtres_inconnus_sont_refuses(string? statut, string? nature)
    {
        var (cas, _, _, _) = Monter(Droit);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ListerAsync(statut, nature, null, null, false, null, null, new DemandePage(), Employe));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ListerAsync(null, null, new DateOnly(2026, 12, 5), new DateOnly(2026, 12, 1), false, null, null, new DemandePage(), Employe));
    }

    // ---- Barre d'état ----

    [Fact]
    public void Les_compteurs_de_la_barre_suivent_le_droit_et_la_nomenclature_est_reservee_au_titulaire()
    {
        var bruts = new CompteursBarre(0, 0, 0, 0, 0, false, DroitsPersonnesEnRetard: 2, DroitsPersonnesProches: 1, NomenclatureJours: 75);
        var avecDroit = RegleCompteursBarre.Filtrer(bruts, [Droit], titulaire: false);
        Assert.Equal((2, 1, 0), (avecDroit.DroitsPersonnesEnRetard, avecDroit.DroitsPersonnesProches, avecDroit.NomenclatureJours));
        var sansDroit = RegleCompteursBarre.Filtrer(bruts, [Permissions.CaisseVendre], titulaire: false);
        Assert.Equal((0, 0, 0), (sansDroit.DroitsPersonnesEnRetard, sansDroit.DroitsPersonnesProches, sansDroit.NomenclatureJours));
        Assert.Equal(75, RegleCompteursBarre.Filtrer(bruts, [], titulaire: true).NomenclatureJours);
    }

    [Fact]
    public void La_nomenclature_est_ancienne_au_dela_de_2_mois()
    {
        var maintenant = new DateTime(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);
        Assert.False(RegleAncienneteNomenclature.EstAncienne(new DateTime(2026, 10, 13, 10, 0, 0, DateTimeKind.Utc), maintenant));   // pile 2 mois
        Assert.True(RegleAncienneteNomenclature.EstAncienne(new DateTime(2026, 10, 13, 9, 59, 0, DateTimeKind.Utc), maintenant));
        Assert.False(RegleAncienneteNomenclature.EstAncienne(new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc), maintenant));
        Assert.Equal(75, RegleAncienneteNomenclature.Jours(new DateTime(2026, 9, 29, 10, 0, 0, DateTimeKind.Utc), maintenant));
    }
}
