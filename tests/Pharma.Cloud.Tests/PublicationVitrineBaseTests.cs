using System.IO.Compression;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Pharma.Cloud.Api.Vitrine;
using Pharma.Shared.Vitrine;
using Pharma.Vitrine;
using Pharma.Vitrine.Donnees;
using Pharma.Vitrine.Ingestion;
using BaseCentraleJetable = Pharma.Cloud.Tests.DescendantsMutuV1Tests.BaseCentraleJetable;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Tracodex Qarib, lot C2, avec une base centrale jetable : l'instantané de la base est numéroté, signé, envoyé au VRAI service d'ingestion
/// de la vitrine (en mémoire, sans réseau : mêmes contrôles de clé, de signature, de forme canonique, de fenêtre et de contenu) puis lu
/// par son index ; le journal des envois, la reprise (« deja_recu »), la purge par le rôle de l'API et les routes du poste (état et charte)
/// sont essayés sur les fonctions des scripts 080 et 082.
/// </summary>
public sealed class PublicationVitrineBaseTests : IDisposable
{
    private const string Officine = "0c2c2c2c-0000-0000-0000-000000000082";
    private const string Autre = "0c2c2c2c-0000-0000-0000-000000000083";
    private const string Mdp = "un mot de passe assez long 123";

    private readonly string dossier = Path.Combine(Path.GetTempPath(), "vitrine-c2-base-" + Guid.NewGuid().ToString("N"));
    private readonly List<IDisposable> aLiberer = [];

