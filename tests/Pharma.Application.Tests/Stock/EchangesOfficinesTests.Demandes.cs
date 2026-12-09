using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Referentiels;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Referentiels;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests.Stock;

/// <summary>
/// Honorer l'ordonnance avec un confrère (script 223, décisions du titulaire du 2026-12-09, O1 à O3, « ok 1 2 3 ») : motif « Demandé à un
/// confrère » à la Caisse, demande de 24 heures, arrivée par échange reçu ou par achat selon le réglage du titulaire, annulation, relance.
/// </summary>
public partial class EchangesOfficinesTests
{
    private sealed class DemandesFausses : IDemandesConfrere
    {
        public Dictionary<long, DemandeConfrere> Demandes { get; } = [];
        public JournalDansTransaction? Journal { get; private set; }
        public (long Id, long Confrere)? Relance { get; private set; }

        public Task<IReadOnlyList<ConfrereProposable>> ConfreresAsync(CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ConfrereProposable>>([new(10, "Pharmacie du Centre", "16", "Alger", null)]);
        public Task<Page<DemandeConfrere>> PageAsync(FiltreDemandesConfrere filtre, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<DemandeConfrere>(Demandes.Values.ToList(), Demandes.Count, 1, page.Taille));
        public Task<DemandeConfrere?> LireAsync(long id, CancellationToken ct = default) => Task.FromResult(Demandes.GetValueOrDefault(id));
        public Task<int> ExpireesAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task<int> ServiesAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task AnnulerAsync(long id, string raison, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        {
            Demandes[id] = Demandes[id] with { Statut = RegleDemandesConfrere.Annulee, RaisonAnnulation = raison };
            Journal = journal;
            return Task.CompletedTask;
        }
        public Task<(long Id, string Numero)> RelancerAsync(long id, long confrereId, long utilisateurId,
            Func<(long Id, string Numero), JournalDansTransaction> journal, CancellationToken ct = default)
        {
            Relance = (id, confrereId);
            Journal = journal((99, "DEM-2026-00099"));
            return Task.FromResult((99L, "DEM-2026-00099"));
        }
        public Task<long> FournisseurDuConfrereAsync(long confrereId, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<bool> RattacherReceptionAsync(long id, long receptionId, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default) =>
            throw new NotSupportedException();
        /// <summary>Stock lu : le premier appel rend Avant, les suivants Apres (entrée faite entre les deux).</summary>
        public Dictionary<long, int> Avant { get; } = [];
        public Dictionary<long, int> Apres { get; } = [];
        private int lectures;
        public Task<IReadOnlyDictionary<long, int>> StockAsync(IReadOnlyCollection<long> produits, CancellationToken ct = default)
        {
            var source = lectures++ == 0 ? Avant : Apres;
            return Task.FromResult<IReadOnlyDictionary<long, int>>(produits.ToDictionary(p => p, p => source.GetValueOrDefault(p)));
        }
    }

    private static DemandeConfrere Demande(long id = 5, string statut = "ouverte", long confrere = 10, long produit = 1, DateTime? expire = null) =>
        new(id, $"DEM-2026-0000{id}", new DateTime(2026, 12, 9, 8, 0, 0, DateTimeKind.Utc), 40, "Patient essai", confrere, "Pharmacie du Centre", null, true,
            statut, expire ?? new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc), null, null, null, null, "Employé", [new(produit, "Doliprane 1 g", 2)]);

    private static (GererDemandesConfrere Cas, DemandesFausses Demandes, Faux Base, Signaux Signaux) CreerDemandes()
    {
        var (b, d, s) = (new Faux(), new DemandesFausses(), new Signaux());
        return (new GererDemandesConfrere(d, b, new Droits(), new Horloge(), null, s), d, b, s);
    }

    // ---------------------------------------------------------------- Règles seules

    [Theory]
    [InlineData("choix", "echange", true)]
    [InlineData("choix", "achat", true)]
    [InlineData("echange", "echange", true)]
    [InlineData("echange", "achat", false)]
    [InlineData("achat", "achat", true)]
    [InlineData("achat", "echange", false)]
    public void Arrivee_permise_selon_le_reglage_du_titulaire(string reglage, string arrivee, bool permise) =>
        Assert.Equal(permise, RegleDemandesConfrere.Permise(arrivee, reglage));

    [Fact]
    public void Demande_valable_24_heures_puis_expiree()
    {
        var d = Demande(expire: new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc));
        Assert.Equal(TimeSpan.FromHours(24), RegleDemandesConfrere.Validite);
        Assert.False(d.Expiree(new DateTime(2026, 12, 10, 7, 59, 0, DateTimeKind.Utc)));
        Assert.True(d.Expiree(new DateTime(2026, 12, 10, 8, 0, 0, DateTimeKind.Utc)));
        Assert.False((d with { Statut = "recue" }).Expiree(new DateTime(2026, 12, 11, 0, 0, 0, DateTimeKind.Utc)));
    }

