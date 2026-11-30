using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.SecondServeur;
using Pharma.Domain.Notifications;

namespace Pharma.Application.Tests;

/// <summary>Correctifs de la revue de code (2026-11-30), constats restants : doublures seulement, aucune base.</summary>
public class RevueConstatsRestantsTests
{
    private sealed class Horloge(DateTime t) : IHorloge
    {
        public DateTime MaintenantUtc => t;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(t);
    }

    private static Destinataire Dest(long id, params TypeNotification[] types) =>
        new(id, $"Destinataire {id}", $"d{id}@pharmacie.dz", "0661000000", true, true, types.ToHashSet(), true, true);

    // ---- n° 8 : alertes du sujet « second_serveur » sans verrou, route non 2xx quand rien n'est parti ----

    [Fact]
    public async Task Revue8_les_alertes_du_2e_serveur_passent_par_la_source_sans_verrou()
    {
        var verrouille = new NotificationsEnMemoire { Destinataires = { Dest(1, TypeNotification.SecondServeur) } };
        var libre = new NotificationsEnMemoire { Destinataires = { Dest(1, TypeNotification.SecondServeur) } };
        var signalees = new AlertesNonEnvoyeesEnMemoire();
        var alertes = new AlertesTitulaire(verrouille, new NotificationService(verrouille), null, null,
            new NotificationsSansVerrou(libre, signalees));

        var n = await alertes.SecondServeurMisEnFileAsync("Serveur écarté", "Détail", "Ecarte");

        Assert.True(n > 0);
        Assert.Empty(verrouille.Ajoutes);
        Assert.NotEmpty(libre.Ajoutes);
        // Les autres sujets restent sur la source de la portée
        await alertes.SynchronisationAsync("Retard", "Détail", "Retard");
        Assert.DoesNotContain(libre.Ajoutes, m => m.Type == TypeNotification.Synchronisation);
    }

    [Fact]
    public async Task Revue8_sans_destinataire_l_alerte_est_signalee_sans_verrou_et_compte_zero()
    {
        var libre = new NotificationsEnMemoire();
        var signalees = new AlertesNonEnvoyeesEnMemoire();
        var portee = new AlertesNonEnvoyeesEnMemoire();
        var alertes = new AlertesTitulaire(libre, new NotificationService(libre), portee, null, new NotificationsSansVerrou(libre, signalees));

        Assert.Equal(0, await alertes.SecondServeurMisEnFileAsync("Serveur écarté", "Détail", "Ecarte"));
        Assert.Single(signalees.Notees);
        Assert.Empty(portee.Notees);
    }

    [Fact]
    public async Task Revue8_rien_de_mis_en_file_rend_non_mise_en_file_et_libere_la_limite_horaire()
    {
        var depot = new NotificationsEnMemoire();
        var recevoir = new RecevoirAlerteInterServeurs(new AlertesTitulaire(depot, new NotificationService(depot)),
            new LimiteAlertesHoraire(new Horloge(new DateTime(2026, 11, 30, 10, 0, 0, DateTimeKind.Utc))));

        Assert.Equal(IssueAlerteRecue.NonMiseEnFile, await recevoir.ExecuterAsync("promotion_manuelle_necessaire", null, "x"));
        // Un abonné ajouté : le nouvel essai passe aussitôt (la limite horaire n'a pas été consommée)
        depot.Destinataires.Add(Dest(1, TypeNotification.SecondServeur));
        Assert.Equal(IssueAlerteRecue.Acceptee, await recevoir.ExecuterAsync("promotion_manuelle_necessaire", null, "x"));
        Assert.Equal(IssueAlerteRecue.Limitee, await recevoir.ExecuterAsync("promotion_manuelle_necessaire", null, "x"));
    }

    // ---- n° 110 : valeurs passées en variables psql, jamais collées dans le texte SQL ----

