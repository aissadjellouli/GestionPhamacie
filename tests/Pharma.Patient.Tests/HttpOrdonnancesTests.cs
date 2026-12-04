using System.Net;
using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pharma.Patient.Relais;
using Pharma.Shared.Patient;

namespace Pharma.Patient.Tests;

/// <summary>Service patient réel : port public (HTTP) et port de relais (HTTPS, certificat client du central épinglé), sur la base d'essai.</summary>
public sealed class ServeurComplet : IAsyncDisposable
{
    public const int MorceauMax = 128 * 1024;

    public required WebApplication App { get; init; }
    public required HttpClient Public { get; init; }
    public required HttpClient Relais { get; init; }
    public required JournalMemoire Journal { get; init; }
    public required OptionsPatient Options { get; init; }
    public required CentralEssai Central { get; init; }
    public required X509Certificate2 CertificatServeur { get; init; }
    public required Uri AdresseRelais { get; init; }

    public static async Task<ServeurComplet> DemarrerAsync(FixtureBase fixture, Action<OptionsPatient>? regler = null)
    {
        var central = new CentralEssai();
        var o = AideOrdonnances.Options();
        o.Ordonnances.TailleMorceauMaxOctets = MorceauMax;   // le service refuse une limite qui ferait dépasser 400 morceaux à une enveloppe maximale
        o.Public.Port = 0;
        o.Relais.Port = 0;
        o.Relais.EmpreintesClients.Add(central.Empreinte);
        o.Relais.ClesPubliques.Add(new OptionsClePublique { Cle = Convert.ToBase64String(central.Cle.ExportSubjectPublicKeyInfo()), Role = "principale" });
        regler?.Invoke(o);
        var certificat = CentralEssai.CertificatServeur();
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        var journal = new JournalMemoire();
        builder.Logging.AddProvider(journal);
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
        var app = ServeurPatient.Construire(builder, o, new OptionsConstruction { Coffre = fixture.Coffre, Source = fixture.Source, SansEntretien = true, CertificatRelais = certificat });
        await app.StartAsync();
        var adresses = app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.ToList();
        var http = new Uri(adresses.Single(a => a.StartsWith("http://", StringComparison.Ordinal)));
        var https = new Uri(adresses.Single(a => a.StartsWith("https://", StringComparison.Ordinal)));
        var serveur = new ServeurComplet
        {
            App = app,
            Public = new HttpClient { BaseAddress = http },
            Journal = journal,
            Options = o,
            Central = central,
            CertificatServeur = certificat,
            AdresseRelais = https,
            Relais = Client(central.Certificat, certificat, https),
        };
        return serveur;
    }

    public static HttpClient Client(X509Certificate2? certificatClient, X509Certificate2 certificatServeur, Uri adresse)
    {
        var handler = new HttpClientHandler
        {
            ClientCertificateOptions = ClientCertificateOption.Manual,
            ServerCertificateCustomValidationCallback = (_, cert, _, _) => cert is not null && cert.Thumbprint == certificatServeur.Thumbprint,
        };
        if (certificatClient is not null) handler.ClientCertificates.Add(certificatClient);
        return new HttpClient(handler) { BaseAddress = adresse };
    }

    public HttpClient RelaisAvec(X509Certificate2? certificat) => Client(certificat, CertificatServeur, AdresseRelais);

    /// <summary>Requête HTTP portant les en-têtes signés d'un appel du central.</summary>
    public static HttpRequestMessage Requete(DemandeRelais d)
    {
        var r = new HttpRequestMessage(new HttpMethod(d.Methode), d.Chemin);
        if (d.Corps.Length > 0)
        {
            r.Content = new ByteArrayContent(d.Corps);
            r.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json");
        }
        void Poser(string nom, string? valeur) { if (valeur is not null) r.Headers.TryAddWithoutValidation(nom, valeur); }
        Poser(SignatureRelais.EnteteCle, d.Cle);
        Poser(SignatureRelais.EnteteSignature, d.Signature);
        Poser(SignatureRelais.EnteteNumero, d.Numero);
        Poser(SignatureRelais.EnteteDate, d.Date);
        Poser(SignatureRelais.EnteteIdempotence, d.Idempotence);
        return r;
    }

