using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>
/// Reste d'ordonnance à délivrer (script 231, Q5 du 2026-12-09) : délivrance partielle sur l'ordonnance de la vente (médecin ou scan exigés,
/// jamais un psychotrope), délivrance du reste à la visite suivante (même patient, au plus ce qui reste), sans volet Chifa payée par le
/// patient (option restrictive, à confirmer), clôture motivée, journal.
/// </summary>
public class RestesOrdonnanceTests
{
    private const long Patient = 50, Vendeur = 9;
    private static readonly DateOnly Jour = CatalogueEnMemoire.Aujourdhui;

    private sealed class Faux : IRestesOrdonnance
    {
        public List<ResteOrdonnance> Restes { get; } = [];
        public (long Id, string Motif, JournalDansTransaction Journal)? Clos;
        public Task<ResteOrdonnance?> ResteAsync(long id, CancellationToken ct = default) => Task.FromResult(Restes.FirstOrDefault(r => r.Id == id));
        public Task<Page<ResteOrdonnance>> RestesAsync(FiltreRestesOrdonnance f, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<ResteOrdonnance>(Restes, Restes.Count, page.Page, page.Taille));
        public Task<IReadOnlyList<ResteOrdonnance>> OuvertsPatientAsync(long patientId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ResteOrdonnance>>(Restes.Where(r => r.PatientId == patientId && r.Statut == "ouvert").ToList());
        public Task CloreAsync(long id, string motif, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            Clos = (id, motif, journal);
            return Task.CompletedTask;
        }
    }

    private static ResteOrdonnance Reste(long id = 5, long patient = Patient, int prescrit = 3, int delivre = 1, string statut = "ouvert") =>
        new(id, patient, "ESSAI", 2, "Amoxicilline", prescrit, delivre, statut, DateTime.UtcNow, 40, Jour.AddDays(-5), null, 1, "Dr ESSAI", "09",
            900, "T-1", null, null, null);

    private static (Encaisser Cas, VentesEspion Ventes) Caisse(Faux f)
    {
        var ventes = new VentesEspion();
        var patients = new PatientsEnMemoire
        {
            Fiche = new Pharma.Application.Patients.FichePatient(Patient, "ESSAI", null, null, null, null, "690755008888/02", 1, false, 0,
                DateFinDroit: Jour.AddDays(200))
        };
        return (new Encaisser(new CatalogueEnMemoire(), patients, ventes, new SessionsEnMemoire(), new DroitsFactices(["caisse.vendre"]),
            new HorlogeFixe(Jour), new ScansEnMemoire(), journal: new JournalEspion(), voletsChifa: new VoletsChifaEnMemoire(), restes: f), ventes);
    }

    private static CommandeVente Vente(long produit = 2, long lot = 20, int quantite = 1, bool tiersPayant = false, bool ordonnance = true,
        IReadOnlyList<PrescritSaisi>? prescrits = null, IReadOnlyList<long>? restes = null) =>
        new([new LigneCommande(produit, lot, quantite)], tiersPayant, tiersPayant ? 1 : null, tiersPayant ? 80 : null, Patient,
            ordonnance ? new OrdonnanceSaisie(1, Jour, null) : null, 0, ModePaiement.Especes, 100_000m,
            MotifSansVoletCode: tiersPayant ? "carte_absente" : null, Prescrits: prescrits, RestesDelivres: restes);

    [Fact]
    public async Task Delivrance_partielle_garde_le_reste_sur_l_ordonnance_de_la_vente_et_journalise()
    {
        var (cas, ventes) = Caisse(new Faux());
        await cas.ExecuterAsync(Vente(quantite: 1, prescrits: [new PrescritSaisi(2, 3)]), Vendeur, "Caisse 1");
        var c = Assert.Single(ventes.Recu!.Restes!.Creations);
        Assert.Equal((2L, 3, 1), (c.ProduitId, c.Prescrit, c.Delivre));
        Assert.Equal(Patient, ventes.Recu.Restes.PatientId);
        var j = ventes.Recu.Journaux!.Single(x => x.Action == Encaisser.ActionResteCree);
        Assert.Equal(2, j.Details(new ContexteJournal(1, "V"))["reste"]);
    }