    [Fact]
    public void Arrivee_refusee_pour_une_demande_close_permise_pour_une_expiree()
    {
        Assert.Throws<RegleMetierException>(() => RegleDemandesConfrere.ExigerArrivee(Demande(statut: "recue"), "echange", "choix"));
        Assert.Throws<RegleMetierException>(() => RegleDemandesConfrere.ExigerArrivee(Demande(statut: "annulee"), "echange", "choix"));
        RegleDemandesConfrere.ExigerArrivee(Demande(expire: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc)), "echange", "choix");
        Assert.Equal("arrivee", Assert.Throws<RegleMetierException>(() => RegleDemandesConfrere.ExigerArrivee(Demande(), "echange", "achat")).Champ);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("  ")]
    [InlineData("ab")]
    public void Annulation_sans_raison_refusee(string? raison) =>
        Assert.Equal("raison", Assert.Throws<RegleMetierException>(() => RegleDemandesConfrere.Raison(raison)).Champ);

    [Fact]
    public void Etat_de_filtre_inconnu_refuse()
    {
        Assert.Equal("expirees", RegleDemandesConfrere.Etat(" Expirees "));
        Assert.Null(RegleDemandesConfrere.Etat(null));
        Assert.Throws<RegleMetierException>(() => RegleDemandesConfrere.Etat("perdues"));
    }

    // ---------------------------------------------------------------- Caisse : motif « Demandé à un confrère »

    private static (GererVentesEnAttente Cas, AttenteEnMemoire Paniers, Faux Base) Caisse()
    {
        var motifs = new MotifsEnMemoire();
        motifs.Motifs.Add(new MotifReglable(50, "attente", "demande_confrere", "Demandé à un confrère", true, false, 15));
        motifs.Motifs.Add(new MotifReglable(60, "demande_malgre_stock", "produit_introuvable", "Produit introuvable en rayon (stock à vérifier)", true, false, 10));
        motifs.Motifs.Add(new MotifReglable(61, "demande_malgre_stock", "autre", "Autre (préciser)", true, true, 999));
        var (paniers, b) = (new AttenteEnMemoire(), new Faux());
        return (new GererVentesEnAttente(paniers, motifs: new MotifsActifs(motifs), echanges: b), paniers, b);
    }

    [Fact]
    public async Task Mise_en_attente_demande_au_confrere_avec_confrere_et_patient()
    {
        var (cas, paniers, _) = Caisse();
        var id = await cas.MettreEnAttenteAsync("Caisse 1", 5, "Patient essai", 1, 0, "{}", default, "demande_confrere", null,
            [new ProduitDu(1, "Doliprane 1 g", 2)], demande: new DemandeAConfrere(10, false));
        var m = paniers.Motifs[id]!;
        Assert.Equal(("demande_confrere", 10L, false, 1), (m.Code, m.Demande!.ConfrereId, m.Demande.PatientAttend, m.ProduitsDus!.Count));
    }

    [Fact]
    public async Task Demande_au_confrere_refusee_sans_confrere_ou_sans_produit_ou_confrere_desactive()
    {
        var (cas, paniers, _) = Caisse();
        Task Mettre(DemandeAConfrere? d, IReadOnlyList<ProduitDu>? dus) =>
            cas.MettreEnAttenteAsync("Caisse 1", 5, "P", 1, 0, "{}", default, "demande_confrere", null, dus, demande: d);
        Assert.Equal("confrere", (await Assert.ThrowsAsync<RegleMetierException>(() => Mettre(null, [new ProduitDu(1, "Doliprane 1 g", 2)]))).Champ);
        Assert.Equal("produits_dus", (await Assert.ThrowsAsync<RegleMetierException>(() => Mettre(new(10, true), null))).Champ);
        Assert.Equal("confrere", (await Assert.ThrowsAsync<RegleMetierException>(() => Mettre(new(11, true), [new ProduitDu(1, "Doliprane 1 g", 2)]))).Champ);
        Assert.Equal("confrere", (await Assert.ThrowsAsync<RegleMetierException>(() => Mettre(new(404, true), [new ProduitDu(1, "Doliprane 1 g", 2)]))).Champ);
        Assert.Empty(paniers.Paniers);
    }