    public void Dispose()
    {
        foreach (var d in aLiberer) d.Dispose();
        try { Directory.Delete(dossier, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static async Task Executer(NpgsqlDataSource db, string sql)
    {
        await using var cmd = db.CreateCommand(sql);
        await cmd.ExecuteNonQueryAsync();
    }

    private static string Empreinte(string chemin) => Convert.ToHexStringLower(SHA256.HashData(
        X509CertificateLoader.LoadPkcs12FromFile(chemin, Mdp).RawData));

    /// <summary>Une officine publiable (accord, fiche, horaires, commune, synchronisation récente), une autre sans accord, un certificat chacune ; service ouvert.</summary>
    private static Task Semer(NpgsqlDataSource db) => Executer(db, $$"""
        INSERT INTO officine (id, libelle) VALUES ('{{Officine}}', 'Officine C2'), ('{{Autre}}', 'Officine C2 sans accord');
        INSERT INTO certificat (empreinte, officine_id, serveur, numero_serie, echeance) VALUES
            (repeat('a', 63) || '1', '{{Officine}}', 'principal', '9921', now() + interval '1 year'),
            (repeat('b', 63) || '1', '{{Autre}}', 'principal', '9922', now() + interval '1 year');
        INSERT INTO reseau_officine (officine_id, nom, telephone, wilaya_code, commune, commune_id, adresse) VALUES
            ('{{Officine}}', 'Nom interne', '0299999999', '16', 'Bab El Oued', 557, 'Adresse interne'),
            ('{{Autre}}', 'Nom interne 2', '0299999998', '16', 'Bab El Oued', 557, 'Adresse interne 2');
        SELECT set_config('app.officine_id', '{{Officine}}', true);
        INSERT INTO vitrine_publication (officine_id, id, sync_epoque, sync_numero, nom_public, adresse_publique, telephone_1, feries, accord,
                                         charte_version, charte_empreinte, accord_le, accord_par, modifie_le)
        SELECT '{{Officine}}', 1, 1, 1, 'Pharmacie C2 – مثال', '12 rue de l''Exemple', '0210000000', 'ferme', true,
               1, c.empreinte_fr, now() - interval '2 hours', 1, now() FROM vitrine_charte c WHERE c.version = 1;
        INSERT INTO vitrine_horaire (officine_id, jour, plage, sync_epoque, sync_numero, debut_min, fin_min, modifie_le) VALUES
            ('{{Officine}}', 1, 1, 1, 2, 480, 750, now()), ('{{Officine}}', 1, 2, 1, 3, 840, 1140, now());
        INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES ('{{Officine}}', 1, 3, now());
        SELECT set_config('app.officine_id', '', true);
        UPDATE vitrine_reglage SET active = true, conditions_levees = true, active_le = now() - interval '1 hour';
        """);

    /// <summary>Client qui remet l'instantané signé au vrai service d'ingestion de la vitrine, comme le ferait le port d'ingestion (corps gzip, en-têtes).</summary>
    private sealed class ClientVersIngestion(ServiceIngestion service, X509Certificate2 certificat) : IClientVitrine
    {
        public List<ResultatIngestion> Reponses { get; } = [];

        public async Task<ReponseVitrine> EnvoyerAsync(InstantaneSigne i, CancellationToken ct)
        {
            using var m = new MemoryStream();
            using (var gz = new GZipStream(m, CompressionLevel.Optimal, leaveOpen: true)) gz.Write(i.Octets);
            var corps = m.ToArray();
            var r = await service.RecevoirAsync(new DemandeIngestion(certificat, "gzip", i.CleId, i.Signature, i.Numero.ToString(), i.Empreinte, corps.Length,
                new MemoryStream(corps)), ct);
            Reponses.Add(r);
            return r.Succes ? new ReponseVitrine(r.Code, 200, null, 1) : new ReponseVitrine(r.Statut is 408 or 429 or >= 500 ? "echec" : "refuse", r.Statut, r.Code, 1);
        }
    }

    [FactBaseCentrale]
    public async Task Bout_en_bout_instantane_de_la_base_signe_recu_par_la_vitrine_et_lu_dans_son_index()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        await Semer(db);

        // Clé de signature : fichier chiffré + clé publique enregistrée par la base (identifiant calculé de la même façon)
        var cle = CleSignatureVitrine.Generer(Path.Combine(dossier, "cles"), Mdp);
        aLiberer.Add(cle);
        await using (var cmd = db.CreateCommand("SELECT cloud_vitrine_cle_enregistrer($1, 'principale')"))
        {
            cmd.Parameters.AddWithValue(cle.PubliqueBase64);
            Assert.Equal(cle.Id, (string)(await cmd.ExecuteScalarAsync())!);
        }

        // Vrai service d'ingestion de la vitrine : clé publique connue, certificat client épinglé par son empreinte
        var chemin = Path.Combine(dossier, "client.pfx");
        var empreinteClient = CertificatClientVitrine.Creer(chemin, Mdp, "central-essai", DateTimeOffset.UtcNow);
        Assert.Equal(empreinteClient, Empreinte(chemin));
        var certificat = X509CertificateLoader.LoadPkcs12FromFile(chemin, Mdp);
        aLiberer.Add(certificat);
        var options = new OptionsVitrine { Dossier = Path.Combine(dossier, "vitrine"), Ouverte = true };
        options.Ingestion.EmpreintesClients.Add(empreinteClient);
        var etat = new EtatCourant();
        var service = new ServiceIngestion(options, [ClePubliqueVitrine.Depuis(cle.PubliqueBase64, "principale")],
            new StockInstantanes(options.Dossier, options.Ingestion.InstantanesGardes), etat, TimeProvider.System, NullLogger<ServiceIngestion>.Instance);
        var client = new ClientVersIngestion(service, certificat);

        var horloge = new HorlogeEssai(DateTimeOffset.UtcNow);
        var moteur = new MoteurPublicationVitrine(new DepotVitrineSql(db), client, () => cle, new OptionsPublicationVitrine { Adresse = "https://127.0.0.1:5097" },
            horloge, NullLogger.Instance);
        var passage = await moteur.PasserAsync(CancellationToken.None);
        Assert.Equal(ActionPublication.Envoye, passage.Action);
        var r = Assert.Single(client.Reponses);
        Assert.Equal(200, r.Statut);
        Assert.Equal("applique", r.Code);

        // Lu par la vitrine : une officine publiée, référentiel complet, l'officine sans accord absente
        var index = etat.Index!;
        Assert.Equal(passage.Numero, index.Numero);
        Assert.Equal(FormatVitrineV1.EtatOuverte, index.Instantane.Etat);
        var o = Assert.Single(index.Instantane.Officines);
        Assert.Equal("Pharmacie C2 – مثال", o.Nom);
        Assert.Equal(1541, index.Instantane.Referentiel.Communes.Count);
        Assert.DoesNotContain("Nom interne", System.Text.Json.JsonSerializer.Serialize(index.Instantane), StringComparison.Ordinal);

        // Journal des envois de la base : un essai « applique », dernier appliqué lisible
        var dernier = await new DepotVitrineSql(db).DernierAppliqueAsync(CancellationToken.None);
        Assert.NotNull(dernier);
        Assert.Equal(passage.Numero, dernier.Numero);
        Assert.Equal("ouverte", dernier.Etat);
        await using (var cmd = db.CreateCommand("SELECT resultat, code_http, nb_officines FROM vitrine_envoi_essai s JOIN vitrine_envoi e USING (numero)"))
        await using (var lu = await cmd.ExecuteReaderAsync())
        {
            Assert.True(await lu.ReadAsync());
            Assert.Equal("applique", lu.GetString(0));
            Assert.Equal(200, lu.GetInt32(1));
            Assert.Equal(1, lu.GetInt32(2));
            Assert.False(await lu.ReadAsync());
        }

        // Contenu inchangé : la nouvelle date de génération ne compte pas, rien à renvoyer au cycle suivant (empreinte stable sur la vraie sortie de la base)
        horloge.Avancer(TimeSpan.FromMinutes(5));
        Assert.Equal(ActionPublication.RienAEnvoyer, (await moteur.PasserAsync(CancellationToken.None)).Action);
        Assert.Single(client.Reponses);

        // Retrait de l'accord : au cycle suivant l'envoi ne contient plus l'officine (mais le référentiel et l'état restent)
        await Executer(db, $$"""
            SELECT set_config('app.officine_id', '{{Officine}}', true);
            UPDATE vitrine_publication SET accord = false, charte_version = NULL, charte_empreinte = NULL, accord_le = NULL, accord_par = NULL WHERE officine_id = '{{Officine}}';
            SELECT set_config('app.officine_id', '', true);
            """);
        horloge.Avancer(TimeSpan.FromMinutes(5));
        var retire = await moteur.PasserAsync(CancellationToken.None);
        Assert.Equal(ActionPublication.Envoye, retire.Action);
        Assert.True(retire.Numero > passage.Numero);
        Assert.Empty(etat.Index!.Instantane.Officines);
        Assert.Equal(1541, etat.Index.Instantane.Referentiel.Communes.Count);
    }

    private sealed class HorlogeEssai(DateTimeOffset depart) : TimeProvider
    {
        private DateTimeOffset maintenant = depart;
        public override DateTimeOffset GetUtcNow() => maintenant;
        public void Avancer(TimeSpan d) => maintenant += d;
    }

    [FactBaseCentrale]
    public async Task Reprise_apres_succes_perdu_la_vitrine_repond_deja_recu_et_le_journal_garde_les_deux_essais()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        await Semer(db);
        var cle = CleSignatureVitrine.Generer(Path.Combine(dossier, "cles"), Mdp);
        aLiberer.Add(cle);
        await Executer(db, $"SELECT cloud_vitrine_cle_enregistrer('{cle.PubliqueBase64}', 'principale')");
        var chemin = Path.Combine(dossier, "client.pfx");
        var empreinteClient = CertificatClientVitrine.Creer(chemin, Mdp, "central-essai", DateTimeOffset.UtcNow);
        var certificat = X509CertificateLoader.LoadPkcs12FromFile(chemin, Mdp);
        aLiberer.Add(certificat);
        var options = new OptionsVitrine { Dossier = Path.Combine(dossier, "vitrine"), Ouverte = true };
        options.Ingestion.EmpreintesClients.Add(empreinteClient);
        var service = new ServiceIngestion(options, [ClePubliqueVitrine.Depuis(cle.PubliqueBase64, "principale")],
            new StockInstantanes(options.Dossier, options.Ingestion.InstantanesGardes), new EtatCourant(), TimeProvider.System, NullLogger<ServiceIngestion>.Instance);

        var depot = new DepotVitrineSql(db);
        var brut = FormatVitrineV1.Lire(System.Text.Encoding.UTF8.GetBytes(await depot.InstantaneJsonAsync(CancellationToken.None)));
        var signe = MoteurPublicationVitrine.Signer(brut, await depot.NumeroSuivantAsync(CancellationToken.None), cle);
        var client = new ClientVersIngestion(service, certificat);
        // Premier essai reçu par la vitrine (mais la réponse « se perd » côté central), puis reprise des MÊMES octets
        var premier = await client.EnvoyerAsync(signe, CancellationToken.None);
        var reprise = await client.EnvoyerAsync(signe, CancellationToken.None);
        Assert.Equal("applique", premier.Resultat);
        Assert.Equal("deja_recu", reprise.Resultat);
        await depot.NoterAsync(new EssaiEnvoi(signe.Numero, signe.GenereLe, signe.Empreinte, signe.Etat, signe.NbOfficines, signe.NbGardes, signe.Octets.Length, "echec", null, 30), CancellationToken.None);
        await depot.NoterAsync(new EssaiEnvoi(signe.Numero, signe.GenereLe, signe.Empreinte, signe.Etat, signe.NbOfficines, signe.NbGardes, signe.Octets.Length, "deja_recu", 200, 5), CancellationToken.None);
        // Une autre empreinte pour le même numéro est refusée par la base (jamais deux contenus pour un numéro)
        await Assert.ThrowsAsync<PostgresException>(() => depot.NoterAsync(new EssaiEnvoi(signe.Numero, signe.GenereLe, new string('0', 64), signe.Etat, 0, 0, 1, "echec", null, 1), CancellationToken.None));
        var d = await depot.DernierAppliqueAsync(CancellationToken.None);
        Assert.Equal(signe.Numero, d!.Numero);
        Assert.Equal(signe.Empreinte, d.Empreinte);

        // Même numéro, autre contenu : refusé définitivement par la vitrine (409 numero_ancien), classé « refuse » par le client
        var autre = MoteurPublicationVitrine.Signer(brut with { GenereLe = brut.GenereLe.AddSeconds(1) }, signe.Numero, cle);
        var refuse = await client.EnvoyerAsync(autre, CancellationToken.None);
        Assert.Equal("refuse", refuse.Resultat);
        Assert.Equal(409, refuse.CodeHttp);
        Assert.Equal("numero_ancien", refuse.Code);
    }

    [FactBaseCentrale]
    public async Task Purge_par_le_role_de_l_api_et_routes_du_poste_etat_et_charte()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        await Semer(db);
        var cert = new string('a', 63) + "1";

        // Charte : texte et empreinte SHA-256 du texte (le poste la recalcule), langue repliée sur le français
        var fr = await VitrinePoste.CharteAsync(db, Guid.Parse(Officine), cert, "fr", CancellationToken.None);
        Assert.NotNull(fr);
        Assert.Equal(1, fr.Version);
        Assert.Equal(Convert.ToHexStringLower(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(fr.Texte))), fr.Empreinte);
        var ar = await VitrinePoste.CharteAsync(db, Guid.Parse(Officine), cert, "ar", CancellationToken.None);
        Assert.NotEqual(fr.Texte, ar!.Texte);
        Assert.Equal(fr.Texte, (await VitrinePoste.CharteAsync(db, Guid.Parse(Officine), cert, "zz", CancellationToken.None))!.Texte);
        // Certificat d'une autre officine : refusé par la base (42501, la route répond 401)
        var refus = await Assert.ThrowsAsync<PostgresException>(() => VitrinePoste.CharteAsync(db, Guid.Parse(Officine), new string('b', 63) + "1", "fr", CancellationToken.None));
        Assert.Equal("42501", refus.SqlState);