    [Fact]
    public void Revue110_variables_psql_echappees_et_sql_inchange()
    {
        var entree = Pharma.Outils.OutilsPostgres.EntreeAvecVariables("SELECT count(*) FROM pg_database WHERE datname = :'base'",
            new Dictionary<string, string> { ["base"] = "x'; DROP DATABASE y; --\\" });
        var lignes = entree.Split('\n');
        Assert.Equal("\\set base 'x''; DROP DATABASE y; --\\\\'", lignes[0]);
        Assert.Equal("SELECT count(*) FROM pg_database WHERE datname = :'base'", lignes[1]);
    }

    // ---- n° 46 : bascule manuelle refusée tant que le récepteur WAL voit le principal, ou sur une adresse qui n'est pas la sienne ----

    [Fact]
    public void Revue46_recepteur_wal_en_reception_ou_adresse_differente_refuse_la_bascule()
    {
        static string? Refus(params string[] champs) => Pharma.Outils.BasculerSecondServeur.RefusRecepteur("192.168.1.10", champs);
        Assert.Contains("reçoit encore", Refus("streaming", "192.168.1.10", "1", ""));
        Assert.Contains("il y a 12 s", Refus("", "", "12", ""));
        // Adresse identique : aucun refus
        Assert.Null(Refus("", "", "", "user=pharma_replication host=192.168.1.10 port=5432"));
        Assert.Contains("n'est pas l'adresse du principal", Pharma.Outils.BasculerSecondServeur.RefusRecepteur("192.168.1.100", ["", "", "", "host=192.168.1.10 port=5432"]));
        Assert.Null(Refus("29/11/2026 20:00:00"));   // réponse illisible : rien n'est déduit
        Assert.Null(Refus("", "serveur1.local", "", "host=serveur1.local"));   // nom d'hôte : non comparé
    }

    // ---- n° 42 : un repli du contrôle de santé sur HTTP n'est jamais un succès complet ----

    [Fact]
    public void Revue42_seul_http_a_repondu_avertissement_https()
    {
        Assert.Null(Pharma.Outils.ServicesWindows.AvertissementHttps((200, "https://localhost:5443/api/healthcheck")));
        Assert.Contains("5443", Pharma.Outils.ServicesWindows.AvertissementHttps((200, "http://localhost:5080/api/healthcheck")));
        Assert.Null(Pharma.Outils.ServicesWindows.AvertissementHttps(null));
    }

    // ---- n° 33 : sortie partielle d'un lot suivi à la boîte : scan exigé ----

    private static readonly Pharma.Application.Stock.LotEnStock Lot5 =
        new(1, 1, "DOLIPRANE", "L1", new DateOnly(2027, 1, 1), 5, false, false, 5);
    private static readonly IReadOnlyList<Pharma.Application.Achats.BoiteEnStock> Boites5 =
        [new(11, "S1"), new(12, "S2"), new(13, "S3"), new(14, "S4"), new(15, "S5")];

    [Fact]
    public void Revue33_sortie_partielle_sans_scan_refusee_avec_scan_la_boite_designee()
    {
        var e = Assert.Throws<Pharma.Domain.Commun.RegleMetierException>(() => Pharma.Application.Stock.DeclarerSortieStock.BoitesScannees(Lot5, 1, null, Boites5));
        Assert.Equal("boites_sortie", e.Champ);
        Assert.Equal([14L], Pharma.Application.Stock.DeclarerSortieStock.BoitesScannees(Lot5, 1, ["S4"], Boites5));
        // Boîte d'un autre lot, ou scannée deux fois : refus
        Assert.Throws<Pharma.Domain.Commun.RegleMetierException>(() => Pharma.Application.Stock.DeclarerSortieStock.BoitesScannees(Lot5, 1, ["X9"], Boites5));
        Assert.Throws<Pharma.Domain.Commun.RegleMetierException>(() => Pharma.Application.Stock.DeclarerSortieStock.BoitesScannees(Lot5, 2, ["S4", "S4"], Boites5));
    }

