using System.Security.Cryptography;
using System.Text;
using Pharma.Application.Administration;
using Pharma.Application.Commun;
using Pharma.Application.Ordonnances;
using Pharma.Application.Patients;
using Pharma.Application.ProtectionDonnees;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Loi 25-11, second volet au poste (script 253) : carnet des opérations et son extrait pour l'ANPDP (empreinte SHA-256, extrait inscrit),
/// inventaire des violations (ajout seul, notification sous 5 jours), traces des médecins, des scans, des documents nominatifs, avertissement
/// sur l'hébergement du serveur d'e-mail.
/// </summary>
public class ProtectionDonneesTests
{
    private const long Titulaire = 1;
    private static readonly DateOnly Jour = new(2026, 12, 14);

    private sealed class JournalMotifs : IJournal
    {
        public List<(string Action, string? Table, long? Id, string? Motif, IReadOnlyDictionary<string, object?> Details)> Ecrits { get; } = [];
        public Task EcrireAsync(long u, string action, string? t, long? id, IReadOnlyDictionary<string, object?> d, string? p, CancellationToken ct = default) =>
            EcrireAvecMotifAsync(u, action, t, id, d, p, null, ct);
        public Task EcrireAvecMotifAsync(long u, string action, string? t, long? id, IReadOnlyDictionary<string, object?> d, string? p, string? motif,
            CancellationToken ct = default)
        {
            Ecrits.Add((action, t, id, motif, d));
            return Task.CompletedTask;
        }
        public Task EcrireSansUtilisateurAsync(string action, string? t, long? id, IReadOnlyDictionary<string, object?> d, CancellationToken ct = default) =>
            EcrireAvecMotifAsync(0, action, t, id, d, null, null, ct);
    }

    private sealed class Lecture(int total) : ICarnetLecture
    {
        public FiltreCarnet? Filtre { get; private set; }
        private static LigneCarnet Ligne(int i) => new("journal", i, new DateTime(2026, 12, 1, 8, 0, 0, DateTimeKind.Utc).AddMinutes(i), 3, "Amina", "patient_fiche_ouverte",
            "patient", 42, "delivrance", "Délivrance", null, "CAISSE-1", "interne", "Interne à l’officine", "{\"contexte\": \"caisse\", \"nom\": \"Benali\"}");
        public Task<Page<LigneCarnet>> PageAsync(FiltreCarnet filtre, DemandePage page, CancellationToken ct = default)
        {
            Filtre = filtre;
            return Task.FromResult(new Page<LigneCarnet>([Ligne(1)], total, page.Page, page.Taille));
        }
        public Task<int> CompterAsync(FiltreCarnet filtre, CancellationToken ct = default) => Task.FromResult(total);
        public Task<IReadOnlyList<LigneCarnet>> ToutesAsync(FiltreCarnet filtre, int max, CancellationToken ct = default) =>
            Task.FromResult<IReadOnlyList<LigneCarnet>>(Enumerable.Range(1, Math.Min(total, max)).Select(Ligne).ToList());
        public Task<ReferentielCarnet> ReferentielAsync(CancellationToken ct = default) => Task.FromResult(new ReferentielCarnet([], [], []));
    }

    private sealed class Pdf : IDocumentsCarnet
    {
        public byte[] ExtraitCarnet(ContenuExtraitCarnet contenu) => [0x25, 0x50, 0x44, 0x46, (byte)contenu.Lignes.Count];
    }

    private sealed class Pharmacie : IPharmacie
    {
        public Task<IdentitePharmacie> LireAsync(CancellationToken ct = default) => Task.FromResult(new IdentitePharmacie("Pharmacie du Centre", null, null, null, null, null, "fr"));
        public Task EnregistrerAsync(IdentitePharmacie identite, CancellationToken ct = default) => Task.CompletedTask;
    }

    private static (CarnetDesOperations Carnet, JournalMotifs Journal) Carnet(int total, params string[] droits)
    {
        var journal = new JournalMotifs();
        return (new CarnetDesOperations(new Lecture(total), new Pdf(), new Pharmacie(), new DroitsFactices(droits), journal,
            new TraceConsultation(journal, new AntiDoublonTraces()), new HorlogeFixe(Jour)), journal);
    }

    private static FiltreCarnet Periode() => new(new DateOnly(2026, 12, 1), Jour, null, null, null, null);

