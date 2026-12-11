using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>
/// Reste d'ordonnance, décisions du titulaire du 2026-12-11 (« go recommandations », script 232) : réglage « Tiers payant sur un reste
/// d'ordonnance » (désactivé par défaut, imposé par le serveur) et retour d'une vente liée à un reste (« Remettre ces boîtes dans le reste
/// à délivrer », cochée par défaut, journalisé).
/// </summary>
public class RecommandationsResteOrdonnanceTests
{
    private const long Patient = 50, Vendeur = 9;
    private static readonly DateOnly Jour = CatalogueEnMemoire.Aujourdhui;

    /// <summary>Seuls les réglages sont lus par l'encaissement d'un reste.</summary>
    private sealed class ReglagesInstances(bool tiersPayantReste) : IVentesEnInstance
    {
        public Task<ParametresInstance> ParametresAsync(CancellationToken ct = default) =>
            Task.FromResult(new ParametresInstance(TiersPayantResteOrdonnance: tiersPayantReste));
        public Task EnregistrerParametresAsync(ParametresInstance p, long u, JournalDansTransaction j, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> PatientExisteAsync(long patientId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<SituationPatientInstance> SituationPatientAsync(long patientId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PriseEcrite> EcrirePriseAsync(PriseAEcrire p, Func<PriseEcrite, JournalDansTransaction> journal, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<PageInstances> InstancesAsync(FiltreInstances f, DateOnly a, DemandePage page, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Instance?> InstanceAsync(long id, CancellationToken ct = default) => Task.FromResult<Instance?>(null);
        public Task ProlongerAsync(long id, DateOnly n, long u, JournalDansTransaction j, CancellationToken ct = default) => throw new NotSupportedException();
        public Task CloreAsync(ClotureAEcrire c, JournalDansTransaction j, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<int> EchuesAsync(DateOnly a, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class Restes : IRestesOrdonnance
    {
        public Task<ResteOrdonnance?> ResteAsync(long id, CancellationToken ct = default) => Task.FromResult<ResteOrdonnance?>(
            new(id, Patient, "ESSAI", 2, "Amoxicilline", 3, 1, "ouvert", DateTime.UtcNow, 40, Jour.AddDays(-5), null, 1, "Dr ESSAI", "09",
                900, "T-1", null, null, null));
        public Task<Page<ResteOrdonnance>> RestesAsync(FiltreRestesOrdonnance f, DemandePage page, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<ResteOrdonnance>> OuvertsPatientAsync(long patientId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task CloreAsync(long id, string motif, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private static (Encaisser Cas, VentesEspion Ventes) Caisse(IVentesEnInstance? instances)
    {
        var ventes = new VentesEspion();
        var patients = new PatientsEnMemoire
        {
            Fiche = new Pharma.Application.Patients.FichePatient(Patient, "ESSAI", null, null, null, null, "690755008888/02", 1, false, 0,
                DateFinDroit: Jour.AddDays(200))
        };
        return (new Encaisser(new CatalogueEnMemoire(), patients, ventes, new SessionsEnMemoire(), new DroitsFactices(["caisse.vendre"]),
            new HorlogeFixe(Jour), new ScansEnMemoire(), journal: new JournalEspion(), voletsChifa: new VoletsChifaEnMemoire(),
            instances: instances, restes: new Restes()), ventes);
    }

    private static CommandeVente VenteReste() =>
        new([new LigneCommande(2, 20, 2)], true, 1, 80, Patient, new OrdonnanceSaisie(1, Jour, null), 0, ModePaiement.Especes, 100_000m,
            MotifSansVoletCode: "carte_absente", RestesDelivres: [5]);

    [Fact]
    public async Task Reglage_desactive_par_defaut_les_boites_du_reste_sont_payees_par_le_patient()
    {
        Assert.False(new ParametresInstance().TiersPayantResteOrdonnance);
        foreach (var instances in new IVentesEnInstance?[] { null, new ReglagesInstances(false) })
        {
            var (cas, ventes) = Caisse(instances);
            await cas.ExecuterAsync(VenteReste(), Vendeur, "Caisse 1");
            Assert.True(ventes.Recu!.Vente.Lignes[0].HorsTiersPayant);
            Assert.Equal(0m, ventes.Recu.Vente.PartOrganisme);
            var j = ventes.Recu.Journaux!.Single(x => x.Action == Encaisser.ActionResteDelivre).Details(new ContexteJournal(1, "V"));
            Assert.Equal((true, false), ((bool)j["paye_par_le_patient"]!, (bool)j["tiers_payant_reste"]!));
        }
    }

    [Fact]
    public async Task Reglage_active_la_part_de_l_organisme_est_calculee_normalement()
    {
        var (cas, ventes) = Caisse(new ReglagesInstances(true));
        await cas.ExecuterAsync(VenteReste(), Vendeur, "Caisse 1");
        Assert.False(ventes.Recu!.Vente.Lignes[0].HorsTiersPayant);
        Assert.True(ventes.Recu.Vente.PartOrganisme > 0);
        var j = ventes.Recu.Journaux!.Single(x => x.Action == Encaisser.ActionResteDelivre).Details(new ContexteJournal(1, "V"));
        Assert.Equal((false, true), ((bool)j["paye_par_le_patient"]!, (bool)j["tiers_payant_reste"]!));
    }

    [Fact]
    public async Task Reglage_enregistre_par_le_droit_des_reglages_avec_le_reste_des_instances()
    {
        Assert.Equal(new ParametresInstance(2, 8000m, 15, true, true), RegleInstance.Reglages(2, 8000m, 15, true, true));
        Assert.False(RegleInstance.Reglages(1, 5000m, 30, false).TiersPayantResteOrdonnance);
        await Task.CompletedTask;
    }

    // ---- Retour d'une vente liée à un reste (décision 2) ----

    /// <summary>
    /// Vente T-000030 : 2 boîtes d'Amoxicilline (produit 2) qui ont délivré le reste 5 (3 prescrites, toutes délivrées : « délivré »),
    /// 1 boîte de Sintrom (produit 9) sur le reste 6 clos avec motif, 1 boîte de sirop sans reste.
    /// </summary>
    private static VenteRetournable VenteLiee(int remisDeLaVente = 0) => new(
        new VenteAnnulable(30, "T-000030", DateTime.UtcNow, "Vendeur", "ESSAI", 600, 600, 0, "especes", "validee", false, false, [], PatientId: Patient),
        [
            new LigneRetournable(1, 20, "Amoxicilline", "A1", 2, 0, 400, [], 0, ProduitId: 2),
            new LigneRetournable(2, 90, "Sintrom", "S1", 1, 0, 100, [], 0, ProduitId: 9),
            new LigneRetournable(3, 30, "Sirop", "R1", 1, 0, 100, [], 0, ProduitId: 3)
        ],
        Restes:
        [
            new ResteLieRetour(5, 2, "Amoxicilline", RegleResteOrdonnance.Delivre, 3, 3, 2, remisDeLaVente),
            new ResteLieRetour(6, 9, "Sintrom", RegleResteOrdonnance.Clos, 2, 1, 1, 0)
        ]);

    private static (EnregistrerRetourClient Cas, RetoursEnMemoire Stock) Monter(VenteRetournable v)
    {
        var stock = new RetoursEnMemoire(v);
        var droits = new DroitsParEmploye(new() { [8] = ["caisse.vendre", "caisse.retour_especes"] });
        return (new EnregistrerRetourClient(stock, new SessionsEnMemoire(), droits,
            new VerificationCodeComptoir(new CodesEnMemoire(), new VerificateurFactice(), new HorlogeFixe(Jour), new JournalEspion())), stock);
    }

    private static IReadOnlyDictionary<string, object?> Detail(RetourAEcrire r, string action) =>
        r.Journaux!.Single(j => j.Action == action).Details(new ContexteJournal(r.VenteId, r.Numero));

    [Fact]
    public async Task Cochee_par_defaut_les_boites_rendues_sont_remises_dans_le_reste_rouvert_et_journalisees()
    {
        var (cas, stock) = Monter(VenteLiee());
        var r = await cas.ExecuterAsync(30, "Erreur", [new(1, 1, "stock", null)], 8, "Caisse 1", null, null);
        var m = Assert.Single(stock.Ecrit!.RemisesReste!);
        Assert.Equal((5L, 1), (m.ResteId, m.Quantite));
        var d = Detail(stock.Ecrit, EnregistrerRetourClient.ActionResteRemis);
        Assert.Equal((1, 1, "delivre", "ouvert"), ((int)d["rendu"]!, (int)d["remis"]!, (string)d["statut_avant"]!, (string)d["statut_apres"]!));
        Assert.Equal(true, Detail(stock.Ecrit, "retour_client")["remettre_reste"]);
        Assert.Contains(r.MessagesRestes!, x => x.Contains("1 boîte(s) remise(s)"));
    }

    [Fact]
    public async Task Decochee_rien_n_est_remis_mais_le_choix_est_journalise()
    {
        var (cas, stock) = Monter(VenteLiee());
        await cas.ExecuterAsync(30, "Erreur", [new(1, 2, "stock", null)], 8, "Caisse 1", null, null, remettreReste: false);
        Assert.Empty(stock.Ecrit!.RemisesReste!);
        Assert.Equal(0, (int)Detail(stock.Ecrit, EnregistrerRetourClient.ActionResteNonRemis)["remis"]!);
        Assert.Equal(false, Detail(stock.Ecrit, "retour_client")["remettre_reste"]);
    }

    [Fact]
    public async Task Jamais_plus_que_ce_que_la_vente_a_delivre_sur_le_reste()
    {
        // La vente a délivré 2 boîtes du reste, dont 1 déjà remise par un retour précédent : 1 seule peut encore l'être
        var (cas, stock) = Monter(VenteLiee(remisDeLaVente: 1));
        await cas.ExecuterAsync(30, "Erreur", [new(1, 2, "stock", null)], 8, "Caisse 1", null, null);
        Assert.Equal(1, Assert.Single(stock.Ecrit!.RemisesReste!).Quantite);
    }

    [Fact]
    public async Task Reste_clos_avec_motif_rien_n_est_remis_et_le_message_le_dit()
    {
        var (cas, stock) = Monter(VenteLiee());
        var r = await cas.ExecuterAsync(30, "Erreur", [new(2, 1, "stock", null), new(3, 1, "stock", null)], 8, "Caisse 1", null, null);
        Assert.Empty(stock.Ecrit!.RemisesReste!);
        Assert.Contains(r.MessagesRestes!, x => x.Contains("clos avec motif"));
        Assert.Equal(true, Detail(stock.Ecrit, EnregistrerRetourClient.ActionResteRemis)["clos"]);
        // Le sirop n'est lié à aucun reste : aucune entrée de journal de reste pour lui
        Assert.Single(stock.Ecrit.Journaux!, j => j.Action == EnregistrerRetourClient.ActionResteRemis);
    }

    [Fact]
    public async Task Vente_sans_reste_aucune_case_ni_journal_de_reste()
    {
        var v = VenteLiee() with { Restes = [] };
        var (cas, stock) = Monter(v);
        await cas.ExecuterAsync(30, "Erreur", [new(1, 1, "stock", null)], 8, "Caisse 1", null, null);
        Assert.Empty(stock.Ecrit!.RemisesReste!);
        Assert.Null(Detail(stock.Ecrit, "retour_client")["remettre_reste"]);
        Assert.DoesNotContain(stock.Ecrit.Journaux!, j => j.Action.StartsWith("reste_ordonnance"));
    }
}
