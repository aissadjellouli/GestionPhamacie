using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests.Stock;

/// <summary>
/// H2-4 (« go all H2 » du 2026-12-11, scripts 236 et central 124) : relève des règlements et échanges avec les officines légères
/// (annonces, décisions, file et curseur) et contestation au poste (droit stock.echanger, raison, mouvement contestable).
/// </summary>
public partial class EchangesOfficinesTests
{
    private static readonly Guid Legere = Guid.Parse("11111111-2222-3333-4444-555555555555");

    private sealed class MouvementsFaux : IMouvementsLegeres
    {
        public bool Suivre = true;
        public List<ReglementLegereAAnnoncer> Reglements = [];
        public List<EchangeLegereAAnnoncer> Echanges = [];
        public List<DecisionLegereATransmettre> Decisions = [];
        public DateTime? Curseur;
        public readonly List<(string Nature, long Id, string Statut, Guid? Central)> Annonces = [];
        public readonly List<(long Id, string Statut)> DecisionsNotees = [];
        public (IReadOnlyList<MouvementLegereCentral> File, DateTime? Curseur)? Applique;
        public MouvementLegereLocal? Mouvement;
        public (long Id, string Raison, long Par)? Contestation;

        public Task<bool> ASuivreAsync(CancellationToken ct = default) => Task.FromResult(Suivre);
        public Task<IReadOnlyList<ReglementLegereAAnnoncer>> ReglementsAAnnoncerAsync(int limite, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ReglementLegereAAnnoncer>>(Reglements);
        public Task<IReadOnlyList<EchangeLegereAAnnoncer>> EchangesAAnnoncerAsync(int limite, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<EchangeLegereAAnnoncer>>(Echanges);
        public Task NoterAnnonceAsync(string nature, long localId, long confrereId, string statut, Guid? centralId, string sens, string? mode, decimal montant,
            string? reference, CancellationToken ct = default)
        {
            Annonces.Add((nature, localId, statut, centralId));
            return Task.CompletedTask;
        }
        public Task<IReadOnlyList<DecisionLegereATransmettre>> DecisionsAsync(int limite, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<DecisionLegereATransmettre>>(Decisions);
        public Task NoterDecisionAsync(long id, string statut, CancellationToken ct = default)
        {
            DecisionsNotees.Add((id, statut));
            return Task.CompletedTask;
        }
        public Task<DateTime?> CurseurAsync(CancellationToken ct = default) => Task.FromResult(Curseur);
        public Task<int> AppliquerAsync(IReadOnlyList<MouvementLegereCentral> mouvements, DateTime? curseur, CancellationToken ct = default)
        {
            Applique = (mouvements, curseur);
            return Task.FromResult(mouvements.Count);
        }
        public Task<Page<MouvementLegereLocal>> ListerAsync(bool aTraiter, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<MouvementLegereLocal>([], 0, page.Page, page.Taille));
        public Task<int> ATraiterAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task<MouvementLegereLocal?> LireAsync(long id, CancellationToken ct = default) => Task.FromResult(Mouvement);
        public Task ContesterAsync(long id, string raison, long utilisateurId, CancellationToken ct = default)
        {
            Contestation = (id, raison, utilisateurId);
            return Task.CompletedTask;
        }
    }

    private sealed class ClientLegeresFaux : IClientLegeresCentral
    {
        public string StatutAnnonce = "ok";
        public DateTime? DepuisDemande = DateTime.MinValue;
        public bool FileLue;
        public List<MouvementLegereCentral> File = [];
        public readonly List<(Guid Id, string Nature, string Decision, string? Raison)> Traites = [];

        public Task<(string Statut, Guid? Id)> AnnoncerReglementAsync(string adresse, ReglementLegereAAnnoncer r, CancellationToken ct = default) =>
            Task.FromResult<(string, Guid?)>((StatutAnnonce, StatutAnnonce == "ok" ? Guid.NewGuid() : null));
        public Task<(string Statut, Guid? Id)> AnnoncerEchangeAsync(string adresse, EchangeLegereAAnnoncer e, CancellationToken ct = default) =>
            Task.FromResult<(string, Guid?)>((StatutAnnonce, StatutAnnonce == "ok" ? Guid.NewGuid() : null));
        public Task<string> TraiterAsync(string adresse, Guid id, string nature, string decision, string? raison, long? reference, CancellationToken ct = default)
        {
            Traites.Add((id, nature, decision, raison));
            return Task.FromResult("ok");
        }
        public Task<IReadOnlyList<MouvementLegereCentral>> MouvementsAsync(string adresse, DateTime? depuisUtc, CancellationToken ct = default)
        {
            FileLue = true;
            DepuisDemande = depuisUtc;
            return Task.FromResult<IReadOnlyList<MouvementLegereCentral>>(File);
        }
    }

    private static MouvementLegereCentral Central(DateTime modifie) =>
        new("reglement", Guid.NewGuid(), Legere, "Pharmacie Légère", "verse", "cheque", 200m, null, "legere", "annonce", null, null, null, modifie, modifie);

    private static MouvementLegereLocal Local(bool contestable) =>
        new(5, "reglement", 10, "Pharmacie Légère", "legere", "verse", "cheque", 200m, null, null, "annonce", null, false, new DateTime(2026, 12, 9), true, contestable);

    [Fact]
    public async Task Releve_legere_sans_fiche_reliee_ne_contacte_pas_le_central()
    {
        var (depot, client) = (new MouvementsFaux { Suivre = false }, new ClientLegeresFaux());
        Assert.Equal(0, await new ReleverMouvementsLegeres(depot, client).ExecuterAsync("https://central"));
        Assert.False(client.FileLue);
    }

    [Fact]
    public async Task Releve_legere_annonce_les_reglements_et_echanges_et_transmet_les_contestations()
    {
        var depot = new MouvementsFaux
        {
            Reglements = [new(7, 10, Legere, "recu", "especes", 50m, null, null)],
            Echanges = [new(21, 10, Legere, "ECH-2026-00021", "donne", 540.5m, [new("SPASFON CPR B/30", "N-S", "LS1", "2031-05-31", 2, 120.25m)])],
            Decisions = [new(3, "echange", Guid.NewGuid(), "Prix trop haut")],
        };
        var client = new ClientLegeresFaux();
        Assert.Equal(3, await new ReleverMouvementsLegeres(depot, client).ExecuterAsync("https://central"));
        Assert.Equal([("reglement", 7L, "ok"), ("echange", 21L, "ok")], depot.Annonces.Select(a => (a.Nature, a.Id, a.Statut)));
        Assert.All(depot.Annonces, a => Assert.NotNull(a.Central));
        Assert.Equal(("echange", "contester", "Prix trop haut"), (client.Traites[0].Nature, client.Traites[0].Decision, client.Traites[0].Raison));
        Assert.Equal([(3L, "ok")], depot.DecisionsNotees);
    }

    [Fact]
    public async Task Releve_legere_note_le_refus_du_central_sans_id()
    {
        var depot = new MouvementsFaux { Reglements = [new(8, 10, Legere, "verse", "cheque", 30m, "CHQ 1", null)] };
        await new ReleverMouvementsLegeres(depot, new ClientLegeresFaux { StatutAnnonce = "relation" }).ExecuterAsync("https://central");
        Assert.Equal(("reglement", 8L, "relation", (Guid?)null), Assert.Single(depot.Annonces));
        Assert.Contains("retirée", RegleMouvementsLegeres.RaisonRefus("relation"));
    }

    [Fact]
    public async Task Releve_legere_file_avec_chevauchement_et_curseur_au_plus_recent()
    {
        var curseur = new DateTime(2026, 12, 9, 10, 0, 0, DateTimeKind.Utc);
        var depot = new MouvementsFaux { Curseur = curseur };
        var client = new ClientLegeresFaux { File = [Central(curseur.AddMinutes(5)), Central(curseur.AddMinutes(1))] };
        Assert.Equal(2, await new ReleverMouvementsLegeres(depot, client).ExecuterAsync("https://central"));
        Assert.Equal(curseur - ReleverMouvementsLegeres.Chevauchement, client.DepuisDemande);
        Assert.Equal(curseur.AddMinutes(5), depot.Applique!.Value.Curseur);

        // File relue sans nouveauté (chevauchement) : le curseur ne recule pas
        var depot2 = new MouvementsFaux { Curseur = curseur };
        await new ReleverMouvementsLegeres(depot2, new ClientLegeresFaux { File = [Central(curseur.AddSeconds(-1))] }).ExecuterAsync("https://central");
        Assert.Equal(curseur, depot2.Applique!.Value.Curseur);
    }

    [Fact]
    public async Task Contester_un_mouvement_legere_exige_le_droit_la_raison_et_un_mouvement_contestable()
    {
        var depot = new MouvementsFaux { Mouvement = Local(true) };
        var signaux = new Signaux();
        var cas = new GererMouvementsLegeres(depot, new Droits(), signaux);

        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ContesterAsync(5, "Montant faux", Vendeur));
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => cas.ContesterAsync(5, "x", Assistant));
        Assert.Contains("3 à 300", e.Message);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ContesterAsync(5, "<b>Montant</b>", Assistant));
        Assert.Null(depot.Contestation);

        await cas.ContesterAsync(5, "  Montant faux  ", Assistant);
        Assert.Equal((5L, "Montant faux", Assistant), depot.Contestation);
        Assert.Single(signaux.Recus);

        var fige = new MouvementsFaux { Mouvement = Local(false) };
        var f = await Assert.ThrowsAsync<RegleMetierException>(() => new GererMouvementsLegeres(fige, new Droits()).ContesterAsync(5, "Montant faux", Assistant));
        Assert.Contains("ne se conteste plus", f.Message);
        Assert.Null(fige.Contestation);
        await Assert.ThrowsAsync<RegleMetierException>(() => new GererMouvementsLegeres(new MouvementsFaux(), new Droits()).ContesterAsync(5, "Montant faux", Assistant));
    }
}
