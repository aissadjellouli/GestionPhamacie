using System.Globalization;
using System.Net;
using System.Text;
using System.Text.Json;
using Pharma.Cloud.Api.Patients;
using Pharma.Shared.Patient;

namespace Pharma.Cloud.Tests;

/// <summary>Client HTTPS du relais (lot C5) : signature ECDSA, numéros croissants par canal, idempotence, erreurs, clé de signature chiffrée.</summary>
public sealed class ClientRelaisPatientTests : IDisposable
{
    private readonly CleSignatureRelais cle = CleSignatureRelais.Ephemere();
    private readonly string dossier = Path.Combine(Path.GetTempPath(), "relais-patient-c5-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        cle.Dispose();
        try { Directory.Delete(dossier, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private sealed record Requete(string Methode, string Chemin, Dictionary<string, string> En, byte[] Corps);

    private sealed class Gestionnaire(Func<Requete, (HttpStatusCode, byte[], string)> reponse) : HttpMessageHandler
    {
        public List<Requete> Requetes { get; } = [];
        private readonly object verrou = new();

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage requete, CancellationToken ct)
        {
            var corps = requete.Content is null ? [] : await requete.Content.ReadAsByteArrayAsync(ct);
            var en = requete.Headers.ToDictionary(h => h.Key, h => h.Value.First(), StringComparer.OrdinalIgnoreCase);
            var r = new Requete(requete.Method.Method, "/" + requete.RequestUri!.AbsolutePath.TrimStart('/'), en, corps);
            lock (verrou) Requetes.Add(r);
            var (statut, octets, type) = reponse(r);
            var m = new HttpResponseMessage(statut) { Content = new ByteArrayContent(octets) };
            m.Content.Headers.ContentType = new System.Net.Http.Headers.MediaTypeHeaderValue(type);
            return m;
        }
    }

    private ClientRelaisPatient Client(Gestionnaire g) =>
        new(new HttpClient(g) { BaseAddress = new Uri("https://127.0.0.1:5099/") }, cle, TimeProvider.System);

    private static byte[] Json<T>(T v) => JsonSerializer.SerializeToUtf8Bytes(v, JsonRelais.Options);

    private bool Signature(Requete r, long numeroSigne)
    {
        var date = long.Parse(r.En[SignatureRelais.EnteteDate], CultureInfo.InvariantCulture);
        return SignatureRelais.Verifier(r.Methode, r.Chemin, numeroSigne, date, r.Corps, r.En[SignatureRelais.EnteteCle], r.En[SignatureRelais.EnteteSignature],
            [ClePubliqueRelais.Depuis(cle.PubliqueBase64, "principale")]);
    }

    [Fact]
    public async Task La_releve_est_signee_avec_son_numero_et_la_cle_d_idempotence_est_l_empreinte_du_corps()
    {
        var g = new Gestionnaire(_ => (HttpStatusCode.OK, Json(new ReponseReleveV1(SignatureRelais.Format, [], false)), "application/json"));
        var reponse = await Client(g).ReleverAsync(new DemandeReleveV1(SignatureRelais.Format, [1, 2], 50), default);
        Assert.Empty(reponse.Elements);
        var r = Assert.Single(g.Requetes);
        Assert.Equal(("POST", SignatureRelais.RouteReleve), (r.Methode, r.Chemin));
        Assert.Equal(cle.Id, r.En[SignatureRelais.EnteteCle]);
        Assert.Equal(SignatureRelais.Empreinte(r.Corps), r.En[SignatureRelais.EnteteIdempotence]);
        Assert.True(Signature(r, long.Parse(r.En[SignatureRelais.EnteteNumero], CultureInfo.InvariantCulture)), "signature valide pour le numéro envoyé");
        Assert.False(Signature(r, 1), "la signature est liée au numéro : un autre numéro est refusé");
        var demande = JsonSerializer.Deserialize<DemandeReleveV1>(r.Corps, JsonRelais.Options)!;
        Assert.Equal([1L, 2], demande.Accuses);
        Assert.Equal(50, demande.Limite);
        Assert.True(Math.Abs(long.Parse(r.En[SignatureRelais.EnteteDate], CultureInfo.InvariantCulture) - DateTimeOffset.UtcNow.ToUnixTimeSeconds()) < 5);
    }

    [Fact]
    public async Task Les_numeros_sont_strictement_croissants_par_canal_meme_en_parallele()
    {
        var g = new Gestionnaire(r => (HttpStatusCode.OK, r.Chemin == SignatureRelais.RouteReleve
            ? Json(new ReponseReleveV1(SignatureRelais.Format, [], false)) : Json(new ReponseEvenementsV1(SignatureRelais.Format, [])), "application/json"));
        var client = Client(g);
        var lot = new LotEvenementsV1(SignatureRelais.Format, []);
        await Task.WhenAll(Enumerable.Range(0, 30).Select(i => i % 3 == 0
            ? (Task)client.ReleverAsync(new DemandeReleveV1(SignatureRelais.Format, [], 10), default) : client.EvenementsAsync(lot, default)));
        foreach (var chemin in new[] { SignatureRelais.RouteReleve, SignatureRelais.RouteEvenements })
        {
            var numeros = g.Requetes.Where(r => r.Chemin == chemin).Select(r => long.Parse(r.En[SignatureRelais.EnteteNumero], CultureInfo.InvariantCulture)).ToList();
            Assert.NotEmpty(numeros);
            Assert.Equal(numeros.Order(), numeros);                       // arrivés dans l'ordre : un appel à la fois par canal
            Assert.Equal(numeros.Count, numeros.Distinct().Count());
            Assert.True(numeros.Zip(numeros.Skip(1), (a, b) => b > a).All(x => x), "strictement croissants");
        }
    }

    [Fact]
    public async Task Un_morceau_est_lu_en_get_avec_le_numero_zero_et_une_signature_sur_un_corps_vide()
    {
        var ordonnance = Guid.NewGuid();
        var g = new Gestionnaire(r => r.Chemin.EndsWith("/0", StringComparison.Ordinal) ? (HttpStatusCode.OK, [1, 2, 3], "application/octet-stream") : (HttpStatusCode.NotFound, [], "application/json"));
        var client = Client(g);
        Assert.Equal([1, 2, 3], await client.MorceauAsync(ordonnance, 2, 0, default));
        var r = g.Requetes[0];
        Assert.Equal(("GET", SignatureRelais.RouteEnveloppe(ordonnance, 2, 0)), (r.Methode, r.Chemin));
        Assert.Equal("0", r.En[SignatureRelais.EnteteNumero]);
        Assert.True(Signature(r, 0));
        Assert.Null(await client.MorceauAsync(ordonnance, 2, 1, default));   // 404 : effacé ou annulé
    }

    [Fact]
    public async Task Les_refus_rendent_le_code_stable_du_service_et_distinguent_les_pannes_passageres()
    {
        var statut = HttpStatusCode.Forbidden;
        var g = new Gestionnaire(_ => (statut, Encoding.UTF8.GetBytes("""{"type":"x","title":"Refusé","status":403,"code":"signature"}"""), "application/problem+json"));
        var client = Client(g);
        var e = await Assert.ThrowsAsync<RelaisPatientException>(() => client.ReleverAsync(new DemandeReleveV1(SignatureRelais.Format, [], 10), default));
        Assert.Equal((403, "signature", false), (e.Statut, e.Code, e.Transitoire));
        statut = HttpStatusCode.ServiceUnavailable;
        e = await Assert.ThrowsAsync<RelaisPatientException>(() => client.SanteAsync(default));
        Assert.True(e.Transitoire);
        statut = HttpStatusCode.TooManyRequests;
        e = await Assert.ThrowsAsync<RelaisPatientException>(() => client.EvenementsAsync(new LotEvenementsV1(SignatureRelais.Format, []), default));
        Assert.True(e.Transitoire);
    }

    [Fact]
    public async Task Une_panne_reseau_ou_une_reponse_illisible_sont_des_erreurs_du_relais_sans_detail()
    {
        var reseau = new HttpClient(new Panne()) { BaseAddress = new Uri("https://127.0.0.1:5099/") };
        var e = await Assert.ThrowsAsync<RelaisPatientException>(() => new ClientRelaisPatient(reseau, cle, TimeProvider.System).SanteAsync(default));
        Assert.Equal((0, "HttpRequestException", true), (e.Statut, e.Code, e.Transitoire));
        Assert.DoesNotContain("127.0.0.1", e.Message, StringComparison.Ordinal);

        var g = new Gestionnaire(_ => (HttpStatusCode.OK, Encoding.UTF8.GetBytes("pas du json"), "application/json"));
        var illisible = await Assert.ThrowsAsync<RelaisPatientException>(() => Client(g).ReleverAsync(new DemandeReleveV1(SignatureRelais.Format, [], 10), default));
        Assert.Equal("reponse_illisible", illisible.Code);
    }

    private sealed class Panne : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage requete, CancellationToken ct) => throw new HttpRequestException("connexion refusée vers 127.0.0.1");
    }