    [Fact]
    public void Revue33_sortie_de_tout_le_lot_ou_boites_sans_identite_sans_scan()
    {
        Assert.Null(Pharma.Application.Stock.DeclarerSortieStock.BoitesScannees(Lot5, 5, null, Boites5));
        // Lot de 5 dont 2 identifiées : 3 boîtes sorties peuvent être les 3 sans identité ; 4 exigent 1 scan
        var lot = Lot5 with { BoitesIdentifiees = 2 };
        IReadOnlyList<Pharma.Application.Achats.BoiteEnStock> deux = [new(11, "S1"), new(12, "S2")];
        Assert.Empty(Pharma.Application.Stock.DeclarerSortieStock.BoitesScannees(lot, 3, null, deux)!);
        Assert.Throws<Pharma.Domain.Commun.RegleMetierException>(() => Pharma.Application.Stock.DeclarerSortieStock.BoitesScannees(lot, 4, null, deux));
        Assert.Equal([12L], Pharma.Application.Stock.DeclarerSortieStock.BoitesScannees(lot, 4, ["S2"], deux));
    }

    // ---- n° 70 : séparateur décimal du profil refusé pour une source qui rend déjà des nombres invariants (xlsx, ODBC) ----

    private sealed class SourceNombresInvariants(Pharma.Application.Reprise.ISourceReprise source, bool texte) : Pharma.Application.Reprise.ISourceReprise
    {
        public Task<IReadOnlyList<Pharma.Application.Reprise.SourceDisponible>> SourcesAsync(string? dossier, CancellationToken ct = default) => source.SourcesAsync(dossier, ct);
        public IReadOnlyList<string> Pilotes() => source.Pilotes();
        public Task<Pharma.Application.Reprise.InfoSource> TesterAsync(string chaine, CancellationToken ct = default) => source.TesterAsync(chaine, ct);
        public Task<IReadOnlyList<Pharma.Domain.Reprise.TableSource>> ScannerAsync(string chaine, int exemples, CancellationToken ct = default) => source.ScannerAsync(chaine, exemples, ct);
        public IAsyncEnumerable<string?[]> LireAsync(string chaine, string table, IReadOnlyList<string> colonnes, CancellationToken ct = default) => source.LireAsync(chaine, table, colonnes, ct);
        public bool NombresEnTexte(string chaine) => texte;
    }

    private static Task<Pharma.Application.Reprise.ResultatExtraction> Extraire(bool nombresEnTexte, Pharma.Domain.Reprise.SeparateurDecimal separateur, TransitEspion import) =>
        new Pharma.Application.Reprise.ExtraireReprise(new SourceNombresInvariants(new SourceValeurs(["A1", "DOLIPRANE", "245.5"]), nombresEnTexte), import,
                new Pharma.Application.SuperAdmin.SuperAdminCourant
                {
                    Identifiant = "admin.pharma",
                    Validation = new Pharma.Application.SuperAdmin.ValidationAcceptee(Pharma.Application.SuperAdmin.ActionsSuperAdmin.RepriseExtraire, "SMS", "06•••••512")
                }, new JournalEspion())
            .ExecuterAsync("x", "Logiciel A", [new(Pharma.Domain.Reprise.CibleReprise.Produits, "Feuil1",
                new Dictionary<string, string> { ["ref_source"] = "C", ["nom"] = "N", ["prix_vente"] = "PV" })],
                new Pharma.Domain.Reprise.TransformationsReprise(separateur, null, new Dictionary<string, string>()), "Logiciel A", 1);

    [Fact]
    public async Task Revue70_virgule_refusee_pour_un_classeur_ou_une_base_ODBC_avant_toute_lecture()
    {
        var import = new TransitEspion();
        var e = await Assert.ThrowsAsync<Pharma.Domain.Commun.RegleMetierException>(() => Extraire(false, Pharma.Domain.Reprise.SeparateurDecimal.Virgule, import));
        Assert.Contains("auto", e.Message, StringComparison.Ordinal);
        Assert.Empty(import.Inserts);
    }

    [Fact]
    public async Task Revue70_auto_garde_le_nombre_invariant_et_la_virgule_reste_permise_pour_un_CSV()
    {
        var import = new TransitEspion();
        await Extraire(false, Pharma.Domain.Reprise.SeparateurDecimal.Auto, import);
        Assert.Equal("245.5", import.Inserts[0].Lignes[0][2]);

        var csv = new TransitEspion();
        await Extraire(true, Pharma.Domain.Reprise.SeparateurDecimal.Virgule, csv);
        Assert.Equal("2455", csv.Inserts[0].Lignes[0][2]);   // comportement voulu pour un CSV écrit « 2.455 » (milliers)
    }