    [Fact]
    public async Task Le_carnet_exige_le_droit_protection_des_donnees()
    {
        var (carnet, journal) = Carnet(3, Permissions.CaisseVendre);
        await Assert.ThrowsAsync<DroitRefuseException>(() => carnet.PageAsync(Periode(), new DemandePage(1, 25), Titulaire));
        await Assert.ThrowsAsync<DroitRefuseException>(() => carnet.ExtraireAsync(Periode(), "csv", Titulaire, null));
        Assert.Empty(journal.Ecrits);
    }

    [Fact]
    public async Task La_lecture_du_carnet_est_elle_meme_tracee_avec_ses_filtres_fermes()
    {
        var (carnet, journal) = Carnet(3, Permissions.ProtectionDonnees);
        await carnet.PageAsync(Periode() with { Motif = " Delivrance ", Destinataire = "central" }, new DemandePage(1, 25), Titulaire);
        var e = Assert.Single(journal.Ecrits);
        Assert.Equal(ActionsCarnet.CarnetConsulte, e.Action);
        Assert.Equal(MotifsCarnet.ProtectionDonnees, e.Motif);
        Assert.Equal("delivrance", e.Details["filtre_motif"]);
        Assert.Equal("central", e.Details["filtre_destinataire"]);
        Assert.False(e.Details.ContainsKey("destinataire"));   // le destinataire d'une consultation reste « interne »
    }

    [Fact]
    public async Task L_extrait_csv_porte_son_empreinte_et_est_inscrit_au_carnet_sans_les_details()
    {
        var (carnet, journal) = Carnet(3, Permissions.ProtectionDonnees);
        var x = await carnet.ExtraireAsync(Periode(), "csv", Titulaire, "Titulaire");

        Assert.Equal(Convert.ToHexString(SHA256.HashData(x.Contenu)).ToLowerInvariant(), x.Empreinte);
        Assert.Equal(64, x.Empreinte.Length);
        Assert.Equal(3, x.Lignes);
        var texte = Encoding.UTF8.GetString(x.Contenu);
        Assert.StartsWith("﻿Date et heure;", texte);
        Assert.DoesNotContain("Benali", texte);                 // minimisation : les détails ne sortent pas
        Assert.Contains("patient n° 42", texte);
        var e = Assert.Single(journal.Ecrits);
        Assert.Equal(ActionsCarnet.CarnetExtrait, e.Action);
        Assert.Equal(x.Empreinte, e.Details["empreinte_sha256"]);
        Assert.Equal("anpdp", e.Details["destinataire"]);
        Assert.Equal(3, e.Details["lignes"]);
    }

    [Fact]
    public async Task L_extrait_pdf_passe_par_le_document()
    {
        var (carnet, _) = Carnet(2, Permissions.ProtectionDonnees);
        var x = await carnet.ExtraireAsync(Periode(), "PDF", Titulaire, null);
        Assert.Equal("application/pdf", x.TypeContenu);
        Assert.Equal("carnet_operations_20261201_20261214.pdf", x.NomFichier);
    }