    [Fact]
    public async Task Les_evenements_et_la_releve_sont_lisibles_en_retour_avec_leurs_types()
    {
        var o = Guid.NewGuid();
        var g = new Gestionnaire(r => r.Chemin == SignatureRelais.RouteReleve
            ? (HttpStatusCode.OK, Json(new ReponseReleveV1(SignatureRelais.Format, [new ElementAnnulationV1(9, o, "0123456789abcdef0123456789abcdef")], true)), "application/json")
            : (HttpStatusCode.OK, Json(new ReponseEvenementsV1(SignatureRelais.Format, [new ResultatEvenementV1(Guid.Empty, "ok", null, new DonneesActivationV1("ps", "Fatima", "4521", "fr"))])), "application/json"));
        var client = Client(g);
        var releve = await client.ReleverAsync(new DemandeReleveV1(SignatureRelais.Format, [], 10), default);
        Assert.True(releve.Reste);
        Assert.Equal(o, Assert.IsType<ElementAnnulationV1>(Assert.Single(releve.Elements)).OrdonnanceId);
        var evenements = await client.EvenementsAsync(new LotEvenementsV1(SignatureRelais.Format, [new EvenementSuspensionV1(Guid.NewGuid(), "0123456789abcdef0123456789abcdef")]), default);
        Assert.Equal("4521", Assert.Single(evenements.Resultats).Donnees!.QuatreDerniers);
        var corps = Encoding.UTF8.GetString(g.Requetes.Last().Corps);
        Assert.Contains("\"type\":\"suspension\"", corps, StringComparison.Ordinal);
        Assert.DoesNotContain("telephone", corps, StringComparison.OrdinalIgnoreCase);
    }