    public HttpRequestMessage Json(HttpMethod methode, string chemin, object? corps = null, string? cookie = null, string? origine = null)
    {
        var r = new HttpRequestMessage(methode, "/api/patient/v1" + chemin);
        if (corps is not null) r.Content = new StringContent(JsonSerializer.Serialize(corps), Encoding.UTF8, "application/json");
        if (cookie is not null) r.Headers.Add("Cookie", $"{Options.Sessions.NomCookie}={cookie}");
        if (origine is not null) r.Headers.Add("Origin", origine);
        return r;
    }

    public HttpRequestMessage Octets(string chemin, byte[] corps, string? cookie, string type = "application/octet-stream")
    {
        var r = new HttpRequestMessage(HttpMethod.Post, "/api/patient/v1" + chemin) { Content = new ByteArrayContent(corps) };
        r.Content.Headers.ContentType = new MediaTypeHeaderValue(type);
        if (cookie is not null) r.Headers.Add("Cookie", $"{Options.Sessions.NomCookie}={cookie}");
        return r;
    }

    public async Task<ReponseEvenementsV1> EvenementsAsync(params EvenementRelaisV1[] evenements)
    {
        var r = await Relais.SendAsync(Requete(Central.Evenements(DateTimeOffset.UtcNow, evenements)));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return JsonSerializer.Deserialize<ReponseEvenementsV1>(await r.Content.ReadAsStringAsync(), JsonRelais.Options)!;
    }

    public async Task<ReponseReleveV1> ReleverAsync(IEnumerable<long>? accuses = null)
    {
        var r = await Relais.SendAsync(Requete(Central.Releve(DateTimeOffset.UtcNow, accuses)));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return JsonSerializer.Deserialize<ReponseReleveV1>(await r.Content.ReadAsStringAsync(), JsonRelais.Options)!;
    }

    public async ValueTask DisposeAsync()
    {
        Public.Dispose();
        Relais.Dispose();
        await App.StopAsync();
        await App.DisposeAsync();
        CertificatServeur.Dispose();
        Central.Dispose();
    }
}