        // État : service ouvert, publiée, depuis la date de l'accord ou de l'ouverture (la plus récente)
        var etat = await VitrinePoste.EtatAsync(db, Guid.Parse(Officine), cert, CancellationToken.None);
        Assert.True(etat.ServiceOuvert);
        Assert.True(etat.Publiee);
        Assert.Equal("ok", etat.Motif);
        Assert.Equal(1, etat.CharteVersionExigee);
        Assert.NotNull(etat.PublieeDepuis);
        Assert.InRange(DateTimeOffset.UtcNow - etat.PublieeDepuis.Value, TimeSpan.FromMinutes(50), TimeSpan.FromMinutes(70));   // ouverture il y a 1 h, accord il y a 2 h
        Assert.Null(etat.DernierEnvoi);

        // Sans accord : motif, jamais de date ; service coupé : « pas ouvert »
        var sans = await VitrinePoste.EtatAsync(db, Guid.Parse(Autre), new string('b', 63) + "1", CancellationToken.None);
        Assert.False(sans.Publiee);
        Assert.Equal("sans_accord", sans.Motif);
        Assert.Null(sans.PublieeDepuis);
        await Executer(db, "UPDATE vitrine_reglage SET active = false, conditions_levees = false");
        var coupe = await VitrinePoste.EtatAsync(db, Guid.Parse(Officine), cert, CancellationToken.None);
        Assert.False(coupe.ServiceOuvert);
        Assert.False(coupe.Publiee);
        Assert.Null(coupe.PublieeDepuis);

        // Dernier envoi appliqué visible au poste ; purge appelée comme le fait le service (92 jours) : le dernier appliqué reste
        var depot = new DepotVitrineSql(db);
        var numero = await depot.NumeroSuivantAsync(CancellationToken.None);
        await depot.NoterAsync(new EssaiEnvoi(numero, DateTimeOffset.UtcNow.AddDays(-200), new string('1', 64), "fermee", 0, 0, 10, "applique", 200, 5), CancellationToken.None);
        var numero2 = await depot.NumeroSuivantAsync(CancellationToken.None);
        await depot.NoterAsync(new EssaiEnvoi(numero2, DateTimeOffset.UtcNow.AddDays(-300), new string('2', 64), "fermee", 0, 0, 10, "refuse", 403, 5), CancellationToken.None);
        Assert.NotNull((await VitrinePoste.EtatAsync(db, Guid.Parse(Officine), cert, CancellationToken.None)).DernierEnvoi);
        Assert.Equal(1, await depot.PurgerAsync(PublicationVitrine.JoursJournal, CancellationToken.None));
        Assert.Equal(numero, (await depot.DernierAppliqueAsync(CancellationToken.None))!.Numero);
    }
}