    [Fact]
    public async Task Psychotrope_demande_au_confrere_selon_le_reglage_du_titulaire()
    {
        var (cas, paniers, b) = Caisse();
        Task<long> Mettre() => cas.MettreEnAttenteAsync("Caisse 1", 5, "P", 1, 0, "{}", default, "demande_confrere", null,
            [new ProduitDu(2, "Rivotril 2 mg", 1)], demande: new DemandeAConfrere(10, true));
        Assert.Equal("produits_dus", (await Assert.ThrowsAsync<RegleMetierException>(Mettre)).Champ);
        b.Parametres = b.Parametres with { PsychotropesAutorises = true };
        Assert.True(await Mettre() > 0);
        Assert.Single(paniers.Paniers);
    }

    [Fact]
    public async Task Produit_en_stock_vendable_demande_au_confrere_exige_une_raison_journalisee()
    {
        var (cas, paniers, b) = Caisse();
        b.Produits[1] = b.Produits[1] with { StockVendable = 4 };
        Task<long> Mettre(string? code, string? texte = null) => cas.MettreEnAttenteAsync("Caisse 1", 5, "P", 1, 0, "{}", default, "demande_confrere", null,
            [new ProduitDu(1, "Doliprane 1 g", 2)], demande: new DemandeAConfrere(10, true, code, texte));
        var sans = await Assert.ThrowsAsync<RegleMetierException>(() => Mettre(null));
        Assert.Equal("raison_stock", sans.Champ);
        Assert.Contains("Doliprane 1 g : 4 boîte(s)", sans.Message);
        Assert.Equal("raison_stock", (await Assert.ThrowsAsync<RegleMetierException>(() => Mettre("inconnue"))).Champ);
        Assert.Equal("raison_stock_texte", (await Assert.ThrowsAsync<RegleMetierException>(() => Mettre("autre", " "))).Champ);
        Assert.Empty(paniers.Paniers);
        var id = await Mettre("produit_introuvable");
        var d = paniers.Motifs[id]!.Demande!;
        Assert.Equal(("Produit introuvable en rayon (stock à vérifier)", "Doliprane 1 g : 4 boîte(s)"), (d.RaisonMalgreStock, d.StockVu));
        Assert.Equal("Autre : patient habituel", paniers.Motifs[await Mettre("autre", "patient habituel")]!.Demande!.RaisonMalgreStock);
    }

    [Fact]
    public async Task Produit_sans_stock_vendable_demande_sans_raison()
    {
        var (cas, paniers, _) = Caisse();
        var id = await cas.MettreEnAttenteAsync("Caisse 1", 5, "P", 1, 0, "{}", default, "demande_confrere", null,
            [new ProduitDu(1, "Doliprane 1 g", 2)], demande: new DemandeAConfrere(10, true, "produit_introuvable"));
        Assert.Null(paniers.Motifs[id]!.Demande!.RaisonMalgreStock);
    }

    // ---------------------------------------------------------------- Arrivée par échange reçu

    [Fact]
    public async Task Echange_recu_pour_une_demande_la_transmet_a_l_ecriture()
    {
        var (cas, b, _) = Creer();
        var demandes = new DemandesFausses();
        demandes.Demandes[5] = Demande();
        var avecDemandes = new EnregistrerEchange(b, new Droits(), new Horloge(), null, demandes);
        await avecDemandes.ExecuterAsync(new SaisieEchange(10, "recu", "public", null, [Recue(1, "l9", Aujourdhui.AddDays(300))], 5), Assistant);
        Assert.Equal(5, b.Ecrit!.DemandeId);
        _ = cas;
    }