    // ---- n° 81 : réception gardée en mémoire sur le poste quand la mise en attente n'est pas sûre ----

    [Fact]
    public async Task Revue81_saisie_gardee_sans_envoi_rendue_une_seule_fois()
    {
        var g = new Pharma.Desktop.Services.SaisieGardee<string>();
        g.Garder("réception 40 lignes", null);
        Assert.True(g.EnAttente);
        Assert.Equal(("réception 40 lignes", (long?)null), await g.ReprendreAsync());
        Assert.False(g.EnAttente);
        Assert.Equal(((string?)null, (long?)null), await g.ReprendreAsync());
    }

    [Fact]
    public async Task Revue81_envoi_echoue_la_saisie_est_rendue_envoi_reussi_rien_n_est_double()
    {
        var g = new Pharma.Desktop.Services.SaisieGardee<string>();
        g.Garder("A", Task.FromResult<(long?, string?)>((null, "Serveur injoignable")));
        Assert.Equal("A", (await g.ReprendreAsync()).Saisie);

        g.Garder("B", Task.FromResult<(long?, string?)>((42, null)));
        var (saisie, attente) = await g.ReprendreAsync();
        Assert.Null(saisie);
        Assert.Equal(42, attente);

        g.Garder("C", Task.FromException<(long?, string?)>(new HttpRequestException("coupure")));
        Assert.Equal("C", (await g.ReprendreAsync()).Saisie);
    }

    // ---- n° 89 : un document refusé définitivement par la GED ne bloque plus l'envoi des suivants ----

    [Fact]
    public async Task Revue89_refus_definitif_mis_de_cote_la_suite_continue_panne_arrete()
    {
        var racine = Path.Combine(Path.GetTempPath(), "pharma_revue89_" + Guid.NewGuid().ToString("N"));
        var dossier = Path.Combine(racine, "Rapports");
        var refuses = Path.Combine(racine, "Refusés", "Rapports");
        Directory.CreateDirectory(dossier);
        try
        {
            File.WriteAllBytes(Path.Combine(dossier, "a_gros.pdf"), [1]);
            File.WriteAllBytes(Path.Combine(dossier, "b_rapport.pdf"), [2]);
            File.WriteAllBytes(Path.Combine(dossier, "c_cloture.pdf"), [3]);
            var (envoyes, ecartes, panne) = await Pharma.Desktop.Services.EnvoiDocumentsDiffere.EnvoyerDossierAsync(dossier, refuses, (nom, _) =>
                Task.FromResult<(string?, bool)>(nom == "a_gros.pdf" ? ("Document trop volumineux (au plus 30 Mo).", true) : (null, false)));

            Assert.False(panne);
            Assert.Equal(2, envoyes);
            Assert.Single(ecartes);
            Assert.True(File.Exists(Path.Combine(refuses, "a_gros.pdf")));
            Assert.Empty(Directory.EnumerateFiles(dossier));

            // Panne : arrêt, le fichier reste à envoyer
            File.WriteAllBytes(Path.Combine(dossier, "d.pdf"), [4]);
            var bilan = await Pharma.Desktop.Services.EnvoiDocumentsDiffere.EnvoyerDossierAsync(dossier, refuses, (_, _) =>
                Task.FromResult<(string?, bool)>(("Serveur injoignable", false)));
            Assert.True(bilan.Panne);
            Assert.True(File.Exists(Path.Combine(dossier, "d.pdf")));
        }
        finally { Directory.Delete(racine, true); }
    }

    // ---- n° 89 (correctif du 2026-11-30) : seul un refus propre au document est définitif ; tout autre 422 est réessayé ----