/// <summary>De bout en bout par HTTP : port public pour le patient, port de relais (TLS, certificat épinglé, signatures) pour le central.</summary>
public class HttpOrdonnancesTests(FixtureBase fixture) : IClassFixture<FixtureBase>
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    private static string Code(JsonElement e) => e.GetProperty("code").GetString()!;

    private static string JetonDuCookie(HttpResponseMessage r, string nom) =>
        r.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(nom + "=", StringComparison.Ordinal))[(nom.Length + 1)..].Split(';')[0];

    /// <summary>Compte créé par l'API publique puis activé « au comptoir » par un événement du central.</summary>
    private static async Task<(string Cookie, string Pseudonyme, string Telephone, string Code)> CompteActifAsync(ServeurComplet s, string prenom = "Fatima")
    {
        var tel = Contexte.NumeroUnique();
        var r = await s.Public.SendAsync(s.Json(HttpMethod.Post, "/comptes", new { telephone = tel, prenom, versionConditions = s.Options.Textes.VersionConditions }));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var cookie = JetonDuCookie(r, s.Options.Sessions.NomCookie);
        var code = (await Json(r)).GetProperty("activation").GetProperty("code").GetString()!;
        var activation = (await s.EvenementsAsync(new EvenementActivationConfirmerV1(Guid.NewGuid(), code, "off-1"))).Resultats.Single();
        Assert.Equal("ok", activation.Statut);
        return (cookie, activation.Donnees!.Pseudonyme, tel, code);
    }

    [FactBase]
    public async Task Le_port_de_relais_exige_le_certificat_epingle_et_les_deux_ports_ne_se_melangent_pas()
    {
        await using var s = await ServeurComplet.DemarrerAsync(fixture);
        var sante = await s.Relais.GetAsync("/sante");
        Assert.Equal(HttpStatusCode.OK, sante.StatusCode);
        Assert.Equal("ok", (await Json(sante)).GetProperty("etat").GetString());
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await s.Relais.PostAsync("/sante", new StringContent("{}"))).StatusCode);

        using (var sans = s.RelaisAvec(null))
        {
            var r = await sans.GetAsync("/sante");
            Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
            Assert.Equal("certificat", Code(await Json(r)));
            Assert.Equal(HttpStatusCode.Unauthorized, (await sans.SendAsync(ServeurComplet.Requete(s.Central.Releve(DateTimeOffset.UtcNow)))).StatusCode);
        }
        using (var etranger = s.RelaisAvec(s.Central.CertificatEtranger))
            Assert.Equal(HttpStatusCode.Unauthorized, (await etranger.SendAsync(ServeurComplet.Requete(s.Central.Releve(DateTimeOffset.UtcNow)))).StatusCode);

        // Le port de relais ne sert pas les routes publiques, ni l'inverse
        Assert.Equal(HttpStatusCode.NotFound, (await s.Relais.GetAsync("/api/patient/v1/avertissement")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Relais.GetAsync("/inconnue")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Public.GetAsync("/relais/v1/enveloppes/" + Guid.NewGuid() + "/1/0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Public.PostAsync("/relais/v1/releve", new StringContent("{}", Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await s.Relais.GetAsync("/relais/v1/releve")).StatusCode);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, (await s.Relais.PostAsync("/relais/v1/enveloppes/" + Guid.NewGuid() + "/1/0", new StringContent("{}"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Relais.GetAsync("/relais/v1/enveloppes/pas-un-guid/1/0")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Relais.GetAsync("/relais/v1/enveloppes/" + Guid.NewGuid() + "/4/0")).StatusCode);
    }

    [FactBase]
    public async Task Rejeu_et_idempotence_par_HTTP_avec_problemes_en_problem_json()
    {
        await using var s = await ServeurComplet.DemarrerAsync(fixture);
        var n = CentralEssai.Numero();
        var demande = s.Central.Releve(DateTimeOffset.UtcNow, numero: n);
        var premier = await s.Relais.SendAsync(ServeurComplet.Requete(demande));
        Assert.Equal(HttpStatusCode.OK, premier.StatusCode);
        Assert.False(premier.Headers.Contains("X-Qarib-Resultat"));
        var corps = await premier.Content.ReadAsStringAsync();
        var rejeu = await s.Relais.SendAsync(ServeurComplet.Requete(demande));
        Assert.Equal(HttpStatusCode.OK, rejeu.StatusCode);
        Assert.Equal("deja_recu", rejeu.Headers.GetValues("X-Qarib-Resultat").Single());
        Assert.Equal(corps, await rejeu.Content.ReadAsStringAsync());

        var ancien = await s.Relais.SendAsync(ServeurComplet.Requete(s.Central.Releve(DateTimeOffset.UtcNow, numero: n - 1)));
        Assert.Equal(HttpStatusCode.Conflict, ancien.StatusCode);
        Assert.Equal("application/problem+json", ancien.Content.Headers.ContentType!.MediaType);
        Assert.Equal("numero_ancien", Code(await Json(ancien)));
        Assert.Equal("no-store", ancien.Headers.CacheControl!.ToString());

        var mauvaiseSignature = ServeurComplet.Requete(s.Central.Releve(DateTimeOffset.UtcNow) with { Signature = Convert.ToBase64String(new byte[64]) });
        var refus = await s.Relais.SendAsync(mauvaiseSignature);
        Assert.Equal(HttpStatusCode.Forbidden, refus.StatusCode);
        Assert.Equal("signature", Code(await Json(refus)));
    }

    [FactBase]
    public async Task Corps_du_relais_borne()
    {
        await using var s = await ServeurComplet.DemarrerAsync(fixture, o => o.Relais.CorpsMaxOctets = 1024);
        var gros = s.Central.Signer("POST", SignatureRelais.RouteReleve, new byte[3000], DateTimeOffset.UtcNow, CentralEssai.Numero());
        var r = await s.Relais.SendAsync(ServeurComplet.Requete(gros));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, r.StatusCode);
        Assert.Equal("trop_gros", Code(await Json(r)));
    }

    [FactBase]
    public async Task Parcours_complet_du_patient_et_du_central_sans_donnee_personnelle_dans_les_journaux()
    {
        await using var s = await ServeurComplet.DemarrerAsync(fixture);
        var commune = 50_000 + Random.Shared.Next(0, 9_000);
        var a = OfficineEssai.Adherente("of" + Guid.NewGuid().ToString("N")[..10], commune);
        var b = OfficineEssai.Adherente("of" + Guid.NewGuid().ToString("N")[..10], commune, "31", "Oran");
        var loin = OfficineEssai.Adherente("of" + Guid.NewGuid().ToString("N")[..10], commune + 1);
        Assert.Equal("ok", (await s.EvenementsAsync(new EvenementOfficinesV1(Guid.NewGuid(), [a, b, loin]))).Resultats.Single().Statut);

        var (cookie, pseudonyme, telephone, codeActivation) = await CompteActifAsync(s, "Zohra");

        // Annuaire de la commune, avec les clés publiques
        var officines = await Json(await s.Public.SendAsync(s.Json(HttpMethod.Get, "/officines?commune=" + commune, cookie: cookie)));
        Assert.Equal(2, officines.GetArrayLength());
        Assert.Equal(87, officines[0].GetProperty("clePublique").GetString()!.Length);
        Assert.Equal(HttpStatusCode.Unauthorized, (await s.Public.SendAsync(s.Json(HttpMethod.Get, "/officines?commune=" + commune))).StatusCode);

        // Création de l'envoi puis les morceaux (octets chiffrés, application/octet-stream)
        var corps = new
        {
            choix = new[] { new { officineId = a.Id, ordre = 1, taille = AideOrdonnances.Taille, morceaux = 3 }, new { officineId = b.Id, ordre = 2, taille = AideOrdonnances.Taille, morceaux = 3 } },
            nbPages = 2,
            consentements = new[] { new { type = "ordonnance", version = s.Options.Textes.VersionOrdonnance }, new { type = "avertissement_psychotrope", version = s.Options.Textes.VersionAvertissement } },
        };
        var cree = await s.Public.SendAsync(s.Json(HttpMethod.Post, "/ordonnances", corps, cookie));
        Assert.Equal(HttpStatusCode.Accepted, cree.StatusCode);
        var id = (await Json(cree)).GetProperty("id").GetGuid();
        var enveloppes = new Dictionary<string, byte[]>();
        foreach (var o in new[] { a, b })
        {
            var e = OfficineEssai.Enveloppe(OfficineEssai.CleIdDe(o.ClePublique), AideOrdonnances.Taille);
            enveloppes[o.Id] = e;
            for (var n = 0; n < 3; n++)
            {
                var morceau = e.AsSpan(n * AideOrdonnances.Morceau, Math.Min(AideOrdonnances.Morceau, e.Length - n * AideOrdonnances.Morceau)).ToArray();
                var r = await s.Public.SendAsync(s.Octets($"/ordonnances/{id}/morceaux?officine={o.Id}&n={n}", morceau, cookie));
                Assert.Equal(HttpStatusCode.OK, r.StatusCode);
                Assert.Equal(o == b && n == 2, (await Json(r)).GetProperty("complet").GetBoolean());
            }
        }
        var detail = await Json(await s.Public.SendAsync(s.Json(HttpMethod.Get, "/ordonnances/" + id, cookie: cookie)));
        Assert.Equal("recu", detail.GetProperty("etat").GetString());
        Assert.Equal("31", detail.GetProperty("choix")[1].GetProperty("officine").GetProperty("wilaya").GetProperty("code").GetString());
        Assert.Equal("Oran", detail.GetProperty("choix")[1].GetProperty("officine").GetProperty("wilaya").GetProperty("nom").GetString());

        // Le central relève, télécharge, vérifie, accuse
        var releve = await s.ReleverAsync();
        var element = Assert.IsType<ElementOrdonnanceV1>(releve.Elements.Single(x => x is ElementOrdonnanceV1 o && o.OrdonnanceId == id));
        Assert.Equal((pseudonyme, "Zohra"), (element.Pseudonyme, element.Prenom));
        foreach (var c in element.Choix)
        {
            var tout = new List<byte>();
            for (var n = 0; n < c.Morceaux; n++)
            {
                var r = await s.Relais.SendAsync(ServeurComplet.Requete(s.Central.Lecture(id, c.Ordre, n, DateTimeOffset.UtcNow)));
                Assert.Equal(HttpStatusCode.OK, r.StatusCode);
                Assert.Equal("application/octet-stream", r.Content.Headers.ContentType!.MediaType);
                tout.AddRange(await r.Content.ReadAsByteArrayAsync());
            }
            Assert.Equal(enveloppes[c.OfficineId], tout.ToArray());
            Assert.Equal(c.Empreinte, Convert.ToHexStringLower(SHA256.HashData(tout.ToArray())));
        }
        await s.ReleverAsync(releve.Elements.Select(x => x.Id));
        Assert.Equal(HttpStatusCode.NotFound, (await s.Relais.SendAsync(ServeurComplet.Requete(s.Central.Lecture(id, 1, 0, DateTimeOffset.UtcNow)))).StatusCode);

        // Le central répond : réservation partielle avec manquant partout, puis proposition
        var reservation = AideOrdonnances.Reservation(a.Id);
        await s.EvenementsAsync(new EvenementDossierV1(Guid.NewGuid(), AideRelais.Vue(id, "complement_en_attente_patient", 1, 1, reservations: [reservation],
            manquants: [new("Produit X", 1, "a_voir_comptoir")], proposition: new(loin.Id, false, DateTimeOffset.UtcNow.AddMinutes(30), "pharmacien"))));
        detail = await Json(await s.Public.SendAsync(s.Json(HttpMethod.Get, "/ordonnances/" + id, cookie: cookie)));
        Assert.Equal("ABCD2345", detail.GetProperty("reservations")[0].GetProperty("code").GetString());
        Assert.Equal(loin.Id, detail.GetProperty("proposition").GetProperty("officine").GetProperty("id").GetString());
        var liste = await Json(await s.Public.SendAsync(s.Json(HttpMethod.Get, "/ordonnances", cookie: cookie)));
        Assert.Equal(id, liste[0].GetProperty("id").GetGuid());

        var reponse = await s.Public.SendAsync(s.Json(HttpMethod.Post, $"/ordonnances/{id}/proposition", new { accepte = true, accordHorsWilaya = false }, cookie));
        Assert.Equal(HttpStatusCode.OK, reponse.StatusCode);
        var releve2 = await s.ReleverAsync();
        var proposition = Assert.IsType<ElementReponsePropositionV1>(Assert.Single(releve2.Elements, x => x is ElementReponsePropositionV1 p && p.OrdonnanceId == id));
        Assert.True(proposition.Accepte);
        Assert.Equal("deja_repondu", Code(await Json(await s.Public.SendAsync(s.Json(HttpMethod.Post, $"/ordonnances/{id}/proposition", new { accepte = false, accordHorsWilaya = false }, cookie)))));

        // Annulation : 204, et le central en est informé
        var annule = await s.Public.SendAsync(s.Json(HttpMethod.Delete, "/ordonnances/" + id, cookie: cookie));
        Assert.Equal(HttpStatusCode.NoContent, annule.StatusCode);
        var releve3 = await s.ReleverAsync(releve2.Elements.Select(x => x.Id));
        Assert.Contains(releve3.Elements, x => x is ElementAnnulationV1 an && an.OrdonnanceId == id);

        // Aucune donnée personnelle, aucun code, aucun jeton dans les journaux
        var journal = string.Join('\n', s.Journal.Lignes);
        Assert.NotEmpty(s.Journal.Lignes);
        foreach (var interdit in new[] { telephone, telephone[1..], "Zohra", pseudonyme, codeActivation, cookie, "ABCD2345", "Produit X", id.ToString("N") })
            Assert.DoesNotContain(interdit, journal);
    }

    [FactBase]
    public async Task Route_des_morceaux_octets_seulement_corps_borne_et_limite_a_part()
    {
        await using var s = await ServeurComplet.DemarrerAsync(fixture);
        var (cookie, _, _, _) = await CompteActifAsync(s);
        var id = Guid.NewGuid();
        var chemin = $"/ordonnances/{id}/morceaux?officine=x&n=0";

        var json = await s.Public.SendAsync(s.Octets(chemin, new byte[10], cookie, "application/json"));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, json.StatusCode);
        Assert.Equal("media", Code(await Json(json)));
        Assert.Equal(HttpStatusCode.Unauthorized, (await s.Public.SendAsync(s.Octets(chemin, new byte[10], null))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Public.SendAsync(s.Octets(chemin, new byte[10], cookie))).StatusCode);   // ordonnance inconnue
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Public.SendAsync(s.Octets($"/ordonnances/{id}/morceaux?officine=x", new byte[10], cookie))).StatusCode);   // « n » absent
        var gros = await s.Public.SendAsync(s.Octets(chemin, new byte[ServeurComplet.MorceauMax + 1], cookie));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, gros.StatusCode);
        Assert.Equal("trop_gros", Code(await Json(gros)));

        // Un corps refusé sans être lu ferme la connexion : la suite repart d'une connexion neuve
        using var neuf = new HttpClient { BaseAddress = s.Public.BaseAddress };
        // Les octets ne sont acceptés sur aucune autre route ; le JSON reste borné à 4 Kio
        var ailleurs = await neuf.SendAsync(s.Octets("/ordonnances", new byte[10], cookie));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, ailleurs.StatusCode);
        var enorme = await neuf.SendAsync(s.Json(HttpMethod.Post, "/recours", new { decision = "suspension", texte = new string('a', 5000) }, cookie));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, enorme.StatusCode);

        // Une origine étrangère est refusée aussi sur cette route
        var requete = s.Octets(chemin, new byte[10], cookie);
        requete.Headers.Add("Origin", "https://autre.exemple");
        var origine = await s.Public.SendAsync(requete);
        Assert.Equal(HttpStatusCode.Forbidden, origine.StatusCode);
        Assert.Equal("origine_refusee", Code(await Json(origine)));

        // Plus de 120 morceaux par minute : la limite générale ne s'applique pas à cette route (plusieurs enveloppes de 4 pages)
        var statuts = new List<HttpStatusCode>();
        for (var i = 0; i < 130; i++) statuts.Add((await s.Public.SendAsync(s.Octets(chemin, new byte[10], cookie))).StatusCode);
        Assert.DoesNotContain(HttpStatusCode.TooManyRequests, statuts);
    }

    [FactBase]
    public async Task Limite_par_adresse_des_morceaux_reglable()
    {
        await using var s = await ServeurComplet.DemarrerAsync(fixture, o => o.Ordonnances.MorceauxParMinute = 10);
        var chemin = $"/ordonnances/{Guid.NewGuid()}/morceaux?officine=x&n=0";
        var statuts = new List<HttpStatusCode>();
        for (var i = 0; i < 15; i++) statuts.Add((await s.Public.SendAsync(s.Octets(chemin, new byte[10], null))).StatusCode);
        Assert.Contains(HttpStatusCode.TooManyRequests, statuts);
        Assert.Equal(HttpStatusCode.Unauthorized, statuts[0]);
    }

    [FactBase]
    public async Task Envoi_refuse_a_un_compte_non_active_et_sans_avertissement_par_HTTP()
    {
        await using var s = await ServeurComplet.DemarrerAsync(fixture);
        var tel = Contexte.NumeroUnique();
        var r = await s.Public.SendAsync(s.Json(HttpMethod.Post, "/comptes", new { telephone = tel, prenom = "Nora", versionConditions = s.Options.Textes.VersionConditions }));
        var cookie = JetonDuCookie(r, s.Options.Sessions.NomCookie);
        var o = OfficineEssai.Adherente("of" + Guid.NewGuid().ToString("N")[..10]);
        await s.EvenementsAsync(new EvenementOfficinesV1(Guid.NewGuid(), [o]));
        object Corps(bool avertissement) => new
        {
            choix = new[] { new { officineId = o.Id, ordre = 1, taille = AideOrdonnances.Taille, morceaux = 3 } },
            consentements = avertissement
                ? new[] { new { type = "ordonnance", version = s.Options.Textes.VersionOrdonnance }, new { type = "avertissement_psychotrope", version = s.Options.Textes.VersionAvertissement } }
                : new[] { new { type = "ordonnance", version = s.Options.Textes.VersionOrdonnance } },
        };
        var nonActif = await s.Public.SendAsync(s.Json(HttpMethod.Post, "/ordonnances", Corps(true), cookie));
        Assert.Equal(HttpStatusCode.Forbidden, nonActif.StatusCode);
        Assert.Equal("compte_non_actif", Code(await Json(nonActif)));

        var code = (await Json(r)).GetProperty("activation").GetProperty("code").GetString()!;
        await s.EvenementsAsync(new EvenementActivationConfirmerV1(Guid.NewGuid(), code, null));
        var sans = await s.Public.SendAsync(s.Json(HttpMethod.Post, "/ordonnances", Corps(false), cookie));
        Assert.Equal(HttpStatusCode.UnprocessableEntity, sans.StatusCode);
        Assert.Equal("consentement_requis", Code(await Json(sans)));
        Assert.Equal(HttpStatusCode.Accepted, (await s.Public.SendAsync(s.Json(HttpMethod.Post, "/ordonnances", Corps(true), cookie))).StatusCode);
    }

    [FactBase]
    public async Task Recours_et_sanctions_par_HTTP()
    {
        await using var s = await ServeurComplet.DemarrerAsync(fixture);
        var (cookie, pseudonyme, _, _) = await CompteActifAsync(s);
        Assert.Equal(HttpStatusCode.Conflict, (await s.Public.SendAsync(s.Json(HttpMethod.Post, "/recours", new { decision = "suspension", texte = "x" }, cookie))).StatusCode);
        await s.EvenementsAsync(new EvenementSuspensionV1(Guid.NewGuid(), pseudonyme));
        var moi = await Json(await s.Public.SendAsync(s.Json(HttpMethod.Get, "/moi", cookie: cookie)));
        Assert.Equal("suspendu", moi.GetProperty("etat").GetString());

        var depose = await s.Public.SendAsync(s.Json(HttpMethod.Post, "/recours", new { decision = "suspension", texte = "Je conteste ce signalement." }, cookie));
        Assert.Equal(HttpStatusCode.Accepted, depose.StatusCode);
        var recours = await Json(depose);
        Assert.Equal("ouvert", recours.GetProperty("etat").GetString());
        Assert.EndsWith("+01:00", recours.GetProperty("decisionLe").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await s.Public.SendAsync(s.Json(HttpMethod.Post, "/recours", new { decision = "suspension" }, cookie))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Public.SendAsync(s.Json(HttpMethod.Post, "/recours", new { decision = "autre" }, cookie))).StatusCode);

        var releve = await s.ReleverAsync();
        var element = Assert.IsType<ElementRecoursV1>(Assert.Single(releve.Elements, x => x is ElementRecoursV1 e && e.Pseudonyme == pseudonyme));
        Assert.Equal("Je conteste ce signalement.", element.Texte);

        await s.EvenementsAsync(new EvenementRecoursReponseV1(Guid.NewGuid(), element.RecoursId, true, "Recours accepté : le compte est rétabli."), new EvenementRetablissementV1(Guid.NewGuid(), pseudonyme));
        var liste = await Json(await s.Public.SendAsync(s.Json(HttpMethod.Get, "/recours", cookie: cookie)));
        Assert.Equal("accepte", liste[0].GetProperty("etat").GetString());
        Assert.Equal("Recours accepté : le compte est rétabli.", liste[0].GetProperty("reponse").GetString());
        Assert.Equal("actif", (await Json(await s.Public.SendAsync(s.Json(HttpMethod.Get, "/moi", cookie: cookie)))).GetProperty("etat").GetString());
    }
}
