using System.IO.Compression;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Pharma.Cloud.Api.Vitrine;
using Pharma.Shared.Vitrine;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Tracodex Qarib, lot C2 : publication de l'instantané « vitrine-v1 » par l'API centrale (moteur, client, clé, service) sans réseau ni base
/// (fausses dépendances) ; les essais avec la base centrale et avec le vrai service d'ingestion de la vitrine sont dans
/// <see cref="PublicationVitrineBaseTests"/>.
/// </summary>
public sealed class PublicationVitrineTests : IDisposable
{
    private readonly string dossier = Path.Combine(Path.GetTempPath(), "vitrine-c2-" + Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> aLiberer = [];

    public void Dispose()
    {
        foreach (var d in aLiberer) d.Dispose();
        try { Directory.Delete(dossier, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    // ---- Outils ----
    private sealed class Horloge(DateTimeOffset depart) : TimeProvider
    {
        public DateTimeOffset Maintenant { get; set; } = depart;
        public override DateTimeOffset GetUtcNow() => Maintenant;
        public void Avancer(TimeSpan d) => Maintenant += d;
    }

    private sealed class DepotFaux(Horloge horloge) : IDepotVitrine
    {
        public InstantaneVitrineV1 Contenu { get; set; } = Instantane(horloge.Maintenant, [Officine("k3m9q2xv7a4p", "Pharmacie Exemple")]);
        public long Sequence { get; set; }
        public bool Panne { get; set; }
        public int Demandes, Purges, NumerosPris;
        public List<EssaiEnvoi> Notes { get; } = [];

        public Task<string> InstantaneJsonAsync(CancellationToken ct)
        {
            Demandes++;
            if (Panne) throw new NpgsqlException("base arrêtée");
            // La base rend la date de génération « maintenant » et le numéro 0, comme cloud_vitrine_instantane()
            return Task.FromResult(Encoding.UTF8.GetString(FormatVitrineV1.Serialiser(Contenu with { Numero = 0, GenereLe = horloge.Maintenant })));
        }

        public Task<long> NumeroSuivantAsync(CancellationToken ct)
        {
            NumerosPris++;
            return Task.FromResult(++Sequence);
        }

        public Task NoterAsync(EssaiEnvoi essai, CancellationToken ct)
        {
            Notes.Add(essai);
            return Task.CompletedTask;
        }

        public Task<DernierEnvoiApplique?> DernierAppliqueAsync(CancellationToken ct) => Task.FromResult<DernierEnvoiApplique?>(null);

        public Task<long> PurgerAsync(int jours, CancellationToken ct)
        {
            Purges++;
            return Task.FromResult(0L);
        }
    }

    private sealed class ClientFaux : IClientVitrine
    {
        public Queue<ReponseVitrine> Reponses { get; } = new();
        public List<InstantaneSigne> Envois { get; } = [];

        public Task<ReponseVitrine> EnvoyerAsync(InstantaneSigne instantane, CancellationToken ct)
        {
            Envois.Add(instantane);
            return Task.FromResult(Reponses.Count > 0 ? Reponses.Dequeue() : Ok());
        }
    }

    private static ReponseVitrine Ok(string resultat = "applique") => new(resultat, 200, null, 12);
    private static ReponseVitrine Refus(int code = 403, string erreur = "signature") => new("refuse", code, erreur, 5);
    private static ReponseVitrine Panne(int? code = 503, string erreur = "indisponible") => new("echec", code, erreur, 5);

    private static OfficineVitrineV1 Officine(string id, string nom) => new(id, nom, "12 rue Exemple", ["0210000000"], 1601, "ferme",
        [new JourVitrineV1(1, [[840, 1140], [480, 750]])], [], new DateTimeOffset(2026, 12, 1, 8, 12, 0, TimeSpan.Zero));

    private static InstantaneVitrineV1 Instantane(DateTimeOffset genere, IReadOnlyList<OfficineVitrineV1> officines) => new(FormatVitrineV1.Format, 0, genere,
        FormatVitrineV1.EtatOuverte, FormatVitrineV1.FuseauAlgerie,
        new ReferentielVitrineV1("ref-1", [new WilayaVitrineV1("16", "Alger", "الجزائر")],
            [new CommuneVitrineV1(1601, "16", 1601, "Alger Centre", "الجزائر الوسطى", 36.77, 3.06, false)]),
        [new FerieVitrineV1(new DateOnly(2026, 12, 25), "Noël", "عيد", "Christmas")], officines, [], MentionsVitrineV1.Vides);

    private CleSignatureVitrine NouvelleCle()
    {
        var cle = CleSignatureVitrine.Generer(Path.Combine(dossier, "cles"), "un mot de passe assez long 123");
        aLiberer.Add(cle);
        return cle;
    }

    private static OptionsPublicationVitrine Options() => new() { Adresse = "https://127.0.0.1:5097" };

    private (MoteurPublicationVitrine Moteur, DepotFaux Depot, ClientFaux Client, Horloge Horloge) Moteur(CleSignatureVitrine? cle = null)
    {
        var horloge = new Horloge(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var depot = new DepotFaux(horloge);
        var client = new ClientFaux();
        cle ??= NouvelleCle();
        return (new MoteurPublicationVitrine(depot, client, () => cle, Options(), horloge, NullLogger.Instance), depot, client, horloge);
    }

    // ---- Sérialisation canonique stable ----
    [Fact]
    public void Serialisation_canonique_stable_quel_que_soit_l_ordre_des_listes()
    {
        var a = Officine("aaaaaaaaaaaa", "A");
        var b = Officine("bbbbbbbbbbbb", "B");
        var genere = new DateTimeOffset(2026, 12, 1, 10, 0, 0, 123, TimeSpan.Zero);
        var un = FormatVitrineV1.Serialiser(Instantane(genere, [a, b]));
        var deux = FormatVitrineV1.Serialiser(Instantane(genere, [b, a]));
        Assert.Equal(un, deux);
        // Relecture puis nouvelle écriture : mêmes octets (c'est la forme exigée par la vitrine), à la seconde, sans espace
        var relu = FormatVitrineV1.Lire(un);
        Assert.Equal(un, FormatVitrineV1.Serialiser(relu));
        Assert.True(FormatVitrineV1.EstCanonique(un, relu));
        Assert.Contains("\"genereLe\":\"2026-12-01T10:00:00Z\"", Encoding.UTF8.GetString(un));
        Assert.Contains("الجزائر", Encoding.UTF8.GetString(un));   // l'arabe n'est pas échappé
        Assert.DoesNotContain("\": ", Encoding.UTF8.GetString(un));
        Assert.DoesNotContain("\", \"", Encoding.UTF8.GetString(un));
        Assert.DoesNotContain('\n', Encoding.UTF8.GetString(un));
    }

    [Fact]
    public void Empreinte_de_changement_ignore_le_numero_et_la_date_mais_pas_le_contenu()
    {
        var t0 = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);
        var base_ = Instantane(t0, [Officine("aaaaaaaaaaaa", "A")]);
        var empreinte = MoteurPublicationVitrine.EmpreinteChangement(base_);
        Assert.Equal(empreinte, MoteurPublicationVitrine.EmpreinteChangement(base_ with { Numero = 77, GenereLe = t0.AddHours(3) }));
        Assert.NotEqual(empreinte, MoteurPublicationVitrine.EmpreinteChangement(Instantane(t0, [Officine("aaaaaaaaaaaa", "A bis")])));
        Assert.Matches("^[0-9a-f]{64}$", empreinte);
    }

    // ---- Signature vérifiable par la clé publique ----
    [Fact]
    public void Signature_verifiable_par_la_cle_publique_enregistree()
    {
        using var cle = NouvelleCle();
        var signe = MoteurPublicationVitrine.Signer(Instantane(DateTimeOffset.UtcNow, [Officine("aaaaaaaaaaaa", "A")]), 42, cle);
        var publique = ClePubliqueVitrine.Depuis(cle.PubliqueBase64, "principale");
        Assert.Equal(publique.Id, cle.Id);
        Assert.Equal(VerificationSignature.Valide, SignatureInstantane.Verifier(signe.Octets, signe.CleId, signe.Signature, [publique]));
        Assert.Equal(SignatureInstantane.Empreinte(signe.Octets), signe.Empreinte);
        Assert.Equal(42, FormatVitrineV1.Lire(signe.Octets).Numero);
        Assert.True(FormatVitrineV1.EstCanonique(signe.Octets, FormatVitrineV1.Lire(signe.Octets)));
        // Un octet changé, ou une autre clé : refus
        var abime = signe.Octets.ToArray();
        abime[^3] ^= 1;
        Assert.Equal(VerificationSignature.SignatureInvalide, SignatureInstantane.Verifier(abime, signe.CleId, signe.Signature, [publique]));
        Assert.Equal(VerificationSignature.CleInconnue, SignatureInstantane.Verifier(signe.Octets, "0000000000000000", signe.Signature, [publique]));
        using var autre = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var etrangere = ClePubliqueVitrine.Depuis(Convert.ToBase64String(autre.ExportSubjectPublicKeyInfo()), "principale");
        Assert.NotEqual(VerificationSignature.Valide, SignatureInstantane.Verifier(signe.Octets, etrangere.Id, signe.Signature, [etrangere]));
    }

    [Fact]
    public void Cle_de_signature_chiffree_jamais_remplacee_et_relue_avec_le_meme_mot_de_passe()
    {
        var dossierCles = Path.Combine(dossier, "cles-relecture");
        const string mdp = "un mot de passe assez long 123";
        using var creee = CleSignatureVitrine.Generer(dossierCles, mdp);
        var fichier = File.ReadAllText(CleSignatureVitrine.Chemin(dossierCles));
        Assert.Contains("ENCRYPTED PRIVATE KEY", fichier);
        using var relue = CleSignatureVitrine.Charger(dossierCles, mdp)!;
        Assert.Equal(creee.Id, relue.Id);
        Assert.Equal(16, creee.Id.Length);
        Assert.Throws<InvalidOperationException>(() => CleSignatureVitrine.Generer(dossierCles, mdp));
        Assert.ThrowsAny<CryptographicException>(() => CleSignatureVitrine.Charger(dossierCles, "un autre mot de passe long 456"));
        Assert.Null(CleSignatureVitrine.Charger(Path.Combine(dossier, "absent"), mdp));
        Assert.Throws<InvalidOperationException>(() => CleSignatureVitrine.Generer(Path.Combine(dossier, "faible"), "court"));
    }

    [Fact]
    public void Certificat_client_auto_signe_usage_client_empreinte_epinglable()
    {
        var chemin = Path.Combine(dossier, "client.pfx");
        const string mdp = "un mot de passe assez long 123";
        var empreinte = CertificatClientVitrine.Creer(chemin, mdp, "central-essai", DateTimeOffset.UtcNow);
        using var c = System.Security.Cryptography.X509Certificates.X509CertificateLoader.LoadPkcs12FromFile(chemin, mdp);
        Assert.True(c.HasPrivateKey);
        Assert.Equal(empreinte, Convert.ToHexStringLower(SHA256.HashData(c.RawData)));
        Assert.Contains(c.Extensions.OfType<System.Security.Cryptography.X509Certificates.X509EnhancedKeyUsageExtension>().Single().EnhancedKeyUsages.Cast<Oid>(), o => o.Value == "1.3.6.1.5.5.7.3.2");
        Assert.Throws<InvalidOperationException>(() => CertificatClientVitrine.Creer(chemin, mdp, "central-essai", DateTimeOffset.UtcNow));
        Assert.Throws<ArgumentException>(() => CertificatClientVitrine.Creer(Path.Combine(dossier, "autre.pfx"), mdp, "a,CN=b", DateTimeOffset.UtcNow));
    }

    // ---- Idempotence : empreinte, battement, numéro posé juste avant la signature ----
    [Fact]
    public async Task Premier_passage_envoie_puis_contenu_inchange_ne_renvoie_rien_jusqu_au_battement()
    {
        var (moteur, depot, client, horloge) = Moteur();
        var r = await moteur.PasserAsync(CancellationToken.None);
        Assert.Equal(ActionPublication.Envoye, r.Action);
        Assert.Single(client.Envois);
        Assert.Equal(1, client.Envois[0].Numero);
        Assert.Equal(1, depot.NumerosPris);

        // Même minute : pas encore l'heure du cycle ; ensuite, contenu identique malgré une nouvelle date de génération : rien à envoyer
        Assert.Equal(ActionPublication.Attente, (await moteur.PasserAsync(CancellationToken.None)).Action);
        for (var minutes = 5; minutes < 60; minutes += 5)
        {
            horloge.Maintenant = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero).AddMinutes(minutes);
            Assert.Equal(ActionPublication.RienAEnvoyer, (await moteur.PasserAsync(CancellationToken.None)).Action);
        }
        Assert.Single(client.Envois);
        Assert.Equal(1, depot.NumerosPris);   // aucun numéro consommé sans envoi

        // 60 minutes après le dernier succès : battement, numéro neuf, même contenu
        horloge.Maintenant = new DateTimeOffset(2026, 12, 1, 11, 0, 0, TimeSpan.Zero);
        r = await moteur.PasserAsync(CancellationToken.None);
        Assert.Equal(ActionPublication.Envoye, r.Action);
        Assert.Equal(2, client.Envois.Count);
        Assert.Equal(2, client.Envois[1].Numero);
        Assert.NotEqual(client.Envois[0].Empreinte, client.Envois[1].Empreinte);   // numéro et date différents
        Assert.Equal(2, depot.Notes.Count);
        Assert.All(depot.Notes, n => Assert.Equal("applique", n.Resultat));
    }

    [Fact]
    public async Task Changement_de_contenu_declenche_un_envoi_au_cycle_suivant()
    {
        var (moteur, depot, client, horloge) = Moteur();
        await moteur.PasserAsync(CancellationToken.None);
        horloge.Avancer(TimeSpan.FromMinutes(5));
        depot.Contenu = depot.Contenu with { Officines = [.. depot.Contenu.Officines, Officine("zzzzzzzzzzzz", "Retirée puis ajoutée")] };
        var r = await moteur.PasserAsync(CancellationToken.None);
        Assert.Equal(ActionPublication.Envoye, r.Action);
        Assert.Equal(2, client.Envois.Count);
        Assert.Equal(2, client.Envois[1].NbOfficines);
        // Retrait (accord retiré) : la liste rétrécit, un nouvel envoi part
        horloge.Avancer(TimeSpan.FromMinutes(5));
        depot.Contenu = depot.Contenu with { Officines = [] };
        Assert.Equal(ActionPublication.Envoye, (await moteur.PasserAsync(CancellationToken.None)).Action);
        Assert.Equal(0, client.Envois[2].NbOfficines);
    }

    [Fact]
    public async Task Le_numero_est_pose_avant_la_signature_et_les_octets_envoyes_sont_ceux_qui_sont_signes()
    {
        var (moteur, _, client, _) = Moteur();
        await moteur.PasserAsync(CancellationToken.None);
        var e = client.Envois.Single();
        var lu = FormatVitrineV1.Lire(e.Octets);
        Assert.Equal(e.Numero, lu.Numero);
        Assert.Equal(1, e.Numero);
        var publique = ClePubliqueVitrine.Depuis(NouvelleCleLuePourVerif(e), "principale");
        Assert.Equal(VerificationSignature.Valide, SignatureInstantane.Verifier(e.Octets, e.CleId, e.Signature, [publique]));
    }

    private string NouvelleCleLuePourVerif(InstantaneSigne e)
    {
        using var cle = CleSignatureVitrine.Charger(Path.Combine(dossier, "cles"), "un mot de passe assez long 123")!;
        Assert.Equal(cle.Id, e.CleId);
        return cle.PubliqueBase64;
    }

    // ---- Reprise ----
    [Fact]
    public async Task Reprise_du_meme_instantane_a_1_2_5_10_minutes_puis_a_chaque_cycle()
    {
        var (moteur, depot, client, horloge) = Moteur();
        for (var i = 0; i < 5; i++) client.Reponses.Enqueue(Panne());
        Assert.Equal(ActionPublication.Echec, (await moteur.PasserAsync(CancellationToken.None)).Action);   // t = 0, reprise dans 1 min
        var delais = new List<int>();
        var attendus = new[] { 1, 2, 5, 10 };
        foreach (var delai in attendus)
        {
            horloge.Avancer(TimeSpan.FromSeconds(delai * 60 - 30));
            Assert.Equal(ActionPublication.Attente, (await moteur.PasserAsync(CancellationToken.None)).Action);
            horloge.Avancer(TimeSpan.FromSeconds(30));
            var r = await moteur.PasserAsync(CancellationToken.None);
            Assert.Equal(ActionPublication.Echec, r.Action);
            delais.Add(delai);
        }
        Assert.Equal(5, client.Envois.Count);
        // Après les quatre reprises : à chaque cycle (5 min), toujours le même instantané
        horloge.Avancer(TimeSpan.FromMinutes(5));
        var dernier = await moteur.PasserAsync(CancellationToken.None);
        Assert.Equal(ActionPublication.Envoye, dernier.Action);
        Assert.Equal(6, client.Envois.Count);
        Assert.Single(client.Envois.Select(e => e.Numero).Distinct());
        Assert.Single(client.Envois.Select(e => e.Empreinte).Distinct());
        Assert.Single(client.Envois.Select(e => e.Signature).Distinct());
        Assert.Equal(1, depot.NumerosPris);
        Assert.Equal(["echec", "echec", "echec", "echec", "echec", "applique"], depot.Notes.Select(n => n.Resultat));
        Assert.All(depot.Notes.Take(5), n => Assert.Equal(503, n.CodeHttp));
    }

    [Fact]
    public async Task Echec_reseau_note_sans_code_http_et_429_est_ressaye()
    {
        var (moteur, depot, client, horloge) = Moteur();
        client.Reponses.Enqueue(new ReponseVitrine("echec", null, "HttpRequestException", 30));
        client.Reponses.Enqueue(new ReponseVitrine("echec", 429, "trop_de_requetes", 3));
        Assert.Equal(ActionPublication.Echec, (await moteur.PasserAsync(CancellationToken.None)).Action);
        horloge.Avancer(TimeSpan.FromMinutes(1));
        Assert.Equal(ActionPublication.Echec, (await moteur.PasserAsync(CancellationToken.None)).Action);
        horloge.Avancer(TimeSpan.FromMinutes(2));
        Assert.Equal(ActionPublication.Envoye, (await moteur.PasserAsync(CancellationToken.None)).Action);
        Assert.Null(depot.Notes[0].CodeHttp);
        Assert.Equal(429, depot.Notes[1].CodeHttp);
    }

    [Fact]
    public async Task Contenu_change_pendant_la_reprise_remplace_l_instantane_en_attente_par_un_neuf()
    {
        var (moteur, depot, client, horloge) = Moteur();
        client.Reponses.Enqueue(Panne());
        await moteur.PasserAsync(CancellationToken.None);
        horloge.Avancer(TimeSpan.FromMinutes(5));
        depot.Contenu = depot.Contenu with { Officines = [] };
        // La reprise (1 min) est échue : le même instantané repart d'abord (le cycle suit à la minute suivante)
        var r = await moteur.PasserAsync(CancellationToken.None);
        Assert.Equal(ActionPublication.Envoye, r.Action);
        Assert.Equal(1, r.Numero);
        horloge.Avancer(TimeSpan.FromMinutes(1));
        r = await moteur.PasserAsync(CancellationToken.None);
        Assert.Equal(ActionPublication.Envoye, r.Action);
        Assert.Equal(2, r.Numero);
        Assert.Equal(0, client.Envois[2].NbOfficines);
    }

    [Fact]
    public async Task Instantane_en_attente_trop_vieux_est_abandonne_pour_un_neuf()
    {
        var (moteur, _, client, horloge) = Moteur();
        for (var i = 0; i < 20; i++) client.Reponses.Enqueue(Panne(null, "HttpRequestException"));
        await moteur.PasserAsync(CancellationToken.None);
        // Toutes les 5 minutes pendant une heure et plus : toujours le numéro 1 jusqu'à la limite, puis un numéro neuf
        var numeros = new List<long>();
        while (horloge.Maintenant < new DateTimeOffset(2026, 12, 1, 11, 10, 0, TimeSpan.Zero))
        {
            horloge.Avancer(TimeSpan.FromMinutes(1));
            var r = await moteur.PasserAsync(CancellationToken.None);
            if (r.Numero is { } n) numeros.Add(n);
        }
        Assert.Contains(1L, numeros);
        Assert.Contains(2L, numeros);
        Assert.True(numeros.IndexOf(2L) > numeros.LastIndexOf(1L));
    }

    // ---- Refus 4xx : aucun nouvel essai du même instantané ----
    [Theory]
    [InlineData(400)]
    [InlineData(401)]
    [InlineData(403)]
    [InlineData(409)]
    [InlineData(413)]
    [InlineData(422)]
    public async Task Refus_4xx_aucun_nouvel_essai_du_meme_instantane(int code)
    {
        var (moteur, depot, client, horloge) = Moteur();
        client.Reponses.Enqueue(Refus(code, "numero_ancien"));
        var r = await moteur.PasserAsync(CancellationToken.None);
        Assert.Equal(ActionPublication.Refuse, r.Action);
        Assert.Equal(code, r.Reponse!.CodeHttp);
        for (var minutes = 5; minutes < 60; minutes += 5)
        {
            horloge.Maintenant = new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero).AddMinutes(minutes);
            Assert.Equal(ActionPublication.RienAEnvoyer, (await moteur.PasserAsync(CancellationToken.None)).Action);
        }
        Assert.Single(client.Envois);
        Assert.Equal("refuse", depot.Notes.Single().Resultat);
        Assert.Equal(code, depot.Notes.Single().CodeHttp);
    }

    [Fact]
    public async Task Apres_un_refus_un_contenu_change_repart_avec_un_numero_neuf_et_le_battement_aussi()
    {
        var (moteur, depot, client, horloge) = Moteur();
        client.Reponses.Enqueue(Refus());
        await moteur.PasserAsync(CancellationToken.None);
        horloge.Avancer(TimeSpan.FromMinutes(5));
        depot.Contenu = depot.Contenu with { Officines = [] };
        Assert.Equal(ActionPublication.Envoye, (await moteur.PasserAsync(CancellationToken.None)).Action);
        Assert.Equal(2, client.Envois[1].Numero);

        // Contenu inchangé depuis le dernier succès : battement après 60 minutes
        client.Reponses.Enqueue(Refus());
        horloge.Avancer(TimeSpan.FromMinutes(60));
        Assert.Equal(ActionPublication.Refuse, (await moteur.PasserAsync(CancellationToken.None)).Action);
        Assert.Equal(3, client.Envois.Count);
        horloge.Avancer(TimeSpan.FromMinutes(5));
        Assert.Equal(ActionPublication.RienAEnvoyer, (await moteur.PasserAsync(CancellationToken.None)).Action);
    }

    // ---- Pannes de la base, clé absente ----
    [Fact]
    public async Task Base_indisponible_ou_cle_absente_aucun_envoi_et_reprise_au_cycle_suivant()
    {
        var horloge = new Horloge(new DateTimeOffset(2026, 12, 1, 10, 0, 0, TimeSpan.Zero));
        var depot = new DepotFaux(horloge) { Panne = true };
        var client = new ClientFaux();
        CleSignatureVitrine? cle = null;
        var moteur = new MoteurPublicationVitrine(depot, client, () => cle, Options(), horloge, NullLogger.Instance);
        Assert.Equal(ActionPublication.SansCle, (await moteur.PasserAsync(CancellationToken.None)).Action);
        Assert.Equal(0, depot.Demandes);   // sans clé, la base n'est même pas interrogée
        cle = NouvelleCle();
        horloge.Avancer(TimeSpan.FromMinutes(5));
        Assert.Equal(ActionPublication.BaseIndisponible, (await moteur.PasserAsync(CancellationToken.None)).Action);
        depot.Panne = false;
        horloge.Avancer(TimeSpan.FromMinutes(5));
        Assert.Equal(ActionPublication.Envoye, (await moteur.PasserAsync(CancellationToken.None)).Action);
        Assert.DoesNotContain(client.Envois, e => e.Numero != 1);
    }

    // ---- Service inactif sans configuration ----
    [Fact]
    public async Task Service_inactif_sans_adresse_aucune_connexion_ni_lecture_de_la_base()
    {
        var horloge = new Horloge(DateTimeOffset.UtcNow);
        var depot = new DepotFaux(horloge);
        var fabriques = 0;
        var cles = 0;
        using var service = new PublicationVitrine(new OptionsPublicationVitrine(), depot, () => { fabriques++; return new ClientFaux(); },
            () => { cles++; return null; }, horloge, NullLogger<PublicationVitrine>.Instance);
        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        await service.StopAsync(CancellationToken.None);
        Assert.False(service.EstActif);
        Assert.Equal(0, fabriques);
        Assert.Equal(0, cles);
        Assert.Equal(0, depot.Demandes);
        Assert.Equal(0, depot.Purges);
        Assert.False(new OptionsPublicationVitrine { Adresse = "  " }.Active);
    }

    [Theory]
    [InlineData("http://127.0.0.1:5097")]
    [InlineData("pas une adresse")]
    public async Task Configuration_invalide_desactive_le_service_sans_arreter_l_api(string adresse)
    {
        var horloge = new Horloge(DateTimeOffset.UtcNow);
        var depot = new DepotFaux(horloge);
        using var service = new PublicationVitrine(new OptionsPublicationVitrine { Adresse = adresse }, depot, () => new ClientFaux(), () => null, horloge,
            NullLogger<PublicationVitrine>.Instance);
        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(service.EstActif);
        Assert.Equal(0, depot.Demandes);
    }

    [Fact]
    public async Task Certificat_client_illisible_desactive_le_service_sans_exception()
    {
        var horloge = new Horloge(DateTimeOffset.UtcNow);
        var depot = new DepotFaux(horloge);
        var options = new OptionsPublicationVitrine { Adresse = "https://127.0.0.1:5097", CertificatClient = Path.Combine(dossier, "absent.pfx") };
        using var service = new PublicationVitrine(options, depot, () => ClientVitrine.Creer(options, null), () => null, horloge, NullLogger<PublicationVitrine>.Instance);
        await service.StartAsync(CancellationToken.None);
        await service.ExecuteTask!.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.False(service.EstActif);
        Assert.Equal(0, depot.Demandes);
    }

    [Fact]
    public async Task Service_actif_envoie_puis_purge_une_fois_par_jour_et_s_arrete_proprement()
    {
        var cle = NouvelleCle();
        var depot = new DepotFaux(new Horloge(DateTimeOffset.UtcNow));
        var client = new ClientFaux();
        // Horloge réelle (le service attend avec TimeProvider.System) : pas de 20 ms pour l'essai
        var service = new PublicationVitrine(Options(), depot, () => client, () => cle, TimeProvider.System, NullLogger<PublicationVitrine>.Instance)
        { PasDuService = TimeSpan.FromMilliseconds(20) };
        await service.StartAsync(CancellationToken.None);
        for (var i = 0; i < 100 && (client.Envois.Count == 0 || depot.Purges == 0); i++) await Task.Delay(50);
        await service.StopAsync(CancellationToken.None);
        service.Dispose();
        Assert.True(service.EstActif);
        Assert.Single(client.Envois);   // le contenu ne change pas : un seul envoi malgré les nombreux passages
        Assert.Equal(1, depot.Purges);  // une purge, la suivante dans 24 h
    }

    // ---- Client HTTP : en-têtes, gzip, classement des réponses ----
    private sealed class Gestionnaire(Func<HttpRequestMessage, byte[], HttpResponseMessage> repond) : HttpMessageHandler
    {
        public HttpRequestMessage? Requete { get; private set; }
        public byte[] Corps { get; private set; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage requete, CancellationToken ct)
        {
            Requete = requete;
            Corps = await requete.Content!.ReadAsByteArrayAsync(ct);
            return repond(requete, Corps);
        }
    }

    private InstantaneSigne Signe()
    {
        var cle = NouvelleCle();
        return MoteurPublicationVitrine.Signer(Instantane(DateTimeOffset.UtcNow, [Officine("aaaaaaaaaaaa", "A")]), 7, cle);
    }

    private static HttpResponseMessage Json(HttpStatusCode code, string corps, string type = "application/json") =>
        new(code) { Content = new StringContent(corps, Encoding.UTF8, type) };

    [Fact]
    public async Task Client_envoie_les_en_tetes_du_contrat_et_le_corps_gzip_des_octets_signes()
    {
        var signe = Signe();
        var g = new Gestionnaire((_, _) => Json(HttpStatusCode.OK, "{\"resultat\":\"applique\",\"numero\":7}"));
        using var client = new ClientVitrine(new HttpClient(g) { BaseAddress = new Uri("https://vitrine.exemple:5097") });
        var r = await client.EnvoyerAsync(signe, CancellationToken.None);
        Assert.Equal("applique", r.Resultat);
        Assert.True(r.Succes);
        Assert.Equal(200, r.CodeHttp);
        Assert.Equal(HttpMethod.Post, g.Requete!.Method);
        Assert.Equal("https://vitrine.exemple:5097/ingestion/v1/instantane", g.Requete.RequestUri!.ToString());
        Assert.Equal(signe.CleId, g.Requete.Headers.GetValues("X-Vitrine-Cle").Single());
        Assert.Equal(signe.Signature, g.Requete.Headers.GetValues("X-Vitrine-Signature").Single());
        Assert.Equal("7", g.Requete.Headers.GetValues("X-Vitrine-Numero").Single());
        Assert.Equal(signe.Empreinte, g.Requete.Headers.GetValues("Idempotency-Key").Single());
        Assert.Contains("gzip", g.Requete.Content!.Headers.ContentEncoding);
        using var gz = new GZipStream(new MemoryStream(g.Corps), CompressionMode.Decompress);
        using var decompresse = new MemoryStream();
        await gz.CopyToAsync(decompresse);
        Assert.Equal(signe.Octets, decompresse.ToArray());
    }

    [Theory]
    [InlineData(200, "{\"resultat\":\"deja_recu\",\"numero\":7}", "deja_recu", null)]
    [InlineData(200, "pas du json", "applique", null)]
    [InlineData(400, "{\"code\":\"format\"}", "refuse", "format")]
    [InlineData(401, "{\"code\":\"certificat\"}", "refuse", "certificat")]
    [InlineData(403, "{\"code\":\"signature\"}", "refuse", "signature")]
    [InlineData(409, "{\"code\":\"numero_ancien\"}", "refuse", "numero_ancien")]
    [InlineData(413, "{\"code\":\"trop_gros\"}", "refuse", "trop_gros")]
    [InlineData(422, "{\"code\":\"contenu\",\"erreurs\":[\"x\"]}", "refuse", "contenu")]
    [InlineData(408, "", "echec", null)]
    [InlineData(429, "{\"code\":\"trop_de_requetes\"}", "echec", "trop_de_requetes")]
    [InlineData(500, "", "echec", null)]
    [InlineData(503, "{\"code\":\"indisponible\"}", "echec", "indisponible")]
    [InlineData(302, "", "echec", null)]
    public async Task Client_classe_les_reponses_succes_refus_definitif_ou_echec_a_reprendre(int statut, string corps, string attendu, string? code)
    {
        var signe = Signe();
        using var client = new ClientVitrine(new HttpClient(new Gestionnaire((_, _) => Json((HttpStatusCode)statut, corps))) { BaseAddress = new Uri("https://v:5097") });
        var r = await client.EnvoyerAsync(signe, CancellationToken.None);
        Assert.Equal(attendu, r.Resultat);
        Assert.Equal(statut, r.CodeHttp);
        Assert.Equal(code, r.Code);
        Assert.Equal(attendu == "refuse", r.Definitif);
    }

    [Fact]
    public async Task Client_panne_reseau_ou_delai_donne_un_echec_sans_code_http_et_l_annulation_remonte()
    {
        var signe = Signe();
        using var panne = new ClientVitrine(new HttpClient(new Gestionnaire((_, _) => throw new HttpRequestException("secret-interne 10.0.0.9"))) { BaseAddress = new Uri("https://v:5097") });
        var r = await panne.EnvoyerAsync(signe, CancellationToken.None);
        Assert.Equal("echec", r.Resultat);
        Assert.Null(r.CodeHttp);
        Assert.DoesNotContain("10.0.0.9", r.Code);   // le détail de l'exception n'est jamais gardé
        using var delai = new ClientVitrine(new HttpClient(new Gestionnaire((_, _) => throw new TaskCanceledException("délai"))) { BaseAddress = new Uri("https://v:5097") });
        Assert.Equal("echec", (await delai.EnvoyerAsync(signe, CancellationToken.None)).Resultat);
        using var arret = new CancellationTokenSource();
        await arret.CancelAsync();
        using var annule = new ClientVitrine(new HttpClient(new Gestionnaire((_, _) => throw new TaskCanceledException("arrêt"))) { BaseAddress = new Uri("https://v:5097") });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => annule.EnvoyerAsync(signe, arret.Token));
    }

    [Fact]
    public void Client_reel_refuse_une_configuration_incomplete()
    {
        Assert.Throws<InvalidOperationException>(() => ClientVitrine.Creer(new OptionsPublicationVitrine(), null));
        Assert.Throws<InvalidOperationException>(() => ClientVitrine.Creer(new OptionsPublicationVitrine { Adresse = "https://v:5097" }, null));
        Assert.Throws<InvalidOperationException>(() => ClientVitrine.Creer(new OptionsPublicationVitrine { Adresse = "https://v:5097", CertificatClient = Path.Combine(dossier, "x.pfx") }, null));
        Assert.Equal("ab12cd", ClientVitrine.NormaliserEmpreinte("AB:12:CD"));
        Assert.Null(ClientVitrine.NormaliserEmpreinte(" "));
    }

    [Fact]
    public void Reglages_verifies_et_reprises_conformes_a_la_decision()
    {
        var o = new OptionsPublicationVitrine();
        Assert.False(o.Active);
        Assert.Equal(5, o.CycleMinutes);
        Assert.Equal(60, o.BattementMinutes);
        o.Verifier();
        Assert.Equal([1, 2, 5, 10], OptionsPublicationVitrine.Reprises.Select(t => (int)t.TotalMinutes));
        Assert.Equal(TimeSpan.Zero, MoteurPublicationVitrine.DelaiReprise(5));
        Assert.Throws<InvalidOperationException>(() => new OptionsPublicationVitrine { CycleMinutes = 0 }.Verifier());
        Assert.Throws<InvalidOperationException>(() => new OptionsPublicationVitrine { BattementMinutes = 2 }.Verifier());
        Assert.Throws<InvalidOperationException>(() => new OptionsPublicationVitrine { Adresse = "http://v:5097" }.Verifier());
        new OptionsPublicationVitrine { Adresse = "https://v:5097" }.Verifier();
    }

    [Theory]
    [InlineData(null, "fr")]
    [InlineData("", "fr")]
    [InlineData("ar", "ar")]
    [InlineData(" EN ", "en")]
    [InlineData("zz", "fr")]
    public void Langue_de_la_charte_fr_ar_en_et_francais_par_defaut(string? demandee, string attendue) =>
        Assert.Equal(attendue, VitrinePoste.Langue(demandee));
}
