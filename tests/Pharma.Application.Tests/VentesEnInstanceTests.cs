using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Stock;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Tests;

/// <summary>
/// Vente en instance d'ordonnance (script 229, décisions du titulaire du 2026-12-09) : droit d'instance (sinon code d'un ayant droit),
/// fiche patient obligatoire, liste I ou II sans psychotrope, ajout à l'instance ouverte, limites par patient, suites réservées au
/// titulaire (prolonger, rendu, perte), annulation avec motif, journal.
/// </summary>
public class VentesEnInstanceTests
{
    private const long Patient = 50, Vendeur = 9;
    private static readonly DateOnly Jour = CatalogueEnMemoire.Aujourdhui;

    private sealed class Horloge : IHorloge
    {
        public DateTime MaintenantUtc => Jour.ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc);
        public DateOnly Aujourdhui => Jour;
    }

    private sealed class Faux : IVentesEnInstance
    {
        public ParametresInstance Parametres { get; set; } = new();
        public List<Instance> Ouvertes { get; } = [];
        public PriseAEcrire? Prise { get; private set; }
        public JournalDansTransaction? Journal { get; private set; }
        public ClotureAEcrire? Cloture { get; private set; }
        public DateOnly? Prolongee { get; private set; }
        public ParametresInstance? Enregistres { get; private set; }

        public Task<ParametresInstance> ParametresAsync(CancellationToken ct = default) => Task.FromResult(Parametres);
        public Task EnregistrerParametresAsync(ParametresInstance p, long u, JournalDansTransaction j, CancellationToken ct = default)
        { (Enregistres, Journal) = (p, j); return Task.CompletedTask; }
        public Task<bool> PatientExisteAsync(long patientId, CancellationToken ct = default) => Task.FromResult(patientId == Patient);
        public Task<SituationPatientInstance> SituationPatientAsync(long patientId, CancellationToken ct = default) =>
            Task.FromResult(new SituationPatientInstance(Ouvertes.Count, Ouvertes.Sum(i => i.Valeur), Ouvertes));
        public Task<PriseEcrite> EcrirePriseAsync(PriseAEcrire p, Func<PriseEcrite, JournalDansTransaction> journal, CancellationToken ct = default)
        {
            Prise = p;
            var e = new PriseEcrite(p.InstanceId ?? 77, "INS-2026-00001", p.Nouvelle, p.Lignes.Sum(l => l.PrixUnitaire * l.Quantite), p.DateLimite);
            Journal = journal(e);
            return Task.FromResult(e);
        }
        public Task<PageInstances> InstancesAsync(FiltreInstances f, DateOnly a, DemandePage page, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<Instance?> InstanceAsync(long id, CancellationToken ct = default) => Task.FromResult(Ouvertes.FirstOrDefault(i => i.Id == id));
        public Task ProlongerAsync(long id, DateOnly n, long u, JournalDansTransaction j, CancellationToken ct = default)
        { (Prolongee, Journal) = (n, j); return Task.CompletedTask; }
        public Task CloreAsync(ClotureAEcrire c, JournalDansTransaction j, CancellationToken ct = default)
        { (Cloture, Journal) = (c, j); return Task.CompletedTask; }
        public Task<int> EchuesAsync(DateOnly a, CancellationToken ct = default) => Task.FromResult(Ouvertes.Count(i => i.DateLimite < a));
    }

    private static Instance Ouverte(long id, decimal valeur = 560m, DateOnly? limite = null, string statut = RegleInstance.Ouverte) =>
        new(id, $"INS-2026-{id:00000}", Patient, "Patient Essai", statut, limite ?? Jour.AddDays(5), 0, valeur, 2, DateTime.UtcNow, Vendeur, "Vendeur",
            null, null, null, null, null,
            [
                new LigneInstance(id * 10 + 1, 9, "Sintrom", 90, "SI40", Jour.AddDays(400), 1, 280m, DateTime.UtcNow, null, null),
                new LigneInstance(id * 10 + 2, 9, "Sintrom", 91, "SI41", Jour.AddDays(-1), 1, 280m, DateTime.UtcNow, null, null)
            ]);

    private static PrendreEnInstance Prise(Faux f, params string[] droits) =>
        new(f, new CatalogueEnMemoire(), new DroitsFactices(droits), new Horloge());

    private static SaisiePriseInstance Saisie(long produit = 9, long lot = 90, int q = 2, long patient = Patient, int? delai = 7) =>
        new(patient, [new LignePriseInstance(produit, lot, q)], delai);

    [Fact]
    public async Task Sans_le_droit_d_instance_le_code_d_un_ayant_droit_est_demande()
    {
        var e = await Assert.ThrowsAsync<DroitRefuseException>(() => Prise(new Faux(), Permissions.CaisseVendre).ExecuterAsync(Saisie(), Vendeur));
        Assert.Equal(Permissions.CaisseVenteInstance, e.Permission);
        Assert.Contains(Permissions.CaisseVenteInstance, CodeComptoir.AutorisablesParCollegue);
    }

    [Fact]
    public async Task Prise_nouvelle_instance_au_nom_du_patient_journalisee()
    {
        var f = new Faux();
        var r = await Prise(f, Permissions.CaisseVenteInstance).ExecuterAsync(Saisie(), Vendeur);
        Assert.True(r.Nouvelle);
        Assert.Equal(Jour.AddDays(7), f.Prise!.DateLimite);
        // Valeur à la prise : 2 boîtes au prix de vente du lot (PPA + SHP), comme à la Caisse
        Assert.Equal(2 * PrixVente.Unitaire(CatalogueEnMemoire.Sintrom, new Lot { Id = 90, ProduitId = 9 }), r.Valeur);
        Assert.Equal(PrendreEnInstance.ActionPrise, f.Journal!.Action);
        Assert.Equal(Permissions.CaisseVenteInstance, f.Journal.PermissionCode);
    }

    /// <summary>
    /// Décision du 2026-12-11 (« garder les boîtes ») : les boîtes identifiées scannées à la prise partent avec la ligne d'instance (avant :
    /// perdues, la boîte restait « en stock » en base alors qu'elle était sortie du rayon).
    /// </summary>
    [Fact]
    public async Task Boites_identifiees_scannees_gardees_avec_la_ligne_jamais_plus_que_les_boites_prises()
    {
        var f = new Faux();
        await Prise(f, Permissions.CaisseVenteInstance).ExecuterAsync(
            new SaisiePriseInstance(Patient, [new LignePriseInstance(9, 90, 2, [501, 502])], 7), Vendeur);
        Assert.Equal([501L, 502L], f.Prise!.Lignes.Single().Boites);

        var trop = await Assert.ThrowsAsync<RegleMetierException>(() => Prise(new Faux(), Permissions.CaisseVenteInstance).ExecuterAsync(
            new SaisiePriseInstance(Patient, [new LignePriseInstance(9, 90, 1, [501, 502])], 7), Vendeur));
        Assert.Equal("boites", trop.Champ);
        var deuxFois = await Assert.ThrowsAsync<RegleMetierException>(() => Prise(new Faux(), Permissions.CaisseVenteInstance).ExecuterAsync(
            new SaisiePriseInstance(Patient, [new LignePriseInstance(9, 90, 1, [501]), new LignePriseInstance(9, 90, 1, [501])], 7), Vendeur));
        Assert.Equal("boites", deuxFois.Champ);
    }

    /// <summary>
    /// Décision du titulaire du 2026-12-12 (recommandation 2 des lots 3 à 5, script 238) : quand le lot pris n'est pas celui qui périme le
    /// premier, la raison est demandée à la prise en instance comme à la vente (péremption vérifiée par le logiciel, sinon au choix),
    /// écrite avec la ligne et journalisée.
    /// </summary>
    [Fact]
    public async Task Raison_du_lot_exigee_a_la_prise_quand_un_lot_plus_ancien_est_en_stock()
    {
        var catalogue = new CatalogueEnMemoire();
        catalogue.Situations[90] = new SituationLotVente(90, SituationLot.Obligatoire, "SI40", 89, "SI39");
        PrendreEnInstance PriseAvec(Faux f) => new(f, catalogue, new DroitsFactices(Permissions.CaisseVenteInstance), new Horloge());

        var sans = await Assert.ThrowsAsync<RegleMetierException>(() => PriseAvec(new Faux()).ExecuterAsync(Saisie(), Vendeur));
        Assert.Equal("raison_lot", sans.Champ);
        Assert.Contains("SI39", sans.Message);

        var verifiee = await Assert.ThrowsAsync<RegleMetierException>(() => PriseAvec(new Faux()).ExecuterAsync(
            new SaisiePriseInstance(Patient, [new LignePriseInstance(9, 90, 2, RaisonLot: RaisonLot.Peremption)], 7), Vendeur));
        Assert.Equal("raison_lot", verifiee.Champ);   // « péremption » seulement si le logiciel l'a vérifiée

        var f = new Faux();
        await PriseAvec(f).ExecuterAsync(new SaisiePriseInstance(Patient, [new LignePriseInstance(9, 90, 2, RaisonLot: RaisonLot.Abimee)], 7), Vendeur);
        Assert.Equal(RaisonLot.Abimee, f.Prise!.Lignes.Single().RaisonLot);
        Assert.Contains("abimee", System.Text.Json.JsonSerializer.Serialize(f.Journal!.Details));

        // Aucun lot plus ancien : aucune raison gardée, même si le poste en envoie une
        var g = new Faux();
        await Prise(g, Permissions.CaisseVenteInstance).ExecuterAsync(
            new SaisiePriseInstance(Patient, [new LignePriseInstance(9, 90, 2, RaisonLot: RaisonLot.Abimee)], 7), Vendeur);
        Assert.Null(g.Prise!.Lignes.Single().RaisonLot);
    }

    [Fact]
    public async Task Fiche_patient_obligatoire()
    {
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => Prise(new Faux(), Permissions.CaisseVenteInstance).ExecuterAsync(Saisie(patient: 0), Vendeur));
        Assert.Equal("patient", e.Champ);
    }

    [Fact]
    public async Task Psychotrope_et_produit_libre_refuses()
    {
        var prise = Prise(new Faux(), Permissions.CaisseVenteInstance);
        Assert.Contains("psychotrope", (await Assert.ThrowsAsync<RegleMetierException>(() => prise.ExecuterAsync(Saisie(7, 70, 1), Vendeur))).Message);
        await Assert.ThrowsAsync<RegleMetierException>(() => prise.ExecuterAsync(Saisie(2, 20, 1), Vendeur));   // Amoxicilline : produit libre
    }

    [Fact]
    public async Task Stock_insuffisant_refuse()
    {
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => Prise(new Faux(), Permissions.CaisseVenteInstance).ExecuterAsync(Saisie(q: 31), Vendeur));
        Assert.Equal("quantite", e.Champ);
    }

    [Fact]
    public async Task Deuxieme_prise_ajoutee_a_l_instance_ouverte_sans_repousser_sa_date()
    {
        var f = new Faux();
        f.Ouvertes.Add(Ouverte(5, 560m, Jour.AddDays(3)));
        var r = await Prise(f, Permissions.CaisseVenteInstance).ExecuterAsync(Saisie(q: 1, delai: 20), Vendeur);
        Assert.False(r.Nouvelle);
        Assert.Equal(5, f.Prise!.InstanceId);
        Assert.Equal(Jour.AddDays(3), f.Prise.DateLimite);
        Assert.Equal(PrendreEnInstance.ActionAjout, f.Journal!.Action);
    }

    [Fact]
    public async Task Limites_du_titulaire_controlees_a_chaque_prise()
    {
        var f = new Faux { Parametres = new ParametresInstance(1, 1000m, 30) };
        f.Ouvertes.Add(Ouverte(5, 560m));
        var prise = Prise(f, Permissions.CaisseVenteInstance);
        Assert.Equal("montant_max", (await Assert.ThrowsAsync<RegleMetierException>(() => prise.ExecuterAsync(Saisie(q: 2), Vendeur))).Champ);
        Assert.Equal("instances_max", (await Assert.ThrowsAsync<RegleMetierException>(() =>
            prise.ExecuterAsync(Saisie(q: 1) with { Nouvelle = true }, Vendeur))).Champ);
    }

    [Fact]
    public async Task Plusieurs_instances_ouvertes_le_choix_est_obligatoire()
    {
        var f = new Faux { Parametres = new ParametresInstance(3, 5000m, 30) };
        f.Ouvertes.Add(Ouverte(5));
        f.Ouvertes.Add(Ouverte(6));
        var prise = Prise(f, Permissions.CaisseVenteInstance);
        Assert.Equal("instance", (await Assert.ThrowsAsync<RegleMetierException>(() => prise.ExecuterAsync(Saisie(q: 1), Vendeur))).Champ);
        var r = await prise.ExecuterAsync(Saisie(q: 1) with { InstanceId = 6 }, Vendeur);
        Assert.Equal(6, r.InstanceId);
    }

    [Fact]
    public async Task Rendre_et_classer_en_perte_restent_au_titulaire()
    {
        var f = new Faux();
        f.Ouvertes.Add(Ouverte(5, limite: Jour.AddDays(-2)));
        var assistant = new SuivreInstance(f, new DroitsFactices(Permissions.CaisseVenteInstance), new Horloge());
        await Assert.ThrowsAsync<DroitRefuseException>(() => assistant.RendreAsync(5, [51], null, 3));
        await Assert.ThrowsAsync<DroitRefuseException>(() => assistant.ClasserEnPerteAsync(5, "décès", 3));
    }

    /// <summary>
    /// Décision du titulaire du 2026-12-11 : prolonger n'est plus réservé au titulaire. Avant : un employé avec le droit d'instance était
    /// refusé. Maintenant : droit d'instance, sinon le code d'un ayant droit (DroitRefuseException sur ce droit, « Faire autoriser ») ; même
    /// bornes ; journal avec l'ancienne et la nouvelle date, sous le droit d'instance.
    /// </summary>
    [Fact]
    public async Task Prolonger_avec_le_droit_d_instance_sinon_le_code_d_un_ayant_droit()
    {
        var f = new Faux();
        f.Ouvertes.Add(Ouverte(5, limite: Jour.AddDays(-2)));
        var sansDroit = new SuivreInstance(f, new DroitsFactices(Permissions.CaisseVendre), new Horloge());
        var refus = await Assert.ThrowsAsync<DroitRefuseException>(() => sansDroit.ProlongerAsync(5, 7, 3));
        Assert.Equal(Permissions.CaisseVenteInstance, refus.Permission);
        Assert.Contains(Permissions.CaisseVenteInstance, CodeComptoir.AutorisablesParCollegue);

        var employe = new SuivreInstance(f, new DroitsFactices(Permissions.CaisseVenteInstance), new Horloge());
        Assert.Equal(Jour.AddDays(7), await employe.ProlongerAsync(5, 7, 3));
        Assert.Equal(SuivreInstance.ActionProlongee, f.Journal!.Action);
        Assert.Equal(Permissions.CaisseVenteInstance, f.Journal.PermissionCode);
        Assert.Equal(Jour.AddDays(-2), f.Journal.Details["avant"]);
        Assert.Equal(Jour.AddDays(7), f.Journal.Details["apres"]);
        // Bornes inchangées : de 1 jour à la durée maximale réglée
        Assert.Equal("delai", (await Assert.ThrowsAsync<RegleMetierException>(() => employe.ProlongerAsync(5, 31, 3))).Champ);
        Assert.Equal("delai", (await Assert.ThrowsAsync<RegleMetierException>(() => employe.ProlongerAsync(5, 0, 3))).Champ);
    }

    /// <summary>
    /// Instance échue (décision du titulaire du 2026-12-11). Avant : la prise s'ajoutait à l'instance échue du patient (seule ouverte, ou
    /// présélectionnée au poste). Maintenant : elle n'accepte plus de boîtes ; la prise crée une nouvelle instance.
    /// </summary>
    [Fact]
    public async Task Instance_echue_n_accepte_plus_d_ajout_la_prise_cree_une_nouvelle_instance()
    {
        var f = new Faux { Parametres = new ParametresInstance(2, 5000m, 30) };
        f.Ouvertes.Add(Ouverte(5, 280m, Jour.AddDays(-1)));
        var prise = Prise(f, Permissions.CaisseVenteInstance);

        var r = await prise.ExecuterAsync(Saisie(q: 1), Vendeur);
        Assert.True(r.Nouvelle);
        Assert.Null(f.Prise!.InstanceId);
        Assert.Equal(Jour.AddDays(7), f.Prise.DateLimite);

        // Choisie explicitement (ancien poste) : refus qui renvoie vers l'instance échue
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => prise.ExecuterAsync(Saisie(q: 1) with { InstanceId = 5 }, Vendeur));
        Assert.Equal("instance", e.Champ);
        Assert.Contains("INS-2026-00005", e.Message);
        Assert.Contains("date limite", e.Message);
    }

    [Fact]
    public async Task Instance_du_jour_limite_accepte_encore_des_boites()
    {
        var f = new Faux();
        f.Ouvertes.Add(Ouverte(5, 280m, Jour));
        var r = await Prise(f, Permissions.CaisseVenteInstance).ExecuterAsync(Saisie(q: 1), Vendeur);
        Assert.False(r.Nouvelle);
        Assert.Equal(5, f.Prise!.InstanceId);
    }

    [Fact]
    public async Task Instance_echue_compte_dans_la_limite_et_le_refus_renvoie_vers_elle()
    {
        var f = new Faux { Parametres = new ParametresInstance(1, 5000m, 30) };
        f.Ouvertes.Add(Ouverte(5, 280m, Jour.AddDays(-3)));
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => Prise(f, Permissions.CaisseVenteInstance).ExecuterAsync(Saisie(q: 1), Vendeur));
        Assert.Equal("instances_max", e.Champ);
        Assert.Contains("échue", e.Message);
        Assert.Contains("INS-2026-00005", e.Message);
    }

    [Fact]
    public async Task Une_echue_et_une_en_cours_l_ajout_va_a_celle_en_cours()
    {
        var f = new Faux { Parametres = new ParametresInstance(3, 5000m, 30) };
        f.Ouvertes.Add(Ouverte(5, 280m, Jour.AddDays(-3)));
        f.Ouvertes.Add(Ouverte(6, 280m, Jour.AddDays(4)));
        var r = await Prise(f, Permissions.CaisseVenteInstance).ExecuterAsync(Saisie(q: 1), Vendeur);
        Assert.False(r.Nouvelle);
        Assert.Equal(6, f.Prise!.InstanceId);
    }

    /// <summary>Inventaire complet « pharmacie fermée » : prise, rendu avec remise en stock et annulation d'instance refusés.</summary>
    [Fact]
    public async Task Pharmacie_fermee_bloque_prise_rendu_remis_en_stock_et_annulation()
    {
        var c = new CampagnesEnMemoire();
        await c.CommencerAsync("fermee", 1);
        var f = new Faux();
        f.Ouvertes.Add(Ouverte(5));
        var prise = new PrendreEnInstance(f, new CatalogueEnMemoire(), new DroitsFactices(Permissions.CaisseVenteInstance), new Horloge(), c);
        Assert.Contains("pharmacie fermée", (await Assert.ThrowsAsync<RegleMetierException>(() => prise.ExecuterAsync(Saisie(q: 1), Vendeur))).Message);
        Assert.Null(f.Prise);
        var suivi = new SuivreInstance(f, new DroitsFactices(Permissions.CaisseVenteInstance) { Titulaire = true }, new Horloge(), c);
        await Assert.ThrowsAsync<RegleMetierException>(() => suivi.RendreAsync(5, [51], "boîte abîmée", 1));
        await Assert.ThrowsAsync<RegleMetierException>(() => suivi.AnnulerAsync(5, "erreur", 1));
        Assert.Null(f.Cloture);
        // Ne touche pas le stock : prolonger, classer en perte, rendu sans remise en stock
        Assert.Equal(Jour.AddDays(12), await suivi.ProlongerAsync(5, 7, 1));
        await suivi.RendreAsync(5, [], "boîtes abîmées", 1);
        Assert.Empty(f.Cloture!.LignesRemisesEnStock);
        // Pharmacie ouverte : permis
        c.EnCours = c.EnCours! with { Mode = "ouverte" };
        await prise.ExecuterAsync(Saisie(q: 1), Vendeur);
        Assert.NotNull(f.Prise);
    }

    [Fact]
    public async Task Rendu_seules_les_boites_intactes_non_perimees_reviennent_en_stock()
    {
        var f = new Faux();
        f.Ouvertes.Add(Ouverte(5));
        var titulaire = new SuivreInstance(f, new DroitsFactices { Titulaire = true }, new Horloge());
        // Lot SI41 périmé : perdu même déclaré intact, motif exigé
        await Assert.ThrowsAsync<RegleMetierException>(() => titulaire.RendreAsync(5, [51, 52], null, 1));
        await titulaire.RendreAsync(5, [51, 52], "lot périmé", 1);
        Assert.Equal(RegleInstance.Rendue, f.Cloture!.Statut);
        Assert.Equal([51L], f.Cloture.LignesRemisesEnStock.ToArray());
        await Assert.ThrowsAsync<RegleMetierException>(() => titulaire.RendreAsync(5, [999], "x", 1));
    }

    [Fact]
    public async Task Perte_et_annulation_exigent_un_motif_annulation_remet_tout_en_stock()
    {
        var f = new Faux();
        f.Ouvertes.Add(Ouverte(5));
        var titulaire = new SuivreInstance(f, new DroitsFactices { Titulaire = true }, new Horloge());
        Assert.Equal("motif", (await Assert.ThrowsAsync<RegleMetierException>(() => titulaire.ClasserEnPerteAsync(5, "", 1))).Champ);
        await titulaire.ClasserEnPerteAsync(5, "patient hospitalisé", 1);
        Assert.Equal(RegleInstance.Perdue, f.Cloture!.Statut);
        Assert.Empty(f.Cloture.LignesRemisesEnStock);

        var vendeur = new SuivreInstance(f, new DroitsFactices(Permissions.CaisseVendre), new Horloge());
        Assert.Equal(Permissions.CaisseVenteInstance, (await Assert.ThrowsAsync<DroitRefuseException>(() => vendeur.AnnulerAsync(5, "erreur", Vendeur))).Permission);
        var ayantDroit = new SuivreInstance(f, new DroitsFactices(Permissions.CaisseVenteInstance), new Horloge());
        await Assert.ThrowsAsync<RegleMetierException>(() => ayantDroit.AnnulerAsync(5, null, 3));
        await ayantDroit.AnnulerAsync(5, "saisie par erreur", 3);
        Assert.Equal(RegleInstance.Annulee, f.Cloture!.Statut);
        Assert.Equal(2, f.Cloture.LignesRemisesEnStock.Count);
        Assert.Equal(SuivreInstance.ActionAnnulee, f.Journal!.Action);
    }

    [Fact]
    public async Task Instance_close_rien_ne_peut_plus_y_etre_fait()
    {
        var f = new Faux();
        f.Ouvertes.Add(Ouverte(5, statut: RegleInstance.Annulee));
        var titulaire = new SuivreInstance(f, new DroitsFactices(Permissions.CaisseVenteInstance) { Titulaire = true }, new Horloge());
        Assert.Equal("statut", (await Assert.ThrowsAsync<RegleMetierException>(() => titulaire.ProlongerAsync(5, 3, 1))).Champ);
    }

    [Fact]
    public async Task Reglages_avec_le_droit_des_reglages_bornes_et_journalises()
    {
        var f = new Faux();
        var assistant = new SuivreInstance(f, new DroitsFactices(Permissions.CaisseVenteInstance) { Titulaire = true }, new Horloge());
        Assert.Equal(Permissions.AdminParametres, (await Assert.ThrowsAsync<DroitRefuseException>(() => assistant.EnregistrerReglagesAsync(new ParametresInstance(2), 3))).Permission);
        var titulaire = new SuivreInstance(f, new DroitsFactices(Permissions.AdminParametres), new Horloge());
        await Assert.ThrowsAsync<RegleMetierException>(() => titulaire.EnregistrerReglagesAsync(new ParametresInstance(DureeMaxJours: 120), 1));
        await titulaire.EnregistrerReglagesAsync(new ParametresInstance(2, 8000m, 15, true), 1);
        Assert.Equal(new ParametresInstance(2, 8000m, 15, true), f.Enregistres);
        Assert.Equal(SuivreInstance.ActionReglages, f.Journal!.Action);
    }
    // ---- Reprise à la Caisse (lot 3b, décisions du titulaire du 2026-12-09 et du 2026-12-11) ----

    private static Instance InstanceOuverte(int joursAvantPrise = 3, int joursLimite = 10) => new(
        77, "INS-2026-00001", Patient, "ESSAI", RegleInstance.Ouverte, Jour.AddDays(joursLimite), 0, 300m, 1, DateTime.UtcNow, Vendeur, "V", null, null, null,
        null, null,
        [new LigneInstance(701, 2, "Amoxicilline", 20, "L20", Jour.AddDays(300), 1, 300m,
            Jour.AddDays(-joursAvantPrise).ToDateTime(new TimeOnly(10, 0), DateTimeKind.Utc), null, null)]);

    private static (Encaisser Cas, VentesEspion Ventes) CaisseReprise(Faux f, DroitsFactices droits)
    {
        var ventes = new VentesEspion();
        var patients = new PatientsEnMemoire
        {
            Fiche = new Pharma.Application.Patients.FichePatient(Patient, "ESSAI", null, null, null, null, "690755008888/02", 1, false, 0,
                DateFinDroit: Jour.AddDays(200))
        };
        return (new Encaisser(new CatalogueEnMemoire(), patients, ventes, new SessionsEnMemoire(), droits, new HorlogeFixe(Jour), new ScansEnMemoire(),
            journal: new JournalEspion(), voletsChifa: new VoletsChifaEnMemoire(), instances: f), ventes);
    }

    private static CommandeVente Reprise(bool tiersPayant, bool avecOrdonnance = true, long ligneInstance = 701, int quantite = 1,
        bool autre = false, bool horsTp = false) =>
        new([new LigneCommande(2, 20, quantite, InstanceLigneId: ligneInstance, AutreProduitQuePrescrit: autre, HorsTiersPayant: horsTp)],
            tiersPayant, tiersPayant ? 1 : null, tiersPayant ? 80 : null, Patient,
            avecOrdonnance ? new OrdonnanceSaisie(1, Jour, null) : null, 0, ModePaiement.Especes, 100_000m,
            MotifSansVoletCode: tiersPayant ? "carte_absente" : null, RepriseInstanceId: 77);

    [Fact]
    public async Task Reprise_avec_ordonnance_regularise_l_instance_et_impose_Q2_a_la_boite_prise_avant_l_ordonnance()
    {
        var f = new Faux();
        f.Ouvertes.Add(InstanceOuverte(joursAvantPrise: 3));
        var (cas, ventes) = CaisseReprise(f, new DroitsFactices(["caisse.vendre"]));
        await cas.ExecuterAsync(Reprise(tiersPayant: true), Vendeur, "Caisse 1");
        var r = ventes.Recu!;
        Assert.Equal((77L, RegleInstance.Regularisee), (r.RepriseInstance!.InstanceId, r.RepriseInstance.Statut));
        Assert.Equal([701L], r.RepriseInstance.Lignes);
        // Boîte prise 3 jours avant l'ordonnance, réglage par défaut : payée par le patient, rien pour l'organisme
        Assert.True(r.Vente.Lignes[0].HorsTiersPayant);
        Assert.Equal(0m, r.Vente.PartOrganisme);
        var j = r.Journaux!.Single(x => x.Action == Encaisser.ActionInstanceRegularisee);
        Assert.Equal([701L], (List<long>)j.Details(new ContexteJournal(1, "V-1"))["boites_payees_par_le_patient_q2"]!);
    }

    [Fact]
    public async Task Reprise_boite_prise_le_jour_de_l_ordonnance_couverte_en_tiers_payant()
    {
        var f = new Faux();
        f.Ouvertes.Add(InstanceOuverte(joursAvantPrise: 0));
        var (cas, ventes) = CaisseReprise(f, new DroitsFactices(["caisse.vendre"]));
        await cas.ExecuterAsync(Reprise(tiersPayant: true), Vendeur, "Caisse 1");
        Assert.False(ventes.Recu!.Vente.Lignes[0].HorsTiersPayant);
        Assert.True(ventes.Recu.Vente.PartOrganisme > 0);
    }

    [Fact]
    public async Task Reprise_autre_marque_couverte_exige_le_droit_d_instance_et_journalise_la_decision()
    {
        var f = new Faux();
        f.Ouvertes.Add(InstanceOuverte(joursAvantPrise: 0));
        var (sansDroit, ventes) = CaisseReprise(f, new DroitsFactices(["caisse.vendre"]));
        var refus = await Assert.ThrowsAsync<DroitRefuseException>(() => sansDroit.ExecuterAsync(Reprise(true, autre: true), Vendeur, "Caisse 1"));
        Assert.Equal(Permissions.CaisseVenteInstance, refus.Permission);
        Assert.Null(ventes.Recu);
        // Autre marque payée par le patient : aucun droit à demander, décision journalisée
        await sansDroit.ExecuterAsync(Reprise(true, autre: true, horsTp: true), Vendeur, "Caisse 1");
        Assert.False((bool)ventes.Recu!.Journaux!.Single(x => x.Action == Encaisser.ActionDecisionCouverture).Details(new ContexteJournal(1, "V"))["couverte"]!);
        var (avecDroit, ventes2) = CaisseReprise(f, new DroitsFactices(["caisse.vendre", Permissions.CaisseVenteInstance]));
        await avecDroit.ExecuterAsync(Reprise(true, autre: true), Vendeur, "Caisse 1");
        Assert.True((bool)ventes2.Recu!.Journaux!.Single(x => x.Action == Encaisser.ActionDecisionCouverture).Details(new ContexteJournal(1, "V"))["couverte"]!);
        Assert.False(ventes2.Recu.Vente.Lignes[0].HorsTiersPayant);
    }

    [Fact]
    public async Task Reprise_sans_ordonnance_seulement_instance_echue_par_le_titulaire_au_prix_plein()
    {
        var f = new Faux();
        f.Ouvertes.Add(InstanceOuverte(joursLimite: 2));
        var droits = new DroitsFactices(["caisse.vendre", "caisse.vendre_sans_ordonnance"]);
        var (cas, ventes) = CaisseReprise(f, droits);
        Assert.Equal("ordonnance", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Reprise(false, avecOrdonnance: false), Vendeur, "Caisse 1"))).Champ);
        f.Ouvertes[0] = InstanceOuverte(joursLimite: -1);
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.ExecuterAsync(Reprise(false, avecOrdonnance: false), Vendeur, "Caisse 1"));
        Assert.Null(ventes.Recu);
        var (titulaire, ventes2) = CaisseReprise(f, new DroitsFactices(["caisse.vendre", "caisse.vendre_sans_ordonnance"]) { Titulaire = true });
        await titulaire.ExecuterAsync(Reprise(false, avecOrdonnance: false), Vendeur, "Caisse 1");
        Assert.Equal(RegleInstance.VendueSansOrdonnance, ventes2.Recu!.RepriseInstance!.Statut);
        Assert.Contains(ventes2.Recu.Journaux!, x => x.Action == Encaisser.ActionInstanceVendueSansOrdonnance);
    }

    [Fact]
    public async Task Reprise_refusee_si_le_panier_ne_correspond_pas_a_l_instance()
    {
        var f = new Faux();
        f.Ouvertes.Add(InstanceOuverte(joursAvantPrise: 0));
        var (cas, ventes) = CaisseReprise(f, new DroitsFactices(["caisse.vendre", Permissions.CaisseVenteInstance]));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Reprise(false, quantite: 2), Vendeur, "Caisse 1"));
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Reprise(false, ligneInstance: 999), Vendeur, "Caisse 1"));
        // Boîte d'instance sans instance reprise, ou instance d'un autre patient
        await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Reprise(false) with { RepriseInstanceId = null }, Vendeur, "Caisse 1"));
        Assert.Equal("patient", (await Assert.ThrowsAsync<RegleMetierException>(() => cas.ExecuterAsync(Reprise(false) with { PatientId = 12 }, Vendeur, "Caisse 1"))).Champ);
        Assert.Null(ventes.Recu);
    }

    /// <summary>
    /// Correction du 2026-12-11 (relecture des lots 3 et 5) : le panier d'une vente reprise de l'attente pris en instance transmet la vente
    /// en attente et le poste à l'écriture, qui la supprime dans la même transaction ; sans poste, refus (comme l'encaissement).
    /// </summary>
    [Fact]
    public async Task Prise_d_une_vente_reprise_de_l_attente_transmise_avec_le_poste()
    {
        var f = new Faux();
        await Prise(f, Permissions.CaisseVenteInstance).ExecuterAsync(Saisie() with { RepriseAttenteId = 31, Poste = " CAISSE-1 " }, Vendeur);
        Assert.Equal((31L, "CAISSE-1"), (f.Prise!.RepriseAttenteId!.Value, f.Prise.Poste!));
        Assert.Equal(31L, f.Journal!.Details["vente_attente_reprise"]);

        var sansPoste = new Faux();
        await Assert.ThrowsAsync<RegleMetierException>(() =>
            Prise(sansPoste, Permissions.CaisseVenteInstance).ExecuterAsync(Saisie() with { RepriseAttenteId = 31 }, Vendeur));
        Assert.Null(sansPoste.Prise);
        // Prise ordinaire : ni vente en attente ni poste exigé
        var ordinaire = new Faux();
        await Prise(ordinaire, Permissions.CaisseVenteInstance).ExecuterAsync(Saisie(), Vendeur);
        Assert.Null(ordinaire.Prise!.RepriseAttenteId);
    }
}