    [Fact]
    public async Task Delivrance_partielle_refusee_sans_ordonnance_tout_delivre_ou_psychotrope()
    {
        var (cas, ventes) = Caisse(new Faux());
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(ordonnance: false, prescrits: [new(2, 3)]), Vendeur, "Caisse 1"));
        Assert.True(e.Champ == "ordonnance", e.Message);
        e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(quantite: 3, prescrits: [new(2, 3)]), Vendeur, "Caisse 1"));
        Assert.Equal("prescrit", e.Champ);
        e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(produit: 7, lot: 70, prescrits: [new(7, 3)]), Vendeur, "Caisse 1"));
        Assert.Contains("psychotrope", e.Message);
        Assert.Null(ventes.Recu);
    }

    [Fact]
    public async Task Reste_delivre_sans_volet_paye_par_le_patient_aucune_part_de_l_organisme()
    {
        var f = new Faux();
        f.Restes.Add(Reste());
        var (cas, ventes) = Caisse(f);
        await cas.ExecuterAsync(Vente(quantite: 2, tiersPayant: true, restes: [5]), Vendeur, "Caisse 1");
        var r = ventes.Recu!;
        var d = Assert.Single(r.Restes!.Delivrances);
        Assert.Equal((5L, 2), (d.ResteId, d.Quantite));
        Assert.True(r.Vente.Lignes[0].HorsTiersPayant);
        Assert.Equal(0m, r.Vente.PartOrganisme);
        var j = r.Journaux!.Single(x => x.Action == Encaisser.ActionResteDelivre).Details(new ContexteJournal(1, "V"));
        Assert.Equal(RegleResteOrdonnance.Delivre, j["statut_apres"]);
        Assert.True((bool)j["paye_par_le_patient"]!);
    }

    [Fact]
    public async Task Reste_delivre_au_plus_ce_qui_reste_au_meme_patient_et_ouvert()
    {
        var f = new Faux();
        f.Restes.Add(Reste());
        f.Restes.Add(Reste(id: 6, patient: 51));
        f.Restes.Add(Reste(id: 7, statut: "clos"));
        var (cas, ventes) = Caisse(f);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(quantite: 3, restes: [5]), Vendeur, "Caisse 1"));
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(quantite: 1, restes: [6]), Vendeur, "Caisse 1"));
        Assert.True(e.Champ == "patient", e.Message);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Vente(quantite: 1, restes: [7]), Vendeur, "Caisse 1"));
        Assert.Null(ventes.Recu);
        // Nouvelle délivrance partielle : 1 sur les 2 restantes, le reste reste ouvert
        await cas.ExecuterAsync(Vente(quantite: 1, restes: [5]), Vendeur, "Caisse 1");
        Assert.Equal(RegleResteOrdonnance.Ouvert,
            ventes.Recu!.Journaux!.Single(x => x.Action == Encaisser.ActionResteDelivre).Details(new ContexteJournal(1, "V"))["statut_apres"]);
    }

    [Fact]
    public async Task Cloture_avec_motif_journalisee_reste_ouvert_seulement()
    {
        var f = new Faux();
        f.Restes.Add(Reste());
        f.Restes.Add(Reste(id: 7, statut: "delivre", delivre: 3));
        var cas = new CloreResteOrdonnance(f);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(5, " ", Vendeur));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(7, "servi ailleurs", Vendeur));
        await cas.ExecuterAsync(5, " servi ailleurs ", Vendeur);
        Assert.Equal((5L, "servi ailleurs"), (f.Clos!.Value.Id, f.Clos.Value.Motif));
        Assert.Equal(CloreResteOrdonnance.ActionJournal, f.Clos.Value.Journal.Action);
    }
}