    [Fact]
    public async Task Echange_pour_une_demande_refuse_si_don_autre_confrere_ou_reglage_achat()
    {
        var (_, b, _) = Creer();
        var demandes = new DemandesFausses();
        demandes.Demandes[5] = Demande();
        var cas = new EnregistrerEchange(b, new Droits(), new Horloge(), null, demandes);
        Task Recevoir(long confrere = 10, string sens = "recu") => cas.ExecuterAsync(new SaisieEchange(confrere, sens, "public", null,
            sens == "recu" ? [Recue(1, "l9", Aujourdhui.AddDays(300))] : [Lot(100, 1)], 5), Assistant);
        Assert.Equal("sens", (await Assert.ThrowsAsync<RegleMetierException>(() => Recevoir(sens: "donne"))).Champ);
        b.Confreres[12] = b.Confreres[10] with { Id = 12, Nom = "Autre pharmacie" };
        Assert.Equal("confrere", (await Assert.ThrowsAsync<RegleMetierException>(() => Recevoir(confrere: 12))).Champ);
        b.Parametres = b.Parametres with { EntreeDemande = "achat" };
        Assert.Equal("arrivee", (await Assert.ThrowsAsync<RegleMetierException>(() => Recevoir())).Champ);
        demandes.Demandes[5] = Demande(statut: "recue");
        b.Parametres = b.Parametres with { EntreeDemande = "choix" };
        await Assert.ThrowsAsync<RegleMetierException>(() => Recevoir());
        Assert.Null(b.Ecrit);
    }

    // ---------------------------------------------------------------- Suivi : annulation, relance, achat

