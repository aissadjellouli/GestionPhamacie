using Pharma.Application.Achats;
using Pharma.Application.Commun;
using Pharma.Application.Psychotropes;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Tests;

/// <summary>
/// Registre des psychotropes conforme au décret exécutif 19-379 modifié par le 21-196 (script 250) : validité de l'ordonnance et quantité selon
/// le mois de présentation (art. 27), exemplaires blanc et jaune des produits « à risque avéré » (art. 26), éditions légales tracées (art. 32),
/// inventaire trimestriel et écarts justifiés (art. 35 et 36), service fait (art. 11), décharges (art. 29), bon séparé (art. 9), DSP (loi 23-05).
/// </summary>
public class RegistreLegalTests
{
    private static readonly DateOnly Aujourdhui = new(2026, 12, 13);

    // ---- Art. 27 ------------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("2026-09-13", true)]    // 3 mois pile : plus valable
    [InlineData("2026-09-14", false)]
    [InlineData("2026-12-13", false)]
    public void Ordonnance_valable_trois_mois(string prescription, bool expiree) =>
        Assert.Equal(expiree, RegleOrdonnancePsychotrope.Expiree(DateOnly.Parse(prescription), Aujourdhui));

    [Fact]
    public void Ordonnance_sans_date_traitee_comme_expiree()
    {
        Assert.True(RegleOrdonnancePsychotrope.Expiree(null, Aujourdhui));
        Assert.True(RegleOrdonnancePsychotrope.Expiree(default(DateOnly), Aujourdhui));
        Assert.Contains("art. 27", RegleOrdonnancePsychotrope.MessageExpiree(null));
    }

    [Theory]
    [InlineData("2026-11-20", 1, 3)]
    [InlineData("2026-10-20", 2, 2)]
    [InlineData("2026-09-20", 3, 1)]
    public void Quantite_selon_le_mois_de_presentation(string prescription, int mois, int delivrables)
    {
        var p = DateOnly.Parse(prescription);
        Assert.Equal(mois, RegleOrdonnancePsychotrope.MoisPresentation(p, Aujourdhui));
        Assert.Equal(delivrables, RegleOrdonnancePsychotrope.MoisDelivrables(p, Aujourdhui));
    }

    [Fact]
    public void Duree_au_dela_du_mois_de_presentation_alerte_avec_valideur()
    {
        // Présentée au 2e mois : 2 mois au plus (13/12/2026 → 13/02/2027 = 62 jours)
        var d = new DelivrancePsychotrope(1, 3, "A1", new DateOnly(2026, 10, 20), [new LignePsychotrope(7, 1)], 90);
        var alerte = RegleOrdonnancePsychotrope.AlerteQuantite(d, Aujourdhui);
        Assert.NotNull(alerte);
        Assert.Equal(RegleOrdonnancePsychotrope.CodeQuantiteMois, alerte!.Code);
        Assert.True(alerte.ExigeValideur);
        Assert.Contains("62 jours", alerte.Message);
        Assert.Null(RegleOrdonnancePsychotrope.AlerteQuantite(d with { DureeTraitementJours = 62 }, Aujourdhui));
    }

    [Fact]
    public void Trimestres_dus_depuis_les_rappels_sans_le_trimestre_en_cours() =>
        Assert.Equal([(2026, 2), (2026, 3)], RegleOrdonnancePsychotrope.TrimestresDus(new DateOnly(2026, 5, 10), Aujourdhui));

    // ---- Art. 26 : risque avéré à la caisse ---------------------------------------------------------------------------------------

