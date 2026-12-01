using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Pharma.Cloud.Api.Depart;
using Pharma.Cloud.Api.Vitrine;
using Pharma.Shared.Vitrine;
using BaseCentraleJetable = Pharma.Cloud.Tests.DescendantsMutuV1Tests.BaseCentraleJetable;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Tracodex Qarib (2026-12-01) : bascule du central sur la clé de secours (console --vitrine-cle basculer), retrait plus rapide (signal en mémoire
/// et anti-rebond du moteur) et alerte de publication (surveillance, e-mail une fois puis rappel).
/// </summary>
public sealed class VitrineAlerteEtBasculeTests : IDisposable
{
    private const string Mdp = "un mot de passe assez long 123";
    private readonly string dossier = Path.Combine(Path.GetTempPath(), "vitrine-bascule-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(dossier, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---------------------------------------------------------------- Lecture de la clé de secours
    private string EcrireSecours(ECDsa cle, string format, string? mdp = null)
    {
        Directory.CreateDirectory(dossier);
        var chemin = Path.Combine(dossier, "secours-" + Guid.NewGuid().ToString("N")[..6] + ".pem");
        File.WriteAllText(chemin, format switch
        {
            "sec1" => cle.ExportECPrivateKeyPem(),
            "pkcs8" => cle.ExportPkcs8PrivateKeyPem(),
            _ => cle.ExportEncryptedPkcs8PrivateKeyPem(mdp!, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 10_000)),
        });
        return chemin;
    }

    [Theory]
    [InlineData("sec1")]
    [InlineData("pkcs8")]
    [InlineData("chiffree")]
    public void Cle_de_secours_lue_dans_les_trois_formes_pem(string format)
    {
        using var cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var fichier = EcrireSecours(cle, format, "mdp de secours 123");
        using var lue = BasculeCleVitrine.LireCleSecours(fichier, format == "chiffree" ? "mdp de secours 123" : null);
        Assert.Equal(SignatureInstantane.IdentifiantCle(cle.ExportSubjectPublicKeyInfo()), SignatureInstantane.IdentifiantCle(lue.ExportSubjectPublicKeyInfo()));
    }

    [Fact]
    public void Cle_de_secours_refusee_si_absente_chiffree_sans_mot_de_passe_ou_pas_p256()
    {
        Assert.Throws<FileNotFoundException>(() => BasculeCleVitrine.LireCleSecours(Path.Combine(dossier, "absent.pem"), null));
        using var cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var chiffree = EcrireSecours(cle, "chiffree", "mdp de secours 123");
        var e = Assert.Throws<InvalidOperationException>(() => BasculeCleVitrine.LireCleSecours(chiffree, null));
        Assert.Contains(BasculeCleVitrine.VariableMotDePasseSecours, e.Message);
        Assert.Throws<InvalidOperationException>(() => BasculeCleVitrine.LireCleSecours(chiffree, "mauvais mot de passe"));
        using var p384 = ECDsa.Create(ECCurve.NamedCurves.nistP384);
        Assert.Throws<InvalidOperationException>(() => BasculeCleVitrine.LireCleSecours(EcrireSecours(p384, "pkcs8"), null));
        Directory.CreateDirectory(dossier);
        var texte = Path.Combine(dossier, "pas-une-cle.pem");
        File.WriteAllText(texte, "ceci n'est pas une clé");
        Assert.Throws<InvalidOperationException>(() => BasculeCleVitrine.LireCleSecours(texte, null));
    }

    // ---------------------------------------------------------------- Bascule avec une base jetable
    private static async Task<string> Lire(NpgsqlDataSource db, string sql)
    {
        await using var cmd = db.CreateCommand(sql);
        return Convert.ToString(await cmd.ExecuteScalarAsync()) ?? "";
    }

    [FactBaseCentrale]
    public async Task Bascule_sur_la_cle_de_secours_de_bout_en_bout()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var cles = Path.Combine(dossier, "cles");
        using var principale = CleSignatureVitrine.Generer(cles, Mdp);
        await Lire(db, $"SELECT cloud_vitrine_cle_enregistrer('{principale.PubliqueBase64}', 'principale')");
        using var secours = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var spkiSecours = Convert.ToBase64String(secours.ExportSubjectPublicKeyInfo());
        var idSecours = SignatureInstantane.IdentifiantCle(secours.ExportSubjectPublicKeyInfo());
        await Lire(db, $"SELECT cloud_vitrine_cle_enregistrer('{spkiSecours}', 'secours')");
        var fichierSecours = EcrireSecours(secours, "sec1");
        var contenuAvant = File.ReadAllText(CleSignatureVitrine.Chemin(cles));

        // Sans confirmation : rien ne change
        var sortie = new StringWriter();
        Assert.Equal(1, await BasculeCleVitrine.ExecuterAsync(db, cles, fichierSecours, null, Mdp, null, sortie, TimeProvider.System, default));
        Assert.Contains("--confirmer " + principale.Id, sortie.ToString());
        Assert.Equal(contenuAvant, File.ReadAllText(CleSignatureVitrine.Chemin(cles)));
        Assert.Equal(principale.Id, await Lire(db, "SELECT cle_id FROM vitrine_cle_publique WHERE role = 'principale' AND retiree_le IS NULL"));

        // Mauvaise confirmation : refusée
        sortie = new StringWriter();
        Assert.Equal(1, await BasculeCleVitrine.ExecuterAsync(db, cles, fichierSecours, "mauvaise", Mdp, null, sortie, TimeProvider.System, default));
        Assert.Equal(contenuAvant, File.ReadAllText(CleSignatureVitrine.Chemin(cles)));

        // Une autre clé que la secours enregistrée : refusée
        using var autre = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        sortie = new StringWriter();
        Assert.Equal(1, await BasculeCleVitrine.ExecuterAsync(db, cles, EcrireSecours(autre, "pkcs8"), principale.Id, Mdp, null, sortie, TimeProvider.System, default));
        Assert.Contains("n'est pas la clé de SECOURS enregistrée", sortie.ToString());
        Assert.Equal(contenuAvant, File.ReadAllText(CleSignatureVitrine.Chemin(cles)));

        // Bascule confirmée
        sortie = new StringWriter();
        Assert.Equal(0, await BasculeCleVitrine.ExecuterAsync(db, cles, fichierSecours, principale.Id, Mdp, null, sortie, TimeProvider.System, default));
        using (var nouvelle = CleSignatureVitrine.Charger(cles, Mdp))
        {
            Assert.NotNull(nouvelle);
            Assert.Equal(idSecours, nouvelle!.Id);
            // La vitrine, qui connaît la clé de secours, accepte la signature de la nouvelle clé du central ; l'ancienne principale ne la signerait plus
            var contenu = Encoding.UTF8.GetBytes("{\"essai\":1}");
            var signature = nouvelle.Signer(contenu);
            Assert.True(SignatureInstantane.VerifierAvecUneDes(contenu, signature, [ClePubliqueVitrine.Depuis(spkiSecours, "secours")]));
            Assert.False(SignatureInstantane.VerifierAvecUneDes(contenu, signature, [ClePubliqueVitrine.Depuis(principale.PubliqueBase64, "principale")]));
        }
        var archives = Directory.GetFiles(cles, "signature-principale.*.remplacee.pem");
        Assert.Single(archives);
        Assert.Equal(contenuAvant, File.ReadAllText(archives[0]));   // l'ancien fichier est gardé tel quel, jamais supprimé
        Assert.Empty(Directory.GetFiles(cles, "*.nouvelle"));
        Assert.Equal(idSecours, await Lire(db, "SELECT cle_id FROM vitrine_cle_publique WHERE role = 'principale' AND retiree_le IS NULL"));
        Assert.Equal("0", await Lire(db, "SELECT count(*) FROM vitrine_cle_publique WHERE role = 'secours' AND retiree_le IS NULL"));
        Assert.NotEqual("", await Lire(db, $"SELECT retiree_le FROM vitrine_cle_publique WHERE cle_id = '{principale.Id}'"));
        Assert.Equal("1", await Lire(db, "SELECT count(*) FROM journal_securite WHERE evenement = 'vitrine_cle_promue'"));
        // Ni clé ni mot de passe dans ce que la console affiche
        Assert.DoesNotContain(Mdp, sortie.ToString());
        Assert.DoesNotContain("PRIVATE KEY", sortie.ToString());
        Assert.Contains("redémarrer l'API centrale", sortie.ToString());

        // Rejouée : rien à faire
        sortie = new StringWriter();
        Assert.Equal(0, await BasculeCleVitrine.ExecuterAsync(db, cles, fichierSecours, null, Mdp, null, sortie, TimeProvider.System, default));
        Assert.Contains("Rien à faire", sortie.ToString());
        Assert.Single(Directory.GetFiles(cles, "signature-principale.*.remplacee.pem"));

        // La place de secours est libre : nouvelle clé de secours acceptée ; l'ancienne principale ne se réutilise pas
        using var nouvelleSecours = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        Assert.NotEmpty(await Lire(db, $"SELECT cloud_vitrine_cle_enregistrer('{Convert.ToBase64String(nouvelleSecours.ExportSubjectPublicKeyInfo())}', 'secours')"));
        await Assert.ThrowsAsync<PostgresException>(() => Lire(db, $"SELECT cloud_vitrine_cle_enregistrer('{principale.PubliqueBase64}', 'secours')"));
    }

    [FactBaseCentrale]
    public async Task Bascule_reprise_quand_le_fichier_est_deja_pose_mais_pas_la_base()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var cles = Path.Combine(dossier, "cles");
        using var principale = CleSignatureVitrine.Generer(cles, Mdp);
        await Lire(db, $"SELECT cloud_vitrine_cle_enregistrer('{principale.PubliqueBase64}', 'principale')");
        using var secours = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        await Lire(db, $"SELECT cloud_vitrine_cle_enregistrer('{Convert.ToBase64String(secours.ExportSubjectPublicKeyInfo())}', 'secours')");
        // Panne simulée : le fichier porte déjà la clé de secours, la base pas encore
        File.WriteAllText(CleSignatureVitrine.Chemin(cles), secours.ExportEncryptedPkcs8PrivateKeyPem(Mdp, new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 10_000)));

        var sortie = new StringWriter();
        Assert.Equal(0, await BasculeCleVitrine.ExecuterAsync(db, cles, EcrireSecours(secours, "pkcs8"), principale.Id, Mdp, null, sortie, TimeProvider.System, default));
        Assert.Empty(Directory.GetFiles(cles, "signature-principale.*.remplacee.pem"));   // rien à archiver : le fichier était déjà la clé de secours
        Assert.Equal(SignatureInstantane.IdentifiantCle(secours.ExportSubjectPublicKeyInfo()),
            await Lire(db, "SELECT cle_id FROM vitrine_cle_publique WHERE role = 'principale' AND retiree_le IS NULL"));
    }

    [FactBaseCentrale]
    public async Task Bascule_sans_fichier_de_cle_principale_cle_perdue()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var cles = Path.Combine(dossier, "cles-vides");
        using var perdue = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var idPerdue = await Lire(db, $"SELECT cloud_vitrine_cle_enregistrer('{Convert.ToBase64String(perdue.ExportSubjectPublicKeyInfo())}', 'principale')");
        using var secours = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        await Lire(db, $"SELECT cloud_vitrine_cle_enregistrer('{Convert.ToBase64String(secours.ExportSubjectPublicKeyInfo())}', 'secours')");
        // Aucun fichier de la principale sur ce serveur : la bascule marche quand même (rien à archiver)
        Assert.Equal(0, await BasculeCleVitrine.ExecuterAsync(db, cles, EcrireSecours(secours, "sec1"), idPerdue, Mdp, null, new StringWriter(), TimeProvider.System, default));
        using var nouvelle = CleSignatureVitrine.Charger(cles, Mdp);
        Assert.Equal(SignatureInstantane.IdentifiantCle(secours.ExportSubjectPublicKeyInfo()), nouvelle!.Id);
        Assert.Empty(Directory.GetFiles(cles, "signature-principale.*.remplacee.pem"));
    }

    // ---------------------------------------------------------------- Retrait plus rapide : signal et anti-rebond
    private sealed class Horloge(DateTimeOffset depart) : TimeProvider
    {
        public DateTimeOffset Maintenant { get; set; } = depart;
        public override DateTimeOffset GetUtcNow() => Maintenant;
        public void Avancer(TimeSpan d) => Maintenant += d;
    }

    private static InstantaneVitrineV1 Instantane(DateTimeOffset genere, string nom) => new(FormatVitrineV1.Format, 0, genere, FormatVitrineV1.EtatOuverte,
        FormatVitrineV1.FuseauAlgerie,
        new ReferentielVitrineV1("ref-1", [new WilayaVitrineV1("16", "Alger", "الجزائر")], [new CommuneVitrineV1(1601, "16", 1601, "Alger Centre", "الجزائر الوسطى", 36.77, 3.06, false)]),
        [], [new OfficineVitrineV1("k3m9q2xv7a4p", nom, "12 rue Exemple", ["0210000000"], 1601, "ferme", [new JourVitrineV1(1, [[480, 750]])], [],
            new DateTimeOffset(2026, 12, 1, 8, 12, 0, TimeSpan.Zero))], [], MentionsVitrineV1.Vides);

    private sealed class DepotMoteur(Horloge horloge) : IDepotVitrine
    {
        public string Nom { get; set; } = "Pharmacie Exemple";
        public long Sequence { get; set; }
        public Task<string> InstantaneJsonAsync(CancellationToken ct) =>
            Task.FromResult(Encoding.UTF8.GetString(FormatVitrineV1.Serialiser(Instantane(horloge.Maintenant, Nom))));
        public Task<long> NumeroSuivantAsync(CancellationToken ct) => Task.FromResult(++Sequence);
        public Task NoterAsync(EssaiEnvoi essai, CancellationToken ct) => Task.CompletedTask;
        public Task<DernierEnvoiApplique?> DernierAppliqueAsync(CancellationToken ct) => Task.FromResult<DernierEnvoiApplique?>(null);
        public Task<long> PurgerAsync(int jours, CancellationToken ct) => Task.FromResult(0L);
    }

    private sealed class ClientCompte : IClientVitrine
    {
        public int Envois;
        public Task<ReponseVitrine> EnvoyerAsync(InstantaneSigne instantane, CancellationToken ct)
        {
            Envois++;
            return Task.FromResult(new ReponseVitrine("applique", 200, null, 5));
        }
    }

    private (MoteurPublicationVitrine Moteur, DepotMoteur Depot, ClientCompte Client, Horloge Horloge) NouveauMoteur()
    {
        var horloge = new Horloge(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var depot = new DepotMoteur(horloge);
        var client = new ClientCompte();
        var cle = CleSignatureVitrine.Generer(Path.Combine(dossier, "cles-moteur"), Mdp);
        return (new MoteurPublicationVitrine(depot, client, () => cle, new OptionsPublicationVitrine { Adresse = "https://127.0.0.1:5097" }, horloge, NullLogger.Instance), depot, client, horloge);
    }

    [Fact]
    public async Task Sans_signal_un_changement_attend_le_cycle_de_5_minutes()
    {
        var (moteur, depot, client, horloge) = NouveauMoteur();
        Assert.Equal(ActionPublication.Envoye, (await moteur.PasserAsync(default)).Action);
        depot.Nom = "Pharmacie Exemple (modifiée)";
        horloge.Avancer(TimeSpan.FromSeconds(30));
        Assert.Equal(ActionPublication.Attente, (await moteur.PasserAsync(default)).Action);
        horloge.Avancer(TimeSpan.FromMinutes(4));
        Assert.Equal(ActionPublication.Attente, (await moteur.PasserAsync(default)).Action);
        horloge.Avancer(TimeSpan.FromSeconds(31));
        Assert.Equal(ActionPublication.Envoye, (await moteur.PasserAsync(default)).Action);
        Assert.Equal(2, client.Envois);
    }

    [Fact]
    public async Task Signal_apres_20_secondes_recalcule_et_envoie_tout_de_suite()
    {
        var (moteur, depot, client, horloge) = NouveauMoteur();
        Assert.Equal(ActionPublication.Envoye, (await moteur.PasserAsync(default)).Action);
        depot.Nom = "Pharmacie Exemple (modifiée)";
        horloge.Avancer(TimeSpan.FromSeconds(30));
        moteur.Reveiller();
        Assert.Equal(ActionPublication.Envoye, (await moteur.PasserAsync(default)).Action);   // 30 s après le dernier calcul : tout de suite
        Assert.Equal(2, client.Envois);
    }

    [Fact]
    public async Task Anti_rebond_pas_de_nouveau_calcul_avant_20_secondes_puis_envoi()
    {
        var (moteur, depot, client, horloge) = NouveauMoteur();
        Assert.Equal(ActionPublication.Envoye, (await moteur.PasserAsync(default)).Action);
        depot.Nom = "Pharmacie Exemple (modifiée)";
        horloge.Avancer(TimeSpan.FromSeconds(5));
        moteur.Reveiller();
        Assert.Equal(ActionPublication.Attente, (await moteur.PasserAsync(default)).Action);   // 5 s après le dernier calcul : anti-rebond
        horloge.Avancer(TimeSpan.FromSeconds(10));
        Assert.Equal(ActionPublication.Attente, (await moteur.PasserAsync(default)).Action);   // 15 s : toujours retenu
        horloge.Avancer(TimeSpan.FromSeconds(6));
        Assert.Equal(ActionPublication.Envoye, (await moteur.PasserAsync(default)).Action);    // 21 s : le signal est honoré
        Assert.Equal(2, client.Envois);
        // Rafale de signaux : un seul calcul par tranche de 20 secondes
        for (var i = 0; i < 5; i++) { horloge.Avancer(TimeSpan.FromSeconds(2)); moteur.Reveiller(); await moteur.PasserAsync(default); }
        Assert.Equal(2, client.Envois);
        Assert.Equal(1 + 1, depot.Sequence);
    }

    [Fact]
    public async Task Signal_sans_changement_de_contenu_n_envoie_rien()
    {
        var (moteur, _, client, horloge) = NouveauMoteur();
        Assert.Equal(ActionPublication.Envoye, (await moteur.PasserAsync(default)).Action);
        horloge.Avancer(TimeSpan.FromSeconds(30));
        moteur.Reveiller();
        Assert.Equal(ActionPublication.RienAEnvoyer, (await moteur.PasserAsync(default)).Action);
        Assert.Equal(1, client.Envois);
    }

    [Fact]
    public async Task Signal_en_memoire_concerne_seulement_les_tables_de_la_vitrine_et_reveille_l_attente()
    {
        Assert.True(SignalPublicationVitrine.Concerne(["vente", "vitrine_publication"]));
        Assert.True(SignalPublicationVitrine.Concerne(["vitrine_horaire"]));
        Assert.True(SignalPublicationVitrine.Concerne(["vitrine_exception", "patient"]));
        Assert.False(SignalPublicationVitrine.Concerne(["vente", "paiement", "garde"]));
        Assert.False(SignalPublicationVitrine.Concerne([]));

        var signal = new SignalPublicationVitrine();
        Assert.False(signal.Consommer());
        signal.Demander();
        signal.Demander();
        Assert.True(signal.Consommer());
        Assert.False(signal.Consommer());

        // Sans signal : l'attente va jusqu'au délai ; avec un signal : elle rend la main tout de suite
        var t = System.Diagnostics.Stopwatch.StartNew();
        await signal.AttendreAsync(TimeSpan.FromMilliseconds(300), TimeProvider.System, default);
        Assert.True(t.ElapsedMilliseconds >= 250);
        var attente = signal.AttendreAsync(TimeSpan.FromSeconds(30), TimeProvider.System, default);
        await Task.Delay(100);
        t.Restart();
        signal.Demander();
        await attente.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.True(t.ElapsedMilliseconds < 2000);
        Assert.True(signal.Consommer());
        // Annulation : l'exception d'annulation remonte
        using var cts = new CancellationTokenSource(50);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => signal.AttendreAsync(TimeSpan.FromSeconds(30), TimeProvider.System, cts.Token));
    }

    [Fact]
    public async Task Service_reagit_au_signal_sans_attendre_le_pas_ni_le_cycle()
    {
        var depot = new DepotMoteur(new Horloge(DateTimeOffset.UtcNow));
        var client = new ClientCompte();
        var cle = CleSignatureVitrine.Generer(Path.Combine(dossier, "cles-service"), Mdp);
        var signal = new SignalPublicationVitrine();
        var options = new OptionsPublicationVitrine { Adresse = "https://127.0.0.1:5097", AntiRebondSecondes = 1 };
        // Horloge réelle ; pas du service de 30 s : seul le signal peut déclencher le second envoi dans le délai de l'essai
        using var service = new PublicationVitrine(options, depot, () => client, () => cle, TimeProvider.System, NullLogger<PublicationVitrine>.Instance, signal)
        { PasDuService = TimeSpan.FromSeconds(30) };
        await service.StartAsync(CancellationToken.None);
        for (var i = 0; i < 100 && client.Envois == 0; i++) await Task.Delay(50);
        Assert.Equal(1, client.Envois);
        depot.Nom = "Pharmacie Exemple (retrait ou modification)";
        await Task.Delay(1200);   // au-delà de l'anti-rebond de 1 s
        signal.Demander();
        for (var i = 0; i < 100 && client.Envois < 2; i++) await Task.Delay(50);
        await service.StopAsync(CancellationToken.None);
        Assert.Equal(2, client.Envois);
    }

    // ---------------------------------------------------------------- Alerte de publication : surveillance et e-mail
    private sealed class DepotAlerte : IDepotVitrine
    {
        public Queue<EtatAlertePublication?> Etats { get; } = new();
        public List<bool> Pouls { get; } = [];
        public List<bool> Courriels { get; } = [];
        public Task<string> InstantaneJsonAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<long> NumeroSuivantAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task NoterAsync(EssaiEnvoi essai, CancellationToken ct) => Task.CompletedTask;
        public Task<DernierEnvoiApplique?> DernierAppliqueAsync(CancellationToken ct) => Task.FromResult<DernierEnvoiApplique?>(null);
        public Task<long> PurgerAsync(int jours, CancellationToken ct) => Task.FromResult(0L);
        public Task<EtatAlertePublication?> PoulsAsync(bool adresseReglee, CancellationToken ct)
        {
            Pouls.Add(adresseReglee);
            return Task.FromResult(Etats.Count > 0 ? Etats.Dequeue() : null);
        }
        public Task CourrielNoterAsync(bool envoye, CancellationToken ct)
        {
            Courriels.Add(envoye);
            return Task.CompletedTask;
        }
    }

    private sealed class CourrielFaux : IEnvoiCourriel
    {
        public bool Echec { get; set; }
        public List<(string Adresse, string Objet, string Texte, NatureCourriel Nature)> Envoyes { get; } = [];
        public Task EnvoyerAsync(string adresse, string objet, string texte, CancellationToken ct) => EnvoyerAsync(adresse, objet, texte, NatureCourriel.Autre, ct);
        public Task EnvoyerAsync(string adresse, string objet, string texte, NatureCourriel nature, CancellationToken ct)
        {
            if (Echec) throw new IOException("SMTP injoignable");
            Envoyes.Add((adresse, objet, texte, nature));
            return Task.CompletedTask;
        }
    }

    private static EtatAlertePublication Alerte(bool notifier, string cause = "echec", params string[] destinataires) =>
        new(true, cause, new DateTimeOffset(2026, 12, 1, 9, 30, 0, TimeSpan.Zero), notifier, destinataires);

    [Fact]
    public async Task Alerte_envoie_un_courriel_a_chaque_editeur_avec_la_nature_alerte_puis_le_note()
    {
        var depot = new DepotAlerte();
        var courriel = new CourrielFaux();
        var horloge = new Horloge(DateTimeOffset.UtcNow);
        var surveillance = new SurveillancePublication(depot, () => courriel, horloge, NullLogger.Instance);
        depot.Etats.Enqueue(Alerte(true, "echec", "a@exemple.invalid", "b@exemple.invalid"));
        await surveillance.PasserAsync(true, true, default);
        Assert.Equal(2, courriel.Envoyes.Count);
        Assert.All(courriel.Envoyes, e => Assert.Equal(NatureCourriel.Alerte, e.Nature));
        Assert.Equal(["a@exemple.invalid", "b@exemple.invalid"], courriel.Envoyes.Select(e => e.Adresse).ToArray());
        Assert.Equal([true], depot.Courriels);
        var texte = courriel.Envoyes[0].Texte;
        Assert.Contains("30 minutes", texte);
        Assert.Contains("Dernier envoi réussi : 01/12/2026", texte);   // l'heure du dernier envoi réussi figure dans le message
        Assert.DoesNotContain("exemple.invalid", texte);                 // aucune adresse dans le texte
    }

    [Fact]
    public async Task Alerte_sans_demande_de_notification_n_envoie_rien()
    {
        var depot = new DepotAlerte();
        var courriel = new CourrielFaux();
        var surveillance = new SurveillancePublication(depot, () => courriel, new Horloge(DateTimeOffset.UtcNow), NullLogger.Instance);
        depot.Etats.Enqueue(Alerte(false, "echec", "a@exemple.invalid"));
        depot.Etats.Enqueue(new EtatAlertePublication(false, null, null, false, []));
        await surveillance.PasserAsync(true, true, default);
        await surveillance.PasserAsync(true, true, default);
        Assert.Empty(courriel.Envoyes);
        Assert.Empty(depot.Courriels);
    }

    [Fact]
    public async Task Courriel_en_echec_est_note_comme_non_envoye_sans_exception()
    {
        var depot = new DepotAlerte();
        var courriel = new CourrielFaux { Echec = true };
        var surveillance = new SurveillancePublication(depot, () => courriel, new Horloge(DateTimeOffset.UtcNow), NullLogger.Instance);
        depot.Etats.Enqueue(Alerte(true, "arret", "a@exemple.invalid"));
        await surveillance.PasserAsync(true, true, default);
        Assert.Equal([false], depot.Courriels);
    }

    [Fact]
    public async Task Sans_compte_smtp_l_alerte_reste_visible_et_aucun_courriel_n_est_note()
    {
        var depot = new DepotAlerte();
        var surveillance = new SurveillancePublication(depot, () => null, new Horloge(DateTimeOffset.UtcNow), NullLogger.Instance);
        depot.Etats.Enqueue(Alerte(true, "echec", "a@exemple.invalid"));
        await surveillance.PasserAsync(true, true, default);
        Assert.Empty(depot.Courriels);
    }

    [Fact]
    public async Task Surveillance_un_pouls_par_minute_au_plus_et_script_088_absent_sans_effet()
    {
        var depot = new DepotAlerte();
        var horloge = new Horloge(DateTimeOffset.UtcNow);
        var surveillance = new SurveillancePublication(depot, () => null, horloge, NullLogger.Instance);
        await surveillance.PasserAsync(true, false, default);   // 088 absent : le dépôt rend null
        await surveillance.PasserAsync(true, false, default);
        horloge.Avancer(TimeSpan.FromSeconds(30));
        await surveillance.PasserAsync(true, false, default);
        Assert.Single(depot.Pouls);
        horloge.Avancer(TimeSpan.FromSeconds(31));
        await surveillance.PasserAsync(true, false, default);
        Assert.Equal(2, depot.Pouls.Count);
    }

    [Fact]
    public async Task Panne_de_la_base_ne_leve_aucune_exception()
    {
        var surveillance = new SurveillancePublication(new DepotEnPanne(), () => null, new Horloge(DateTimeOffset.UtcNow), NullLogger.Instance);
        await surveillance.PasserAsync(true, true, default);
    }

    private sealed class DepotEnPanne : IDepotVitrine
    {
        public Task<string> InstantaneJsonAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task<long> NumeroSuivantAsync(CancellationToken ct) => throw new NotSupportedException();
        public Task NoterAsync(EssaiEnvoi essai, CancellationToken ct) => Task.CompletedTask;
        public Task<DernierEnvoiApplique?> DernierAppliqueAsync(CancellationToken ct) => Task.FromResult<DernierEnvoiApplique?>(null);
        public Task<long> PurgerAsync(int jours, CancellationToken ct) => Task.FromResult(0L);
        public Task<EtatAlertePublication?> PoulsAsync(bool adresseReglee, CancellationToken ct) => throw new NpgsqlException("base arrêtée");
    }

    [Fact]
    public async Task Service_donne_son_pouls_adresse_reglee_ou_non_selon_la_configuration()
    {
        // Publication non réglée : un pouls « adresse non réglée », puis le service s'arrête
        var depot = new DepotAlerte();
        using (var inactif = new PublicationVitrine(new OptionsPublicationVitrine(), depot, () => new ClientCompte(), () => null, TimeProvider.System,
                   NullLogger<PublicationVitrine>.Instance))
        {
            await inactif.StartAsync(CancellationToken.None);
            await inactif.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        }
        Assert.Equal([false], depot.Pouls);

        // Adresse réglée : pouls « adresse réglée » dès le départ
        var depot2 = new DepotAlerte();
        using var actif = new PublicationVitrine(new OptionsPublicationVitrine { Adresse = "http://pas-https" }, depot2, () => new ClientCompte(), () => null,
            TimeProvider.System, NullLogger<PublicationVitrine>.Instance);
        await actif.StartAsync(CancellationToken.None);
        await actif.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal([true], depot2.Pouls);   // configuration refusée : un pouls puis plus rien (l'alerte « arret » s'applique ensuite)
    }

    [Fact]
    public void Reglages_de_l_anti_rebond_controles()
    {
        Assert.Equal(20, new OptionsPublicationVitrine().AntiRebondSecondes);
        new OptionsPublicationVitrine { AntiRebondSecondes = 1 }.Verifier();
        new OptionsPublicationVitrine { AntiRebondSecondes = 300 }.Verifier();
        Assert.Throws<InvalidOperationException>(() => new OptionsPublicationVitrine { AntiRebondSecondes = 0 }.Verifier());
        Assert.Throws<InvalidOperationException>(() => new OptionsPublicationVitrine { AntiRebondSecondes = 301 }.Verifier());
    }
}