    // ------------------------------------------------------------------------------------------------------------ clé de signature

    [Fact]
    public void La_cle_de_signature_est_chiffree_rechargeable_et_jamais_remplacee()
    {
        const string mdp = "un mot de passe assez long 123";
        var dir = Path.Combine(dossier, "cles");
        string id, publique;
        using (var generee = CleSignatureRelais.Generer(dir, mdp))
        {
            (id, publique) = (generee.Id, generee.PubliqueBase64);
            Assert.Equal(16, id.Length);
        }
        var contenu = File.ReadAllText(CleSignatureRelais.Chemin(dir));
        Assert.Contains("BEGIN ENCRYPTED PRIVATE KEY", contenu, StringComparison.Ordinal);   // jamais en clair
        using (var rechargee = CleSignatureRelais.Charger(dir, mdp)!)
        {
            Assert.Equal((id, publique), (rechargee.Id, rechargee.PubliqueBase64));
            var signature = rechargee.Signer("POST", "/relais/v1/releve", 5, 1_800_000_000, [1, 2, 3]);
            Assert.True(SignatureRelais.Verifier("POST", "/relais/v1/releve", 5, 1_800_000_000, [1, 2, 3], id, signature, [ClePubliqueRelais.Depuis(publique, "principale")]));
            Assert.False(SignatureRelais.Verifier("POST", "/relais/v1/releve", 6, 1_800_000_000, [1, 2, 3], id, signature, [ClePubliqueRelais.Depuis(publique, "principale")]));
        }
        Assert.Throws<InvalidOperationException>(() => CleSignatureRelais.Generer(dir, mdp));
        Assert.ThrowsAny<System.Security.Cryptography.CryptographicException>(() => CleSignatureRelais.Charger(dir, "un autre mot de passe assez long"));
        Assert.Null(CleSignatureRelais.Charger(Path.Combine(dossier, "absent"), mdp));
    }

    [Fact]
    public void La_cle_et_le_certificat_ne_se_creent_pas_dans_le_depot_et_exigent_un_mot_de_passe_solide()
    {
        var racine = Pharma.Cloud.Tests.Depot.Racine();
        Assert.ThrowsAny<Exception>(() => CleSignatureRelais.Generer(Path.Combine(racine, "cles-patient"), "un mot de passe assez long 123"));
        Assert.ThrowsAny<Exception>(() => CleSignatureRelais.Generer(Path.Combine(dossier, "faible"), "court"));
    }

    [Fact]
    public void Le_dossier_des_cles_est_celui_du_reglage_sinon_un_sous_dossier_du_serveur_central()
    {
        Assert.Equal(Path.Combine("C:\\central", "cles-patient"), CleSignatureRelais.Dossier(null, "C:\\central"));
        Assert.Equal("D:\\autre", CleSignatureRelais.Dossier("D:\\autre", "C:\\central"));
    }
}