    [Fact]
    public async Task Risque_avere_exige_les_exemplaires_blanc_et_jaune_a_l_encaissement()
    {
        var depot = new DepotAlertes();
        var controle = new ControleAlertesPsychotropes(depot, new HorlogeFixe(Aujourdhui), new RisqueFactice(7));
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => controle.ExigerAsync(5, Delivrance()));
        Assert.Equal(RegleOrdonnancePsychotrope.ChampExemplaires, e.Champ);
        depot.CodesForces.Add(RegleOrdonnancePsychotrope.CodeExemplaires);
        await controle.ExigerAsync(5, Delivrance());
    }

    [Fact]
    public async Task Sans_produit_a_risque_avere_aucune_attestation_demandee() =>
        await new ControleAlertesPsychotropes(new DepotAlertes(), new HorlogeFixe(Aujourdhui), new RisqueFactice()).ExigerAsync(5, Delivrance());

    [Fact]
    public async Task Controle_rappelle_le_sort_des_exemplaires_et_ajoute_l_alerte_de_l_article_27()
    {
        var controle = new ControlerDelivrancePsychotrope(new DepotAlertes(), new DroitsFactices(Permissions.PsychotropesDelivrer),
            risque: new RisqueFactice(7), horloge: new HorlogeFixe(Aujourdhui));
        var r = await controle.ExecuterAsync(5, Delivrance(prescription: new DateOnly(2026, 10, 20), duree: 90));
        Assert.Equal(["Tramadol 50"], r.RisqueAvere!);
        Assert.Contains("exemplaire blanc", r.RappelExemplaires);
        Assert.Contains(r.Alertes, a => a.Code == RegleOrdonnancePsychotrope.CodeQuantiteMois);
        Assert.Contains(r.Avis!, a => a.Contains("mois 2"));
    }

    [Fact]
    public async Task Attestation_gardee_comme_forcage_avec_son_code()
    {
        var depot = new DepotAlertes();
        var id = await new AttesterExemplairesPsychotrope(depot, new RisqueFactice(7), new DroitsFactices(Permissions.PsychotropesDelivrer))
            .ExecuterAsync(5, Delivrance(), "POSTE-1");
        Assert.NotNull(id);
        Assert.Equal([RegleOrdonnancePsychotrope.CodeExemplaires], depot.Forcages.Single().Codes);
        Assert.Equal("POSTE-1", depot.Forcages.Single().Poste);
    }

    [Fact]
    public async Task Attestation_refusee_sans_le_droit_de_delivrer() =>
        await Assert.ThrowsAsync<DroitRefuseException>(() =>
            new AttesterExemplairesPsychotrope(new DepotAlertes(), new RisqueFactice(7), new DroitsFactices()).ExecuterAsync(5, Delivrance(), null));

    // ---- Art. 32 : éditions -------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Impression_quotidienne_tracee_avec_empreinte_et_noms_abreges_hors_titulaire()
    {
        var depot = new RegistreLegalFactice();
        var docs = new DocumentsFactices();
        var (pdf, nom) = await new EditerRegistreLegal(depot, new PharmacieFactice(), docs, new DroitsFactices(Permissions.PsychotropesRegistre),
            new HorlogeFixe(Aujourdhui)).ExecuterAsync(5, "quotidienne", new DateOnly(2026, 12, 12), null, "POSTE-1");
        Assert.Equal("registre_quotidien_2026-12-12.pdf", nom);
        var edition = depot.Editions.Single();
        Assert.Equal(new DateOnly(2026, 12, 12), edition.Jour);
        Assert.Matches("^[0-9a-f]{64}$", edition.Empreinte);
        Assert.True(edition.NomsAbreges);
        Assert.Equal("B. K.", docs.Registre!.Sorties.Single().Malade);
        Assert.Equal("•••", docs.Registre.Sorties.Single().AdresseMalade);
        Assert.Equal("registre_edition_legale", depot.Journaux.Single().Action);
        Assert.NotEmpty(pdf);
    }

    [Fact]
    public async Task Titulaire_voit_les_noms_en_entier()
    {
        var docs = new DocumentsFactices();
        await new EditerRegistreLegal(new RegistreLegalFactice(), new PharmacieFactice(), docs,
            new DroitsFactices(Permissions.PsychotropesRegistre) { Titulaire = true }, new HorlogeFixe(Aujourdhui))
            .ExecuterAsync(5, "inspection", new DateOnly(2026, 12, 1), Aujourdhui, null);
        Assert.Equal("Benali Karim", docs.Registre!.Sorties.Single().Malade);
        Assert.False(docs.Registre.NomsMasques);
    }

    [Theory]
    [InlineData("quotidienne", "2026-12-14", null)]   // jour futur
    [InlineData("inconnue", "2026-12-01", null)]
    [InlineData("inspection", "2025-01-01", "2026-12-13")]   // plus d'un an
    public async Task Editions_refusees(string nature, string du, string? au) =>
        await Assert.ThrowsAsync<RegleMetierException>(() => new EditerRegistreLegal(new RegistreLegalFactice(), new PharmacieFactice(),
                new DocumentsFactices(), new DroitsFactices(Permissions.PsychotropesRegistre), new HorlogeFixe(Aujourdhui))
            .ExecuterAsync(5, nature, DateOnly.Parse(du), au is null ? null : DateOnly.Parse(au), null));

    [Fact]
    public async Task Edition_refusee_sans_le_droit_du_registre() =>
        await Assert.ThrowsAsync<DroitRefuseException>(() => new EditerRegistreLegal(new RegistreLegalFactice(), new PharmacieFactice(),
            new DocumentsFactices(), new DroitsFactices(), new HorlogeFixe(Aujourdhui)).ExecuterAsync(5, "quotidienne", null, null, null));

    [Fact]
    public async Task Ordonnancier_porte_sur_des_mois_entiers()
    {
        var depot = new RegistreLegalFactice();
        await new EditerRegistreLegal(depot, new PharmacieFactice(), new DocumentsFactices(), new DroitsFactices(Permissions.PsychotropesRegistre),
            new HorlogeFixe(Aujourdhui)).ExecuterAsync(5, "ordonnancier", new DateOnly(2026, 11, 17), new DateOnly(2026, 11, 20), null);
        Assert.Equal((new DateOnly(2026, 11, 1), new DateOnly(2026, 11, 30)), (depot.Editions.Single().Du!.Value, depot.Editions.Single().Au!.Value));
    }

    [Fact]
    public async Task Obligations_comptent_les_jours_non_imprimes_et_les_trimestres_non_deposes()
    {
        var depot = new RegistreLegalFactice { Parametres = new ParametresRegistreLegal(new DateOnly(2026, 5, 10), false) };
        depot.Deposes.Add((2026, 2));
        var o = await new ConsulterObligationsPsychotropes(depot, new DroitsFactices(Permissions.PsychotropesRegistre), new HorlogeFixe(Aujourdhui))
            .ExecuterAsync(5);
        Assert.Equal(["3e trimestre 2026"], o.TrimestresADeposer);
        Assert.Equal(new DateOnly(2026, 12, 12), depot.JoursDemandes!.Value.Au);   // le jour même n'est pas encore en retard
        Assert.True(o.IdentiteIncomplete);
    }

    // ---- Art. 35 et 36 ------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Edition_trimestrielle_refusee_tant_qu_un_ecart_n_est_pas_justifie()
    {
        var depot = new RegistreLegalFactice
        {
            Inventaire = new InventaireTrimestriel(2026, 3, new(2026, 7, 1), new(2026, 9, 30),
                [new LignePsychotropeInventorie("Tramadol 50", "L1", new(2027, 1, 1), 10, 9, -1, null)], null, 1)
        };
        var inv = new InventairePsychotropes(depot, new PharmacieFactice(), new DocumentsFactices(), new DroitsFactices(Permissions.PsychotropesRegistre),
            new HorlogeFixe(Aujourdhui));
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => inv.EditerAsync(5, 2026, 3, null));
        Assert.Contains("art. 36", e.Message);
        depot.Inventaire = depot.Inventaire with { Lignes = [depot.Inventaire.Lignes[0] with { Justification = "Casse constatée au rangement." }] };
        var (_, nom) = await inv.EditerAsync(5, 2026, 3, null);
        Assert.Equal("inventaire_psychotropes_2026_T3.pdf", nom);
    }

    [Fact]
    public async Task Justification_par_le_titulaire_seul_et_detaillee()
    {
        var depot = new RegistreLegalFactice();
        var employe = new InventairePsychotropes(depot, new PharmacieFactice(), new DocumentsFactices(), new DroitsFactices(Permissions.PsychotropesRegistre),
            new HorlogeFixe(Aujourdhui));
        await Assert.ThrowsAsync<DroitRefuseException>(() => employe.JustifierAsync(5, 1, "Casse constatée au rangement."));
        var titulaire = new InventairePsychotropes(depot, new PharmacieFactice(), new DocumentsFactices(), new DroitsFactices { Titulaire = true },
            new HorlogeFixe(Aujourdhui));
        await Assert.ThrowsAsync<RegleMetierException>(() => titulaire.JustifierAsync(5, 1, "court"));
        await titulaire.JustifierAsync(5, 1, "Casse constatée au rangement.");
        Assert.Equal("psychotrope_ecart_justifie", depot.Journaux.Single().Action);
    }

    // ---- Art. 11, 29, 9 et loi 23-05 ----------------------------------------------------------------------------------------------

    [Fact]
    public async Task Service_fait_avec_reserves_exige_une_observation()
    {
        var depot = new RegistreLegalFactice();
        var service = new ServiceFaitPsychotropes(depot, new DroitsFactices(Permissions.PsychotropesRegistre));
        await Assert.ThrowsAsync<RegleMetierException>(() => service.NoterAsync(5, 3, new SaisieServiceFait(true, false, true, true, null)));
        await service.NoterAsync(5, 3, new SaisieServiceFait(true, true, true, true, null));
        Assert.Equal("psychotrope_service_fait", depot.Journaux.Single().Action);
    }

    [Fact]
    public async Task Decharge_signee_une_fois_et_jamais_dans_le_futur()
    {
        var depot = new RegistreLegalFactice();
        var decharges = new DechargesPsychotropes(depot, new PharmacieFactice(), new DocumentsFactices(), new DroitsFactices(Permissions.StockEchanger),
            new HorlogeFixe(Aujourdhui));
        await Assert.ThrowsAsync<RegleMetierException>(() => decharges.SignerAsync(5, 1, Aujourdhui.AddDays(1)));
        await decharges.SignerAsync(5, 1, Aujourdhui);
        Assert.Equal(Aujourdhui, depot.Decharge.SigneeLe);
        await Assert.ThrowsAsync<RegleMetierException>(() => decharges.SignerAsync(5, 1, Aujourdhui));
    }

    [Fact]
    public async Task Notification_editee_et_tracee_avec_le_message_de_la_commission()
    {
        var depot = new RegistreLegalFactice();
        var (_, nom, message) = await new DechargesPsychotropes(depot, new PharmacieFactice(), new DocumentsFactices(),
            new DroitsFactices(Permissions.StockEchanger), new HorlogeFixe(Aujourdhui), new CommissionPsychotropesFactice()).NotificationAsync(5, 1, null);
        Assert.Equal("notification_commission_DEC-2026-0001.pdf", nom);
        Assert.Contains("DSP", message);
        Assert.Equal(NaturesEditionLegale.Notification, depot.Editions.Single().Nature);
    }

    [Fact]
    public async Task Bon_de_commande_separe_seulement_avec_des_psychotropes()
    {
        var depot = new RegistreLegalFactice();
        var docs = new DocumentsFactices();
        var bon = new BonCommandeSepare(depot, new PharmacieFactice(), docs, new HorlogeFixe(Aujourdhui));
        var f = new Fournisseur(1, "Grossiste", null, 0, null);
        var entete = new CommandeResume(9, "CMD-9", 1, "Grossiste", DateTime.UtcNow, "emise", 2, 0);
        var sansPsy = new CommandeDetail(entete, [new LigneCommandeAchat(1, 3, "Doliprane", 5, 0, 10)]);
        Assert.Null(await bon.ProduireAsync(sansPsy, f, _ => [1], 5));
        var mixte = sansPsy with { Lignes = [.. sansPsy.Lignes, new LigneCommandeAchat(2, 7, "Tramadol 50", 2, 0, 10)] };
        CommandeDetail? autres = null;
        Assert.NotNull(await bon.ProduireAsync(mixte, f, c => { autres = c; return [1]; }, 5));
        Assert.Equal(["Doliprane"], autres!.Lignes.Select(l => l.Produit));
        Assert.Equal([("Tramadol 50", 2)], docs.Bon!.Lignes);
        Assert.NotNull(docs.Bon.AutresProduits);
        Assert.Equal(NaturesEditionLegale.BonCommandePsychotropes, depot.Editions.Single().Nature);
    }

    [Fact]
    public async Task Signalement_dsp_controle_motif_description_et_transmission()
    {
        var depot = new RegistreLegalFactice();
        var s = new SignalementsDsp(depot, new PharmacieFactice(), new DocumentsFactices(), new DroitsFactices(Permissions.PsychotropesRegistre),
            new HorlogeFixe(Aujourdhui));
        await Assert.ThrowsAsync<RegleMetierException>(() => s.CreerAsync(5, new SaisieSignalementDsp("inconnu", "Ordonnance surchargée au stylo.", null, null, null, null, null)));
        await Assert.ThrowsAsync<RegleMetierException>(() => s.CreerAsync(5, new SaisieSignalementDsp("falsification", "court", null, null, null, null, null)));
        var id = await s.CreerAsync(5, new SaisieSignalementDsp("falsification", "Ordonnance surchargée au stylo.", " A12 ", null, null, null, 1));
        Assert.Equal("A12", depot.Signalement!.NumeroOrdonnance);
        await Assert.ThrowsAsync<RegleMetierException>(() => s.NoterTransmissionAsync(5, id, Aujourdhui, "pigeon"));
        await s.NoterTransmissionAsync(5, id, Aujourdhui, "depot");
        Assert.Equal(["signalement_dsp_cree", "signalement_dsp_transmis"], depot.Journaux.Select(j => j.Action));
        var page = await s.ListerAsync(5, false, new DemandePage());
        Assert.Equal("B. K.", page.Lignes.Single().Patient);   // hors titulaire : initiales
    }

    [Fact]
    public async Task Identite_reglementaire_par_le_titulaire_seul()
    {
        var depot = new RegistreLegalFactice();
        await Assert.ThrowsAsync<DroitRefuseException>(() => new ReglerIdentiteReglementaire(depot, new DroitsFactices()).EnregistrerAsync(5, "A-1", "O-2"));
        var titulaire = new ReglerIdentiteReglementaire(depot, new DroitsFactices { Titulaire = true });
        await Assert.ThrowsAsync<RegleMetierException>(() => titulaire.EnregistrerAsync(5, new string('9', 61), null));
        await titulaire.EnregistrerAsync(5, " 1234/DSP ", "");
        Assert.Equal(new IdentiteReglementaire("1234/DSP", null), depot.Identite with { ModifieLe = null });
        Assert.Equal("à compléter", depot.Identite.Ordre);
        // Titulaire seul : aucun code de droit au journal (clé étrangère vers la table permission ; bug vu à l'essai réel du 2026-12-13)
        Assert.Null(depot.Journaux.Single().PermissionCode);
    }

    private static DelivrancePsychotrope Delivrance(DateOnly? prescription = null, int? duree = 30) =>
        new(1, 3, "A12", prescription ?? new DateOnly(2026, 12, 1), [new LignePsychotrope(7, 1)], duree);

    // ---- Doublures ----------------------------------------------------------------------------------------------------------------

    private sealed class RisqueFactice(params long[] aRisque) : IRisqueAvere
    {
        public Task<IReadOnlyList<ProduitRisqueAvere>> ParmiAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<ProduitRisqueAvere>>(produitIds.Select(id => new ProduitRisqueAvere(id, id == 7 ? "Tramadol 50" : $"P{id}",
                null, aRisque.Contains(id) ? "03 F 047" : null, null, null, null, aRisque.Contains(id))).ToList());
    }

    private sealed class DepotAlertes : IRegistreRenforceDepot
    {
        public HashSet<string> CodesForces { get; } = [];
        public List<NouveauForcage> Forcages { get; } = [];
        public Task<IReadOnlyList<RegleAlertePsychotrope>> ReglesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<RegleAlertePsychotrope>>([]);
        public Task EnregistrerReglesAsync(IReadOnlyList<RegleAlertePsychotrope> regles, long auteurId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyDictionary<long, string>> ProduitsSousRegistreAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<long, string>>(produitIds.Where(i => i == 7).ToDictionary(i => i, _ => "Tramadol 50"));
        public Task<HistoriquePsychotrope> HistoriqueAsync(DelivrancePsychotrope d, IReadOnlyList<RegleAlertePsychotrope> regles, CancellationToken ct = default) =>
            Task.FromResult(new HistoriquePsychotrope(0, 0, 5));
        public Task<long> EnregistrerForcageAsync(NouveauForcage f, CancellationToken ct = default) { Forcages.Add(f); return Task.FromResult((long)Forcages.Count); }
        public Task<IReadOnlySet<string>> CodesForcesAsync(long utilisateurId, DelivrancePsychotrope d, DateTime depuisUtc, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlySet<string>>(CodesForces);
        public Task<Page<ForcageAlerte>> ForcagesAsync(DateOnly du, DateOnly au, string? code, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<ForcageAlerte>([], 0, 1, 20));
        public Task<LigneRegistreAnnulable?> LigneAsync(long numero, CancellationToken ct = default) => Task.FromResult<LigneRegistreAnnulable?>(null);
        public Task<long> AnnulerAsync(long registreId, string motif, long utilisateurId, CancellationToken ct = default) => Task.FromResult(0L);
        public Task<IReadOnlyDictionary<long, AnnulationEcriture>> AnnulationsAsync(IReadOnlyCollection<long> numeros, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyDictionary<long, AnnulationEcriture>>(new Dictionary<long, AnnulationEcriture>());
        public Task<ResultatConcordance> ConcordanceAsync(CancellationToken ct = default) => Task.FromResult(new ResultatConcordance(0, null, null, null, null));
        public Task<IReadOnlyList<ClasseSuivie>> ClassesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ClasseSuivie>>([]);
        public Task<IReadOnlyList<DciClasse>> DciClasseAsync(string classe, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<DciClasse>>([]);
        public Task<IReadOnlyList<DciClasse>> ChercherDciAsync(string texte, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<DciClasse>>([]);
        public Task AjouterDciAsync(string classe, long dciId, long auteurId, CancellationToken ct = default) => Task.CompletedTask;
        public Task RetirerDciAsync(string classe, long dciId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<IReadOnlyList<LigneSuiviClasse>> SuiviClasseAsync(string classe, DateOnly du, DateOnly au, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<LigneSuiviClasse>>([]);
    }

    private sealed class DocumentsFactices : IDocumentsPsychotropesLegaux
    {
        public EditionRegistre? Registre { get; private set; }
        public BonCommandePsychotropes? Bon { get; private set; }
        public byte[] BonCommandePsychotropes(BonCommandePsychotropes b) { Bon = b; return [1, 2]; }
        byte[] IDocumentsPsychotropesLegaux.Registre(EditionRegistre e) { Registre = e; return [1, 2, 3]; }
        public byte[] InventaireTrimestriel(ContenuInventaireTrimestriel c) => [4];
        public byte[] Decharge(ContenuDecharge c) => [5];
        public byte[] Notification(ContenuNotification c) => [6];
        public byte[] SignalementDsp(ContenuSignalementDsp c) => [7];
    }

    private sealed class RegistreLegalFactice : IRegistreLegal
    {
        public IdentiteReglementaire Identite { get; private set; } = new(null, null);
        public ParametresRegistreLegal Parametres { get; set; } = new(Aujourdhui, false);
        public List<EditionAEcrire> Editions { get; } = [];
        public List<JournalDansTransaction> Journaux { get; } = [];
        public List<(int, int)> Deposes { get; } = [];
        public (DateOnly Du, DateOnly Au)? JoursDemandes { get; private set; }
        public InventaireTrimestriel Inventaire { get; set; } = new(2026, 3, new(2026, 7, 1), new(2026, 9, 30), [], null, 1);
        public Decharge Decharge { get; private set; } = new(1, "ECH-2026-00001", "DEC-2026-0001", new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc), "donne",
            null, "Employé", 2, "Pharmacie Voisine", null, null, "09", "Blida", null, null, null, null, null,
            [new LigneDecharge("Tramadol 50", "Tramadol", "50 mg", "gélule", "268/03 F 047/12/22", "L1", new(2027, 1, 1), 2)]);
        public SignalementDsp? Signalement { get; private set; }
        private ReceptionPsychotropes? reception = new(3, DateTime.UtcNow, "Grossiste", "F1", null, 1, 2, null, null, null, null);
        private EcartPsychotrope? ecart = new(1, 1, DateTime.UtcNow, "Tramadol 50", "L1", 10, 9, -1, null, null, null);

        private Task Ecrire(JournalDansTransaction j) { Journaux.Add(j); return Task.CompletedTask; }

        public Task<IdentiteReglementaire> IdentiteAsync(CancellationToken ct = default) => Task.FromResult(Identite);
        public Task EnregistrerIdentiteAsync(IdentiteReglementaire identite, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        { Identite = identite; return Ecrire(journal); }
        public Task<ParametresRegistreLegal> ParametresAsync(CancellationToken ct = default) => Task.FromResult(Parametres);
        public Task EnregistrerParametresAsync(ParametresRegistreLegal p, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        { Parametres = p; return Ecrire(journal); }
        public Task<(string? Code, string? Nom)> WilayaOfficineAsync(CancellationToken ct = default) => Task.FromResult<(string?, string?)>(("09", "Blida"));
        public Task<string?> NomEmployeAsync(long utilisateurId, CancellationToken ct = default) => Task.FromResult<string?>("Employé");
        public Task<IReadOnlyList<EntreeAnnexe12>> EntreesAsync(DateOnly du, DateOnly au, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<EntreeAnnexe12>>([new(1, DateTime.UtcNow, "F1", "Grossiste", "Tramadol 50", 5, "L1", new(2027, 1, 1), 300m, null)]);
        public Task<IReadOnlyList<SortieAnnexe13>> SortiesAsync(DateOnly du, DateOnly au, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<SortieAnnexe13>>([new(2, DateTime.UtcNow, "Tramadol 50", "gélule", "boîte de 10", 1, du, "Benali Karim",
                "12 rue des Roses", "CNI 1234", "Benali Amine", "Dr Médecin", "Blida", "A12")]);
        public Task<IReadOnlyList<AutreMouvement>> AutresAsync(DateOnly du, DateOnly au, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<AutreMouvement>>([]);
        public Task<IReadOnlyList<DateOnly>> JoursNonImprimesAsync(DateOnly du, DateOnly au, CancellationToken ct = default)
        { JoursDemandes = (du, au); return Task.FromResult<IReadOnlyList<DateOnly>>([au]); }
        public Task<long> EnregistrerEditionAsync(EditionAEcrire e, JournalDansTransaction journal, CancellationToken ct = default)
        { Editions.Add(e); Journaux.Add(journal); return Task.FromResult((long)Editions.Count); }
        public Task<Page<EditionLegale>> EditionsAsync(string? nature, DateOnly du, DateOnly au, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<EditionLegale>([], 0, 1, 10));
        public Task<Page<ProduitRisqueAvere>> ProduitsRisqueAvereAsync(string? texte, bool seulementRisque, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<ProduitRisqueAvere>([], 0, 1, 10));
        public Task MarquerRisqueAvereAsync(long produitId, bool? choix, string? motif, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default) =>
            Ecrire(journal);
        public Task<long?> CreerInventairePsychotropesAsync(long utilisateurId, CancellationToken ct = default) => Task.FromResult<long?>(1);
        public Task<Page<EcartPsychotrope>> EcartsAsync(bool seulementAJustifier, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<EcartPsychotrope>([], 0, 1, 10));
        public Task<EcartPsychotrope?> EcartAsync(long ligneInventaireId, CancellationToken ct = default) => Task.FromResult(ecart);
        public Task JustifierEcartAsync(long ligneInventaireId, string justification, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        { ecart = ecart! with { Justification = justification }; return Ecrire(journal); }
        public Task<InventaireTrimestriel> InventaireTrimestrielAsync(int annee, int trimestre, CancellationToken ct = default) => Task.FromResult(Inventaire);
        public Task NoterDepotTrimestreAsync(int annee, int trimestre, DateOnly le, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default) =>
            Ecrire(journal);
        public Task<Decharge?> DechargeAsync(long echangeId, CancellationToken ct = default) => Task.FromResult<Decharge?>(Decharge);
        public Task<IReadOnlyList<Decharge>> DechargesDuMoisAsync(int annee, int mois, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Decharge>>([Decharge]);
        public Task<Page<SuiviDecharge>> SuiviDechargesAsync(bool seulementEnAttente, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<SuiviDecharge>([], 0, 1, 10));
        public Task SignerDechargeAsync(long echangeId, DateOnly le, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        { Decharge = Decharge with { SigneeLe = le }; return Ecrire(journal); }
        public Task<Page<ReceptionPsychotropes>> ReceptionsAsync(bool seulementSansServiceFait, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<ReceptionPsychotropes>([], 0, 1, 10));
        public Task<ReceptionPsychotropes?> ReceptionAsync(long receptionId, CancellationToken ct = default) => Task.FromResult(reception);
        public Task NoterServiceFaitAsync(long receptionId, SaisieServiceFait s, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        { reception = reception! with { ServiceFaitLe = DateTime.UtcNow }; return Ecrire(journal); }
        public Task<Page<SignalementDsp>> SignalementsAsync(bool seulementNonTransmis, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<SignalementDsp>(Signalement is null ? [] : [Signalement], Signalement is null ? 0 : 1, 1, 10));
        public Task<SignalementDsp?> SignalementAsync(long id, CancellationToken ct = default) => Task.FromResult(Signalement);
        public Task<long> CreerSignalementAsync(SaisieSignalementDsp s, long utilisateurId, Func<long, JournalDansTransaction> journal, CancellationToken ct = default)
        {
            Signalement = new SignalementDsp(1, s.Motif!, s.Description!, s.NumeroOrdonnance, s.DatePrescription, s.MedecinId, s.PrescripteurTexte, s.PatientId,
                "Benali Karim", Aujourdhui.ToDateTime(new TimeOnly(8, 0), DateTimeKind.Utc), "Employé", null, null, null);   // constat le jour fixe du test (pas l'horloge réelle)
            Journaux.Add(journal(1));
            return Task.FromResult(1L);
        }
        public Task NoterTransmissionAsync(long id, DateOnly le, string mode, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
        { Signalement = Signalement! with { TransmisLe = le, ModeTransmission = mode }; return Ecrire(journal); }
        public Task<IReadOnlySet<long>> ProduitsSousRegistreAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlySet<long>>(produitIds.Where(i => i == 7).ToHashSet());
        public Task<(int DechargesASigner, int NotificationsADeposer, int ReceptionsSansServiceFait, int EcartsAJustifier, int SignalementsNonTransmis,
            IReadOnlyList<(int Annee, int Trimestre)> TrimestresDeposes)> CompteursAsync(DateOnly depuis, CancellationToken ct = default) =>
            Task.FromResult<(int, int, int, int, int, IReadOnlyList<(int, int)>)>((0, 0, 0, 0, 0, Deposes));
    }
}
