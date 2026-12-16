using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Tresorerie;
using Pharma.Domain.Commun;

namespace Pharma.Application.Tests;

internal sealed class TresorerieEnMemoire : ITresorerie
{
    public List<CompteTresorerie> Comptes { get; } =
    [
        new(1, "coffre", "Coffre", null, null, false, true, 0, new DateOnly(2026, 11, 1), 10000),
        new(2, "banque", "Banque fictive", "Banque", null, true, true, 0, new DateOnly(2026, 11, 1), 50000)
    ];
    public List<CaisseAVerser> Caisses { get; } = [];
    public List<MouvementAEcrire> Mouvements { get; } = [];
    public List<MouvementTresorerie> Lus { get; } = [];
    public List<(long Session, decimal Montant, bool Pendant, bool Auto)> Versements { get; } = [];
    public (long De, long Vers, decimal Montant)? Transfert { get; private set; }

    public Task<IReadOnlyList<CompteTresorerie>> ComptesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CompteTresorerie>>(Comptes);
    public Task<IReadOnlyList<MouvementTresorerie>> MouvementsAsync(long c, DateOnly du, DateOnly au, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<MouvementTresorerie>>(Lus);
    public Task<AVerser> AVerserAsync(CancellationToken ct = default) => Task.FromResult(new AVerser(Cheques.Count, Caisses, []));
    public List<ChequeARemettre> Cheques { get; } = [];
    public FiltreCheques? FiltreChequesLu { get; private set; }
    public DemandePage? PageChequesLue { get; private set; }
    public IReadOnlyList<long>? SelectionLue { get; private set; }
    public Task<PageChequesARemettre> ChequesARemettreAsync(FiltreCheques filtre, DemandePage page, CancellationToken ct = default)
    {
        (FiltreChequesLu, PageChequesLue) = (filtre, page);
        return Task.FromResult(new PageChequesARemettre(PageEnMemoire.Paginer(Cheques, page), Cheques.Sum(c => c.Montant)));
    }
    public Task<IReadOnlyList<ChequeChoisi>> ChequesChoisisAsync(IReadOnlyList<long> paiements, CancellationToken ct = default)
    {
        SelectionLue = paiements;
        return Task.FromResult<IReadOnlyList<ChequeChoisi>>(Cheques.Where(c => paiements.Contains(c.PaiementId)).Select(c => new ChequeChoisi(c.PaiementId, c.Montant)).ToList());
    }
    public Task<long> EnregistrerCompteAsync(CompteAEcrire c, CancellationToken ct = default) => Task.FromResult(3L);
    public Task<long> AjouterMouvementAsync(MouvementAEcrire m, CancellationToken ct = default) { Mouvements.Add(m); return Task.FromResult(10L); }
    public Task<long> TransfererAsync(long de, long vers, DateOnly d, decimal m, string l, string? r, long u, CancellationToken ct = default)
    { Transfert = (de, vers, m); return Task.FromResult(11L); }
    public Task<long> RemettreChequesAsync(long c, DateOnly d, string? r, IReadOnlyList<long> p, long u, CancellationToken ct = default) => Task.FromResult(12L);
    public Task<long> VerserCaisseAsync(long s, long coffre, decimal m, DateOnly d, bool pendant, bool auto, long u, CancellationToken ct = default)
    { Versements.Add((s, m, pendant, auto)); return Task.FromResult(13L); }
    public Task<IReadOnlyList<(string Facture, decimal Montant)>> DettesSoldeesAsync(long mouvementId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<(string, decimal)>>([]);
}

public class TresorerieTests
{
    private static readonly HorlogeFixe Horloge = new(new DateOnly(2026, 11, 9));

    [Fact]
    public async Task Mouvements_pagines_et_filtres_par_employe_avec_totaux_de_tout_le_filtre()
    {
        var t = new TresorerieEnMemoire();
        var jour = new DateOnly(2026, 11, 5);
        for (var i = 0; i < 12; i++)
            t.Lus.Add(new MouvementTresorerie(jour, i % 3 == 0 ? "sortie" : "entree", 100, "versement_caisse", null, $"M{i}", null, i % 2 == 0 ? "Karim" : "Amina", "saisi"));
        t.Lus.Add(new MouvementTresorerie(jour, "entree", 50, "carte", null, "Cartes du jour", null, null, "calcule"));
        var cas = new ConsulterTresorerie(t, new DroitsFactices("tresorerie.gerer"));

        var tous = await cas.PageMouvementsAsync(1, jour, jour, null, new DemandePage(2, 5), 9);
        Assert.Equal(13, tous.Page.Total);
        Assert.Equal(["M5", "M6", "M7", "M8", "M9"], tous.Page.Lignes.Select(m => m.Libelle));
        Assert.Equal(["Amina", "Karim"], tous.Employes);   // employés de la période, triés ; un mouvement calculé n'a pas d'employé

        var karim = await cas.PageMouvementsAsync(1, jour, jour, "Karim", new DemandePage(2, 5), 9);
        Assert.Equal(6, karim.Page.Total);
        Assert.Single(karim.Page.Lignes);                  // 6e mouvement de Karim seul en page 2
        Assert.Equal(400, karim.TotalEntrees);             // totaux de tout le filtre, pas de la seule page
        Assert.Equal(200, karim.TotalSorties);
        Assert.Equal(["Amina", "Karim"], karim.Employes);  // la liste du filtre ne se réduit pas à l'employé choisi

        await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new ConsulterTresorerie(t, new DroitsFactices("caisse.vendre")).PageMouvementsAsync(1, jour, jour, null, new DemandePage(), 9));
    }

    [Fact]
    public async Task Cheques_a_remettre_page_filtree_par_le_depot_avec_le_droit_de_la_tresorerie()
    {
        var t = new TresorerieEnMemoire();
        for (var i = 1; i <= 5; i++) t.Cheques.Add(new ChequeARemettre(i, DateTime.UtcNow, 100 * i, "T-00000" + i, "Benali Ali", 7));
        var cas = new ConsulterTresorerie(t, new DroitsFactices("tresorerie.gerer"));
        var (du, au) = (new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 7));

        var r = await cas.PageChequesAsync("  benali ", du, au, new DemandePage(2, 2), 9);

        Assert.Equal(new FiltreCheques("benali", du, au), t.FiltreChequesLu);   // texte nettoyé, filtre transmis tel quel au dépôt
        Assert.Equal(new DemandePage(2, 2), t.PageChequesLue);
        Assert.Equal((5, 2, 1500m), (r.Page.Total, r.Page.Numero, r.Montant));
        Assert.Equal([3L, 4L], r.Page.Lignes.Select(c => c.PaiementId));

        await cas.PageChequesAsync("   ", null, null, new DemandePage(), 9);
        Assert.Equal(new FiltreCheques(null, null, null), t.FiltreChequesLu);
        Assert.Equal(5, (await cas.AVerserAsync(9)).ChequesEnAttente);

        await Assert.ThrowsAsync<RegleMetierException>(() => cas.PageChequesAsync(null, au, du, new DemandePage(), 9));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.PageChequesAsync(new string('a', ConsulterTresorerie.RechercheChequesMax + 1), null, null, new DemandePage(), 9));
        await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new ConsulterTresorerie(t, new DroitsFactices("caisse.vendre")).PageChequesAsync(null, null, null, new DemandePage(), 9));
    }

    [Fact]
    public async Task Selection_de_cheques_relue_sans_doublon_et_bornee()
    {
        var t = new TresorerieEnMemoire();
        t.Cheques.Add(new ChequeARemettre(1, DateTime.UtcNow, 100, "T-000001", null));
        t.Cheques.Add(new ChequeARemettre(2, DateTime.UtcNow, 250, "T-000002", null));
        var cas = new ConsulterTresorerie(t, new DroitsFactices("tresorerie.gerer"));

        // Le chèque 3 n'est plus à remettre (remis depuis un autre poste) : il ne revient pas
        var choisis = await cas.SelectionChequesAsync([2, 2, 3, 1], 9);
        Assert.Equal([2L, 3L, 1L], t.SelectionLue);
        Assert.Equal([new ChequeChoisi(1, 100), new ChequeChoisi(2, 250)], choisis);

        // Rien de coché : la base n'est pas lue
        var vide = new TresorerieEnMemoire();
        Assert.Empty(await new ConsulterTresorerie(vide, new DroitsFactices("tresorerie.gerer")).SelectionChequesAsync([], 9));
        Assert.Null(vide.SelectionLue);

        await Assert.ThrowsAsync<RegleMetierException>(() =>
            cas.SelectionChequesAsync(Enumerable.Range(1, ConsulterTresorerie.SelectionChequesMax + 1).Select(i => (long)i).ToList(), 9));
        await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new ConsulterTresorerie(t, new DroitsFactices("caisse.vendre")).SelectionChequesAsync([1], 9));
    }

    [Fact]
    public async Task Cloture_automatique_porte_le_compte_moins_le_fond_au_coffre()
    {
        var t = new TresorerieEnMemoire();
        t.Caisses.Add(new CaisseAVerser(4, "Caisse 1", DateTime.UtcNow, "Vendeur A", 23500, 18500));
        var sessions = new SessionsEnMemoire { Parametres = new(true, 5000, 500, 0, "automatique") };
        var verse = await new VerserCaisseAuCoffre(t, sessions, new DroitsFactices(), Horloge, new JournalEspion()).ApresClotureAutomatiqueAsync(4, 5);
        Assert.Equal(18500m, verse);
        Assert.Equal((4L, 18500m, false, true), t.Versements.Single());
    }

    private sealed class FondsPostes(Dictionary<string, decimal> parPoste) : IFondsCaisse
    {
        public Task<decimal?> FondPosteAsync(string poste, CancellationToken ct = default) =>
            Task.FromResult(parPoste.TryGetValue(poste, out var f) ? f : (decimal?)null);
        public Task<IReadOnlyList<FondPoste>> ListerAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<FondPoste>>([]);
        public Task ReglerAsync(string poste, decimal? fond, long utilisateurId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<long> OuvrirAsync(long utilisateurId, string poste, decimal fond, Pharma.Domain.Caisse.Comptage? comptage,
            Func<long, JournalDansTransaction> journal, CancellationToken ct = default) => Task.FromResult(0L);
        public Task<IReadOnlyList<Pharma.Domain.Caisse.LigneComptage>> ComptageOuvertureAsync(long sessionId, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<Pharma.Domain.Caisse.LigneComptage>>([]);
    }

    [Theory]
    [InlineData("Caisse 2", 20000, 17000)]   // fond du poste (3 000) laissé dans le tiroir
    [InlineData("Caisse 1", 20000, 15000)]   // poste sans fond réglé : fond général (5 000)
    [InlineData("Caisse 2", 2000, 0)]        // jamais négatif
    public async Task Cloture_automatique_laisse_le_fond_du_poste(string poste, decimal compte, decimal attendu)
    {
        // Script 260, décision du titulaire du 2026-12-16 : le tiroir garde le fond réglé pour le poste, sinon le fond général
        var t = new TresorerieEnMemoire();
        t.Caisses.Add(new CaisseAVerser(4, poste, DateTime.UtcNow, "Vendeur A", compte, 0));
        var sessions = new SessionsEnMemoire { Parametres = new(true, 5000, 500, 0, "automatique") };
        var verse = await new VerserCaisseAuCoffre(t, sessions, new DroitsFactices(), Horloge, new JournalEspion(),
            fonds: new FondsPostes(new() { ["Caisse 2"] = 3000 })).ApresClotureAutomatiqueAsync(4, 5);
        Assert.Equal(attendu, verse);
    }

    [Fact]
    public async Task Cloture_manuelle_ne_verse_rien()
    {
        var t = new TresorerieEnMemoire();
        t.Caisses.Add(new CaisseAVerser(4, "Caisse 1", DateTime.UtcNow, "Vendeur A", 23500, 18500));
        var verse = await new VerserCaisseAuCoffre(t, new SessionsEnMemoire(), new DroitsFactices(), Horloge, new JournalEspion()).ApresClotureAutomatiqueAsync(4, 5);
        Assert.Equal(0m, verse);
        Assert.Empty(t.Versements);
    }

    [Fact]
    public async Task Argent_porte_au_coffre_pendant_la_journee_au_plus_le_tiroir()
    {
        var t = new TresorerieEnMemoire();
        var cas = new VerserCaisseAuCoffre(t, new SessionsEnMemoire { Especes = 3000 }, new DroitsFactices("tresorerie.gerer"), Horloge, new JournalEspion());
        await cas.PendantJourneeAsync(6000, "Caisse 1", 5);
        Assert.Equal((1L, 6000m, true, false), t.Versements.Single());
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.PendantJourneeAsync(9000, "Caisse 1", 5));
        await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new VerserCaisseAuCoffre(t, new SessionsEnMemoire(), new DroitsFactices("caisse.vendre"), Horloge, new JournalEspion()).PendantJourneeAsync(100, "Caisse 1", 5));
    }

    [Fact]
    public async Task Depense_sortie_du_compte_et_solde_suffisant()
    {
        var t = new TresorerieEnMemoire();
        var cas = new SaisirMouvementTresorerie(t, new DroitsFactices("tresorerie.gerer"), Horloge, new JournalEspion());
        await cas.ExecuterAsync(1, null, "depense", 2500, "energie", "Facture électricité", null, null, null, null, 5);
        Assert.Equal(("sortie", "depense", "energie"), (t.Mouvements[0].Sens, t.Mouvements[0].Nature, t.Mouvements[0].Categorie));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, null, "depense", 12000, "loyer", "Loyer", null, null, null, null, 5));
    }

    [Fact]
    public async Task Versement_organisme_impute_aux_bordereaux_en_entier_ou_en_partie()
    {
        var t = new TresorerieEnMemoire();
        var b = new BordereauxEnMemoire();
        b.Ajouter(7, organisme: 1, statut: "depose", attendu: 48000);
        b.Ajouter(8, organisme: 1, statut: "paye_partiel", attendu: 10000, verse: 4000);
        b.Ajouter(9, organisme: 2, statut: "depose", attendu: 5000);
        var cas = new SaisirMouvementTresorerie(t, new DroitsFactices("tresorerie.gerer"), Horloge, new JournalEspion(), bordereaux: b);

        // Ancien appel (un bordereau, statut ignoré) : tout le versement sur ce bordereau
        await cas.ExecuterAsync(2, null, "versement_organisme", 48000, null, null, "VIR-1", 1, 7, null, 5);
        Assert.Equal([(7L, 48000m)], t.Mouvements[0].Bordereaux!);
        Assert.Equal(7L, t.Mouvements[0].BordereauId);

        // Un virement pour deux bordereaux, le second en partie ; l'écart reste à justifier
        await cas.ExecuterAsync(2, null, "versement_organisme", 20000, null, null, "VIR-2", 1, null, null, 5, null, [(7L, 15000m), (8L, 3000m)]);
        Assert.Equal([(7L, 15000m), (8L, 3000m)], t.Mouvements[1].Bordereaux!);
        Assert.Null(t.Mouvements[1].BordereauId);

        // Au-delà du reste, autre organisme, total supérieur au versement, ou factures et bordereaux ensemble : refusés
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(2, null, "versement_organisme", 9000, null, null, null, 1, null, null, 5, null, [(8L, 7000m)]));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(2, null, "versement_organisme", 5000, null, null, null, 1, null, null, 5, null, [(9L, 5000m)]));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(2, null, "versement_organisme", 1000, null, null, null, 1, null, null, 5, null, [(7L, 2000m)]));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(2, null, "versement_organisme", 1000, null, null, null, 1, null, null, 5, [3L], [(7L, 1000m)]));
    }

    [Fact]
    public async Task Transfert_limite_au_solde_du_compte_source()
    {
        var t = new TresorerieEnMemoire();
        var cas = new TransfererTresorerie(t, new DroitsFactices("tresorerie.gerer"), Horloge, new JournalEspion());
        await cas.ExecuterAsync(1, 2, null, 8000, "Dépôt", 5);
        Assert.Equal((1L, 2L, 8000m), t.Transfert);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(1, 2, null, 20000, null, 5));
    }
}