    [Theory]
    [InlineData(413, null, true)]
    [InlineData(415, null, true)]
    [InlineData(422, "document", true)]
    [InlineData(400, "document", true)]
    [InlineData(422, null, false)]          // refus de la base (P0001), démonstration : réessayé
    [InlineData(422, "montant", false)]     // autre règle métier : réessayé
    [InlineData(400, null, false)]          // requête coupée ou mal formée : réessayé
    [InlineData(403, "document", false)]
    [InlineData(500, null, false)]
    [InlineData(503, null, false)]
    public void Revue89_refus_definitif_seulement_pour_le_document(int statut, string? champ, bool attendu) =>
        Assert.Equal(attendu, Pharma.Desktop.Services.EnvoiDocumentsDiffere.EstRefusDefinitif(statut, champ));

    [Fact]
    public async Task Revue89_le_serveur_marque_ses_refus_du_document()
    {
        var cas = new Pharma.Application.Ged.DeposerDocumentGed(new GedEnMemoire(), new JournalEspion());
        byte[] executable = [0x4D, 0x5A, 0x90, 0x00, 0x03];
        var refus = new[]
        {
            await Assert.ThrowsAsync<Pharma.Domain.Commun.RegleMetierException>(() => cas.ExecuterAsync(1, "Inconnu", "a.pdf", "%PDF-1.4"u8.ToArray())),
            await Assert.ThrowsAsync<Pharma.Domain.Commun.RegleMetierException>(() => cas.ExecuterAsync(1, "Factures", "a.pdf", [])),
            await Assert.ThrowsAsync<Pharma.Domain.Commun.RegleMetierException>(() => cas.ExecuterAsync(1, "Factures", "a.exe", executable)),
            await Assert.ThrowsAsync<Pharma.Domain.Commun.RegleMetierException>(() => cas.ExecuterAsync(1, "Factures", "a.pdf", executable)),
            await Assert.ThrowsAsync<Pharma.Domain.Commun.RegleMetierException>(() => cas.ExecuterAsync(1, "Factures", "  ", "%PDF-1.4"u8.ToArray())),
        };
        Assert.All(refus, e => Assert.Equal(Pharma.Application.Ged.DeposerDocumentGed.ChampDocument, e.Champ));
        Assert.Equal(Pharma.Application.Ged.DeposerDocumentGed.ChampDocument, Pharma.Desktop.Services.EnvoiDocumentsDiffere.ChampDocument);
    }

    // ---- n° 85 (décision du 2026-11-30) : recherche à la frappe lancée 250 ms après la dernière touche ----

    [Fact]
    public async Task Revue85_seule_la_derniere_frappe_lance_la_recherche()
    {
        var frappe = new Pharma.Desktop.Services.Frappe(TimeSpan.FromMilliseconds(80));
        var lancees = new List<string>();
        var a = frappe.Puis(() => { lancees.Add("p"); return Task.CompletedTask; });
        var b = frappe.Puis(() => { lancees.Add("pa"); return Task.CompletedTask; });
        var c = frappe.Puis(() => { lancees.Add("par"); return Task.CompletedTask; });
        await Task.WhenAll(a, b, c);
        Assert.Equal(["par"], lancees);

        await frappe.Puis(() => { lancees.Add("para"); return Task.CompletedTask; });   // frappe isolée : lancée
        Assert.Equal(["par", "para"], lancees);
        Assert.Equal(TimeSpan.FromMilliseconds(250), Pharma.Desktop.Services.Frappe.Attente);
    }

    // ---- n° 19 : avertissement avant l'expiration du jeton ----

    [Fact]
    public void Revue19_avertissement_dans_le_quart_d_heure_qui_precede_l_expiration()
    {
        var expire = new DateTime(2026, 11, 30, 19, 0, 0, DateTimeKind.Utc);
        Assert.False(Pharma.Desktop.Services.ExpirationSession.Proche(expire, expire.AddMinutes(-16)));
        Assert.True(Pharma.Desktop.Services.ExpirationSession.Proche(expire, expire.AddMinutes(-15)));
        Assert.True(Pharma.Desktop.Services.ExpirationSession.Proche(expire, expire.AddSeconds(-1)));
        Assert.False(Pharma.Desktop.Services.ExpirationSession.Proche(expire, expire));   // expiré : l'écran de connexion s'en charge
    }}