    [Theory]
    [InlineData("xls", null, null, null)]
    [InlineData("csv", null, "2026-12-14", "du")]
    [InlineData("csv", "2025-12-01", "2026-12-14", "au")]       // plus d'un an
    [InlineData("csv", "2026-12-14", "2026-12-01", "au")]       // fin avant le début
    public async Task L_extrait_demande_un_format_et_une_periode_bornee(string format, string? du, string? au, string? champ)
    {
        var (carnet, journal) = Carnet(3, Permissions.ProtectionDonnees);
        var f = new FiltreCarnet(du is null ? null : DateOnly.Parse(du), au is null ? null : DateOnly.Parse(au), null, null, null, null);
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => carnet.ExtraireAsync(f, format, Titulaire, null));
        Assert.Equal(champ, ex.Champ);
        Assert.Empty(journal.Ecrits);
    }

    [Fact]
    public async Task Un_extrait_trop_gros_est_refuse_avant_d_etre_fabrique()
    {
        var (carnet, journal) = Carnet(CarnetDesOperations.LignesMaxPdf + 1, Permissions.ProtectionDonnees);
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => carnet.ExtraireAsync(Periode(), "pdf", Titulaire, null));
        Assert.Contains("CSV", ex.Message);
        Assert.Empty(journal.Ecrits);
    }

    [Fact]
    public void Le_csv_neutralise_les_formules_de_tableur()
    {
        var l = new LigneCarnet("journal", 1, DateTime.UtcNow, null, "=HYPERLINK(1)", "export_nominatif", null, null, "non_classe", "Non classé", "+motif", null,
            "interne", "Interne", null);
        var texte = Encoding.UTF8.GetString(CarnetDesOperations.Csv([l]));
        Assert.Contains("'=HYPERLINK(1)", texte);
        Assert.Contains("'+motif", texte);
    }

    [Fact]
    public void Une_transmission_au_central_montre_son_lot_et_ses_lignes()
    {
        var l = new LigneCarnet("transmission", 12, DateTime.UtcNow, null, null, "transmission_central", "sync_lot", 12, "transmission_central", "Transmission",
            null, null, "central", "Serveur central", "{\"lot\": 12, \"lignes\": 340}");
        Assert.Equal("lot n° 12 (340 lignes)", CarnetDesOperations.Objet(l));
    }

    // ---- Violations de données ----

    private sealed class Violations : IViolationsDonnees
    {
        public List<(long Id, SaisieViolation S)> Inscrites { get; } = [];
        public List<(long Violation, string Type, DateOnly Le, string? Texte)> Suivis { get; } = [];
        public Task<long> InscrireAsync(SaisieViolation saisie, long utilisateurId, CancellationToken ct = default)
        {
            Inscrites.Add((Inscrites.Count + 1, saisie));
            return Task.FromResult((long)Inscrites.Count);
        }
        public Task<long> AjouterSuiviAsync(long violationId, string type, DateOnly le, string? texte, string? reference, long utilisateurId, CancellationToken ct = default)
        {
            Suivis.Add((violationId, type, le, texte));
            return Task.FromResult((long)Suivis.Count);
        }
        public Task<ViolationDonnees?> LireAsync(long id, DateOnly aujourdhui, CancellationToken ct = default)
        {
            if (Inscrites.FirstOrDefault(i => i.Id == id) is not { S: { } s }) return Task.FromResult<ViolationDonnees?>(null);
            var jour = DateOnly.FromDateTime(s.DecouverteLe!.Value.ToLocalTime());
            var echeance = RegleViolationsDonnees.EcheanceNotification(jour);
            DateOnly? notifiee = Suivis.Where(x => x.Violation == id && x.Type == "notification_anpdp").Select(x => (DateOnly?)x.Le).FirstOrDefault();
            DateOnly? close = Suivis.Where(x => x.Violation == id && x.Type == "cloture").Select(x => (DateOnly?)x.Le).FirstOrDefault();
            return Task.FromResult<ViolationDonnees?>(new ViolationDonnees(id, s.DecouverteLe!.Value, s.SurvenueLe, s.Origine!, s.Nature!, s.Description!, s.DonneesTouchees!,
                s.PersonnesTouchees!, s.NombrePersonnes, s.Consequences, s.Mesures!, DateTime.UtcNow, "Titulaire", echeance, notifiee, null, null, close, 0,
                RegleViolationsDonnees.EtatNotification(notifiee is not null, echeance, aujourdhui), RegleViolationsDonnees.JoursRestants(echeance, aujourdhui)));
        }
        public Task<Page<ViolationDonnees>> PageAsync(FiltreViolations filtre, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<ViolationDonnees>([], 0, page.Page, page.Taille));
        public Task<IReadOnlyList<SuiviViolation>> SuivisAsync(long violationId, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<SuiviViolation>>([]);
        public Task<CompteursViolations> CompterAsync(DateOnly aujourdhui, CancellationToken ct = default) => Task.FromResult(new CompteursViolations(0, 0));
    }

    private static (InventaireViolations Cas, Violations Depot, JournalMotifs Journal) Inventaire(params string[] droits)
    {
        var (depot, journal) = (new Violations(), new JournalMotifs());
        return (new InventaireViolations(depot, new DroitsFactices(droits), journal, new TraceConsultation(journal, new AntiDoublonTraces()), new HorlogeFixe(Jour)),
            depot, journal);
    }

    private static SaisieViolation Saisie(DateTime? decouverte = null) => new(decouverte ?? new DateTime(2026, 12, 13, 15, 0, 0, DateTimeKind.Utc), null,
        "officine", "confidentialite", "Clé USB de sauvegarde perdue", "Noms et téléphones des patients", "Patients", 120, null, "Mots de passe changés");

    [Fact]
    public async Task Une_violation_s_inscrit_avec_un_journal_sans_les_descriptions()
    {
        var (cas, depot, journal) = Inventaire(Permissions.ProtectionDonnees);
        var id = await cas.InscrireAsync(Saisie(), Titulaire);
        Assert.Equal(1, id);
        Assert.Single(depot.Inscrites);
        var e = Assert.Single(journal.Ecrits);
        Assert.Equal(InventaireViolations.ActionInscrite, e.Action);
        Assert.Equal("confidentialite", e.Details["nature"]);
        Assert.DoesNotContain(e.Details.Values, v => v is string s && s.Contains("USB"));
    }

    [Fact]
    public async Task L_inscription_exige_le_droit()
    {
        var (cas, depot, _) = Inventaire(Permissions.CaisseVendre);
        await Assert.ThrowsAsync<DroitRefuseException>(() => cas.InscrireAsync(Saisie(), Titulaire));
        Assert.Empty(depot.Inscrites);
    }

    [Theory]
    [InlineData("decouverte_le")]
    [InlineData("nature")]
    [InlineData("origine")]
    [InlineData("description")]
    [InlineData("mesures")]
    [InlineData("survenue_le")]
    public async Task Une_saisie_incomplete_est_refusee_sur_son_champ(string champ)
    {
        var (cas, depot, _) = Inventaire(Permissions.ProtectionDonnees);
        var s = Saisie();
        s = champ switch
        {
            "decouverte_le" => s with { DecouverteLe = new DateTime(2026, 12, 20, 9, 0, 0, DateTimeKind.Utc) },   // dans le futur
            "nature" => s with { Nature = "autre" },
            "origine" => s with { Origine = null },
            "description" => s with { Description = "  " },
            "mesures" => s with { Mesures = null },
            _ => s with { SurvenueLe = new DateOnly(2026, 12, 14) }                                               // après la découverte
        };
        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => cas.InscrireAsync(s, Titulaire));
        Assert.Equal(champ, ex.Champ);
        Assert.Empty(depot.Inscrites);
    }

    [Fact]
    public async Task La_cloture_vient_apres_la_notification_et_une_mesure_se_decrit()
    {
        var (cas, depot, journal) = Inventaire(Permissions.ProtectionDonnees);
        var id = await cas.InscrireAsync(Saisie(), Titulaire);

        var ex = await Assert.ThrowsAsync<RegleMetierException>(() => cas.AjouterSuiviAsync(id, "cloture", Jour, null, null, Titulaire));
        Assert.Equal("type", ex.Champ);
        ex = await Assert.ThrowsAsync<RegleMetierException>(() => cas.AjouterSuiviAsync(id, "mesure", Jour, " ", null, Titulaire));
        Assert.Equal("texte", ex.Champ);
        ex = await Assert.ThrowsAsync<RegleMetierException>(() => cas.AjouterSuiviAsync(id, "notification_anpdp", Jour.AddDays(1), null, null, Titulaire));
        Assert.Equal("le", ex.Champ);

        await cas.AjouterSuiviAsync(id, "notification_anpdp", Jour, null, "ANPDP-2026-17", Titulaire);
        await cas.AjouterSuiviAsync(id, "cloture", Jour, null, null, Titulaire);
        ex = await Assert.ThrowsAsync<RegleMetierException>(() => cas.AjouterSuiviAsync(id, "mesure", Jour, "encore", null, Titulaire));
        Assert.Contains("close", ex.Message);
        Assert.Equal(2, depot.Suivis.Count);
        Assert.Equal(false, journal.Ecrits.Single(e => e.Action == InventaireViolations.ActionSuivi && (string?)e.Details["type"] == "notification_anpdp").Details["hors_delai"]);
    }

    [Fact]
    public async Task Une_notification_apres_cinq_jours_est_marquee_hors_delai()
    {
        var (cas, _, journal) = Inventaire(Permissions.ProtectionDonnees);
        var id = await cas.InscrireAsync(Saisie(new DateTime(2026, 12, 1, 9, 0, 0, DateTimeKind.Utc)), Titulaire);
        await cas.AjouterSuiviAsync(id, "notification_anpdp", Jour, null, null, Titulaire);
        Assert.Equal(true, journal.Ecrits.Last().Details["hors_delai"]);
    }

    // ---- Traces du second volet ----

    private sealed class Medecins : IMedecins
    {
        public Task<IReadOnlyList<Medecin>> RechercherAsync(string texte, int limite, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<Medecin>>([]);
        public Task<long> CreerAsync(Medecin medecin, CancellationToken ct = default) => Task.FromResult(77L);
        public Task<bool> ModifierAsync(Medecin medecin, CancellationToken ct = default) => Task.FromResult(true);
    }

    [Fact]
    public async Task La_creation_d_un_medecin_est_inscrite_sans_son_nom()
    {
        var journal = new JournalMotifs();
        var id = await new CreerMedecin(new Medecins(), journal).ExecuterAsync(new SaisieMedecin("Dr Hamdi", null, Wilaya: "16"), 5);
        Assert.Equal(77, id);
        var e = Assert.Single(journal.Ecrits);
        Assert.Equal(ActionsCarnet.MedecinCree, e.Action);
        Assert.Equal(77, e.Id);
        Assert.Equal("16", e.Details["wilaya"]);
        Assert.DoesNotContain(e.Details.Values, v => v is string s && s.Contains("Hamdi"));
    }

    private sealed class Stockage : IStockageOrdonnances
    {
        public Task<string> EnregistrerAsync(byte[] contenu, string extension, CancellationToken ct = default) => Task.FromResult($"abc.{extension}");
        public bool Existe(string jeton) => true;
    }

    [Fact]
    public async Task Un_scan_d_ordonnance_est_inscrit_avec_son_format_seulement()
    {
        var journal = new JournalMotifs();
        byte[] png = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A, 0, 0];
        await new EnregistrerScanOrdonnance(new Stockage(), journal).ExecuterAsync(png, 5);
        var e = Assert.Single(journal.Ecrits);
        Assert.Equal(ActionsCarnet.OrdonnanceScannee, e.Action);
        Assert.Equal("png", e.Details["format"]);
        Assert.False(e.Details.ContainsKey("reference"));
    }

    private sealed class LectureJournal(bool existe) : IJournalLecture
    {
        public Task<IReadOnlyList<EntreeJournal>> DernieresAsync(int nombre, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<EntreeJournal>>([]);
        public Task<Page<EntreeJournal>> PageAsync(FiltreJournal filtre, DemandePage page, CancellationToken ct = default) =>
            Task.FromResult(new Page<EntreeJournal>([], 0, 1, 25));
        public Task<bool> ExisteAsync(string action, string tableCible, long enregistrementId, CancellationToken ct = default) => Task.FromResult(existe);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Chaque_edition_d_un_document_nominatif_est_inscrite_et_la_reimpression_signalee(bool deja)
    {
        var journal = new JournalMotifs();
        await new TraceDocumentNominatif(journal, new LectureJournal(deja)).NoterAsync(5, "ticket", "vente", 9, 1200);
        var e = Assert.Single(journal.Ecrits);
        Assert.Equal(ActionsCarnet.ExportNominatif, e.Action);
        Assert.Equal(("vente", 9L), (e.Table, e.Id!.Value));
        Assert.Equal(deja, e.Details["reimpression"]);
        await Assert.ThrowsAsync<ArgumentException>(() => new TraceDocumentNominatif(journal, new LectureJournal(false)).NoterAsync(5, "inconnu", "vente", 9, 0));
    }

    [Theory]
    [InlineData(null, "aucun")]
    [InlineData("  ", "aucun")]
    [InlineData("smtp.djaweb.dz", "domaine_dz")]
    [InlineData("SMTP.Exemple.DZ.", "domaine_dz")]
    [InlineData("smtp.gmail.com", "hors_dz")]
    [InlineData("192.168.1.10", "hors_dz")]
    [InlineData("mail.dz.example.com", "hors_dz")]
    public void L_hebergement_du_serveur_d_e_mail_est_signale_sans_rien_bloquer(string? serveur, string attendu) =>
        Assert.Equal(attendu, HebergementCourriel.Evaluer(serveur));

    [Fact]
    public void Les_compteurs_de_violations_ne_vont_qu_au_droit_protection_des_donnees()
    {
        var bruts = CompteursBarre.Rien with { ViolationsEnRetard = 1, ViolationsANotifier = 2 };
        var sans = RegleCompteursBarre.Filtrer(bruts, [Permissions.CaisseVendre], titulaire: true);
        Assert.Equal((0, 0), (sans.ViolationsEnRetard, sans.ViolationsANotifier));
        var avec = RegleCompteursBarre.Filtrer(bruts, [Permissions.ProtectionDonnees], titulaire: false);
        Assert.Equal((1, 2), (avec.ViolationsEnRetard, avec.ViolationsANotifier));
    }
}