    [Fact]
    public async Task Annulation_journalisee_et_signalee_aux_caisses()
    {
        var (cas, demandes, _, signaux) = CreerDemandes();
        demandes.Demandes[5] = Demande();
        await cas.AnnulerAsync(5, " Patient parti ", Assistant);
        Assert.Equal(("annulee", "Patient parti"), (demandes.Demandes[5].Statut, demandes.Demandes[5].RaisonAnnulation));
        Assert.Equal("demande_confrere_annulee", demandes.Journal!.Action);
        Assert.Contains(SortesSignal.Attentes, signaux.Recus);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.AnnulerAsync(5, "encore", Assistant));
    }

    [Fact]
    public async Task Vendeur_sans_le_droit_ne_suit_pas_les_demandes()
    {
        var (cas, demandes, _, _) = CreerDemandes();
        demandes.Demandes[5] = Demande();
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.AnnulerAsync(5, "raison", Vendeur));
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.RelancerAsync(5, 10, Vendeur));
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.AcheterAsync(5, new SaisieAchatDemande("B1", []), Vendeur));
    }

    [Fact]
    public async Task Relance_chez_un_confrere_actif_seulement()
    {
        var (cas, demandes, _, _) = CreerDemandes();
        demandes.Demandes[5] = Demande(expire: new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc));
        Assert.Equal("confrere", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.RelancerAsync(5, 11, Assistant))).Champ);
        Assert.Equal("DEM-2026-00099", await cas.RelancerAsync(5, 10, Assistant));
        Assert.Equal((5L, 10L), demandes.Relance);
        Assert.Equal("demande_confrere_relancee", demandes.Journal!.Action);
        demandes.Demandes[6] = Demande(6) with { PanierAttenteId = null };
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.RelancerAsync(6, 10, Assistant));
        demandes.Demandes[7] = Demande(7, statut: "annulee");
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.RelancerAsync(7, 10, Assistant));
    }

    [Fact]
    public async Task Achat_refuse_reglage_piece_produit_non_demande_lot_et_psychotrope()
    {
        var (cas, demandes, b, _) = CreerDemandes();
        demandes.Demandes[5] = Demande();
        var bonne = new LigneAchatDemande(1, "L1", Aujourdhui.AddDays(300), 2, 118m);
        Task Acheter(string? piece, params LigneAchatDemande[] l) => cas.AcheterAsync(5, new SaisieAchatDemande(piece, l), Assistant);

        b.Parametres = b.Parametres with { EntreeDemande = "echange" };
        Assert.Equal("arrivee", (await Assert.ThrowsAsync<RegleMetierException>(() => Acheter("B1", bonne))).Champ);
        b.Parametres = b.Parametres with { EntreeDemande = "achat" };
        Assert.Equal("numero_piece", (await Assert.ThrowsAsync<RegleMetierException>(() => Acheter(" ", bonne))).Champ);
        Assert.Equal("lignes", (await Assert.ThrowsAsync<RegleMetierException>(() => Acheter("B1"))).Champ);
        Assert.Equal("produit", (await Assert.ThrowsAsync<RegleMetierException>(() => Acheter("B1", bonne with { ProduitId = 4 }))).Champ);
        Assert.Equal("numero_lot", (await Assert.ThrowsAsync<RegleMetierException>(() => Acheter("B1", bonne with { NumeroLot = null }))).Champ);
        Assert.Equal("peremption", (await Assert.ThrowsAsync<RegleMetierException>(() => Acheter("B1", bonne with { DatePeremption = Aujourdhui }))).Champ);
        Assert.Equal("prix", (await Assert.ThrowsAsync<RegleMetierException>(() => Acheter("B1", bonne with { PrixAchatHt = -1 }))).Champ);
        demandes.Demandes[5] = Demande(produit: 2);
        Assert.Equal("produit", (await Assert.ThrowsAsync<RegleMetierException>(() => Acheter("B1", bonne with { ProduitId = 2 }))).Champ);
        // Tout est valable : sans réception branchée, l'achat s'arrête avant la base (succès vérifié par l'essai réel)
        demandes.Demandes[5] = Demande();
        Assert.Equal("Réception indisponible.", (await Assert.ThrowsAsync<RegleMetierException>(() => Acheter("B1", bonne))).Message);
    }

    // ---------------------------------------------------------------- Réglage du titulaire

    [Fact]
    public async Task Reglage_de_l_arrivee_par_le_titulaire_journalise()
    {
        var b = new Faux();
        var cas = new ReglerEchanges(b, new Droits());
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.EnregistrerAsync(new ParametresEchange(false, "achat", "poste"), Titulaire));
        await cas.EnregistrerAsync(new ParametresEchange(false, "achat", "achat"), Titulaire);
        Assert.Equal("achat", b.Parametres.EntreeDemande);
        Assert.Equal("choix", b.Journal!.Details["entree_demande_avant"]);
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.EnregistrerAsync(new ParametresEchange(false, "achat", "echange"), Assistant));
    }
    // ---------------------------------------------------------------- Règlement en espèces : tiroir ou coffre (décision du 2026-12-09)

    private static (EnregistrerEchange Cas, Faux Base, SessionsEnMemoire Caisses) Especes()
    {
        var (b, caisses) = (new Faux(), new SessionsEnMemoire { Especes = 1000 });
        return (new EnregistrerEchange(b, new Droits(), new Horloge(), null, null, caisses), b, caisses);
    }

    [Fact]
    public async Task Especes_sans_source_refusees_autres_modes_sans_source()
    {
        var (cas, b, _) = Especes();
        Assert.Equal("source", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ReglerAsync(new(10, "verse", "especes", 100, null, null), Assistant,
            default, "Caisse 1"))).Champ);
        await cas.ReglerAsync(new(10, "verse", "virement", 100, null, null, "tiroir", 50), Assistant, default, "Caisse 1");
        Assert.Equal((null, 0m, null), (b.Reglement!.Source, b.Reglement.PartTiroir, b.ReglementEcrit!.SessionId));
    }

    [Fact]
    public async Task Especes_par_le_tiroir_de_la_caisse_ouverte_du_poste()
    {
        var (cas, b, caisses) = Especes();
        await cas.ReglerAsync(new(10, "verse", "especes", 6000, null, null, " Tiroir "), Assistant, default, "Caisse 1");
        Assert.Equal(("tiroir", 1L, "Caisse 1"), (b.Reglement!.Source, b.ReglementEcrit!.SessionId, b.ReglementEcrit.Poste));
        Assert.Equal((Permissions.StockEchanger, "tiroir"), (b.Journal!.PermissionCode, b.Journal.Details["source"]));
        // Versement : pas plus que le contenu présumé du tiroir (fond 5 000 + espèces 1 000)
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ReglerAsync(new(10, "verse", "especes", 6000.01m, null, null, "tiroir"), Assistant,
            default, "Caisse 1"));
        // Argent reçu : aucune limite de contenu
        await cas.ReglerAsync(new(10, "recu", "especes", 90000, null, null, "tiroir"), Assistant, default, "Caisse 1");
        // Poste sans caisse ouverte : refus, le coffre reste possible pour le titulaire
        caisses.Ouverte = null;
        Assert.Equal("source", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ReglerAsync(new(10, "recu", "especes", 10, null, null, "tiroir"),
            Assistant, default, "Caisse 1"))).Champ);
    }

    [Fact]
    public async Task Especes_par_le_coffre_avec_le_droit_de_tresorerie_et_complement_du_tiroir()
    {
        var (cas, b, caisses) = Especes();
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ReglerAsync(new(10, "verse", "especes", 100, null, null, "coffre"), Assistant));
        caisses.Ouverte = null;
        await cas.ReglerAsync(new(10, "verse", "especes", 100, null, null, "coffre"), Titulaire);
        Assert.Equal(("coffre", (long?)null, Permissions.TresorerieGerer), (b.Reglement!.Source, b.ReglementEcrit!.SessionId, b.Journal!.PermissionCode));
        // Complément du tiroir : caisse ouverte du poste exigée, au plus son contenu, jamais pour un argent reçu ni au-delà du montant
        Assert.Equal("tiroir", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ReglerAsync(new(10, "verse", "especes", 100, null, null, "coffre", 40),
            Titulaire, default, "Caisse 1"))).Champ);
        caisses.Ouverte = new() { Id = 3, UtilisateurId = 1, FondCaisse = 0, Poste = "Caisse 1", OuvertePar = "Titulaire" };
        caisses.Especes = 30;
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ReglerAsync(new(10, "verse", "especes", 100, null, null, "coffre", 40), Titulaire, default,
            "Caisse 1"));
        await cas.ReglerAsync(new(10, "verse", "especes", 100, null, null, "coffre", 30), Titulaire, default, "Caisse 1");
        Assert.Equal((30m, 3L), (b.Reglement!.PartTiroir, b.ReglementEcrit!.SessionId!.Value));
        Assert.Equal("tiroir", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ReglerAsync(new(10, "recu", "especes", 100, null, null, "coffre", 10),
            Titulaire, default, "Caisse 1"))).Champ);
        Assert.Equal("tiroir", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ReglerAsync(new(10, "verse", "especes", 100, null, null, "tiroir", 10),
            Titulaire, default, "Caisse 1"))).Champ);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ReglerAsync(new(10, "verse", "especes", 100, null, null, "coffre", 101), Titulaire, default,
            "Caisse 1"));
    }

    private static ReglementEchange Regle(long id, string? source, bool ouverte = true, long? annule = null, bool annuleDeja = false) =>
        new(id, DateTime.UtcNow, 10, "Pharmacie du Centre", "verse", source is null ? "cheque" : "especes", 100, null, "E", source, 0,
            source == "tiroir" ? 1 : null, ouverte, annule, annule is null ? null : "motif", annuleDeja);

    [Fact]
    public async Task Annulation_tracee_une_fois_motif_obligatoire()
    {
        var (cas, b, _) = Especes();
        b.Reglements[1] = Regle(1, "tiroir");
        Assert.Equal("motif", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.AnnulerReglementAsync(1, " ab ", Assistant))).Champ);
        Assert.Equal(8, await cas.AnnulerReglementAsync(1, " Erreur de montant ", Assistant));
        Assert.Equal((1L, "Erreur de montant"), (b.Annulation!.Value.Original.Id, b.Annulation.Value.Motif));
        Assert.Equal(("echange_reglement_annule", Permissions.StockEchanger), (b.Journal!.Action, b.Journal.PermissionCode));
        b.Reglements[2] = Regle(2, null, annuleDeja: true);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.AnnulerReglementAsync(2, "encore", Assistant));
        b.Reglements[3] = Regle(3, null, annule: 1);
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.AnnulerReglementAsync(3, "encore", Assistant));
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.AnnulerReglementAsync(1, "motif", Vendeur));
    }

    [Fact]
    public async Task Annulation_tiroir_caisse_close_refusee_coffre_avec_le_droit()
    {
        var (cas, b, _) = Especes();
        b.Reglements[1] = Regle(1, "tiroir", ouverte: false);
        Assert.Contains("clôturée", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.AnnulerReglementAsync(1, "Erreur", Assistant))).Message);
        b.Reglements[2] = Regle(2, "coffre");
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.AnnulerReglementAsync(2, "Erreur", Assistant));
        await cas.AnnulerReglementAsync(2, "Erreur", Titulaire);
        Assert.Equal(Permissions.TresorerieGerer, b.Journal!.PermissionCode);
    }
}
