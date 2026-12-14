using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Pharma.Patient;
using Pharma.Patient.Comptes;
using Pharma.Patient.Securite;

namespace Pharma.Patient.Tests;

/// <summary>Journal en mémoire : sert à vérifier qu'aucune donnée personnelle n'est journalisée.</summary>
public sealed class JournalMemoire : ILoggerProvider
{
    public List<string> Lignes { get; } = [];
    public ILogger CreateLogger(string categorie) => new Journal(this);
    public void Dispose() { }

    private sealed class Journal(JournalMemoire parent) : ILogger
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            lock (parent.Lignes) parent.Lignes.Add(formatter(state, exception) + (exception is null ? "" : " " + exception));
        }
    }
}

/// <summary>Service patient réel (Kestrel, port libre, adresse locale) branché sur la base d'essai, avec le rôle applicatif.</summary>
public sealed class ServeurEssai : IAsyncDisposable
{
    public required WebApplication App { get; init; }
    public required HttpClient Client { get; init; }
    public required JournalMemoire Journal { get; init; }
    public required OptionsPatient Options { get; init; }
    public required Uri Adresse { get; init; }

    public static async Task<ServeurEssai> DemarrerAsync(FixtureBase fixture, Action<OptionsPatient>? regler = null)
    {
        var o = new OptionsPatient { Ouvert = true, ExposeSansProxy = true };   // essais : environnement Production, adresse locale, sans proxy
        o.Public.Port = 0;
        regler?.Invoke(o);
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production", ContentRootPath = AppContext.BaseDirectory });
        builder.Logging.ClearProviders();
        var journal = new JournalMemoire();
        builder.Logging.AddProvider(journal);
        builder.Logging.AddFilter("Microsoft", LogLevel.Warning);   // le message de démarrage de l'hôte cite l'adresse d'écoute
        var app = ServeurPatient.Construire(builder, o, new OptionsConstruction { Coffre = fixture.Coffre, Source = fixture.Source, SansEntretien = true });
        await app.StartAsync();
        var adresse = new Uri(app.Services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()!.Addresses.Single());
        return new ServeurEssai { App = app, Client = new HttpClient { BaseAddress = adresse }, Journal = journal, Options = o, Adresse = adresse };
    }

    public async ValueTask DisposeAsync()
    {
        Client.Dispose();
        await App.StopAsync();
        await App.DisposeAsync();
    }

    public HttpRequestMessage Requete(HttpMethod methode, string chemin, object? corps = null, string? cookie = null, string? origine = null)
    {
        var r = new HttpRequestMessage(methode, "/api/patient/v1" + chemin);
        if (corps is not null) r.Content = new StringContent(JsonSerializer.Serialize(corps), Encoding.UTF8, "application/json");
        if (cookie is not null) r.Headers.Add("Cookie", $"{Options.Sessions.NomCookie}={cookie}");
        if (origine is not null) r.Headers.Add("Origin", origine);
        return r;
    }

    public static object Creation(string telephone, string prenom = "Fatima", string? langue = null) =>
        new { telephone, prenom, langue, versionConditions = new OptionsPatient().Textes.VersionConditions };

    /// <summary>Crée un compte par l'API ; renvoie le jeton du cookie et le corps JSON.</summary>
    public async Task<(string Cookie, JsonElement Corps, string Telephone)> CreerAsync(string? telephone = null, string prenom = "Fatima")
    {
        var tel = telephone ?? Contexte.NumeroUnique();
        var r = await Client.SendAsync(Requete(HttpMethod.Post, "/comptes", Creation(tel, prenom)));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var jeton = JetonDuCookie(r, Options.Sessions.NomCookie);
        return (jeton, JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone(), tel);
    }

    public static string JetonDuCookie(HttpResponseMessage r, string nom)
    {
        var entete = r.Headers.GetValues("Set-Cookie").Single(c => c.StartsWith(nom + "=", StringComparison.Ordinal));
        return entete[(nom.Length + 1)..entete.IndexOf(';')];
    }
}

/// <summary>Routes publiques du lot Q1, de bout en bout (HTTP réel, base réelle, rôle applicatif).</summary>
[Collection("base")]
public class ApiPatientTests(FixtureBase fixture)
{
    private static async Task<JsonElement> Json(HttpResponseMessage r) => JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement.Clone();

    [FactBase]
    public async Task Creation_donne_201_un_cookie_securise_et_le_code_d_activation()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        var tel = Contexte.NumeroUnique();
        var r = await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(tel, "Fatima", "ar")));
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        var cookie = r.Headers.GetValues("Set-Cookie").Single();
        Assert.StartsWith("__Host-qarib_session=", cookie);
        foreach (var attribut in new[] { "httponly", "secure", "samesite=strict", "path=/", "max-age=" })
            Assert.Contains(attribut, cookie, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("domain", cookie, StringComparison.OrdinalIgnoreCase);
        var corps = await Json(r);
        Assert.Equal("a_activer", corps.GetProperty("compte").GetProperty("etat").GetString());
        Assert.Equal("ar", corps.GetProperty("compte").GetProperty("langue").GetString());
        Assert.Equal(22, corps.GetProperty("activation").GetProperty("code").GetString()!.Length);
        Assert.EndsWith("+01:00", corps.GetProperty("activation").GetProperty("expireLe").GetString());
        // Le téléphone et le jeton de session ne sont jamais renvoyés dans le corps
        var texte = corps.GetRawText();
        Assert.DoesNotContain(tel[2..], texte);
        Assert.DoesNotContain(ServeurEssai.JetonDuCookie(r, "__Host-qarib_session"), texte);
    }

    [FactBase]
    public async Task Parcours_complet_creation_activation_moi_consentements_export_suppression()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        var (cookie, corps, tel) = await s.CreerAsync(prenom: "Samira");
        var code = corps.GetProperty("activation").GetProperty("code").GetString()!;

        var etat = await Json(await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/comptes/activation", cookie: cookie)));
        Assert.Equal("a_activer", etat.GetProperty("etat").GetString());
        Assert.NotEqual(JsonValueKind.Null, etat.GetProperty("expireLe").ValueKind);

        // Avant l'activation : pas de consentement « ordonnance » (403)
        var avant = await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/consentements/ordonnance", new { version = s.Options.Textes.VersionOrdonnance }, cookie));
        Assert.Equal(HttpStatusCode.Forbidden, avant.StatusCode);
        Assert.Equal("compte_non_actif", (await Json(avant)).GetProperty("code").GetString());

        // Activation au comptoir (service du relais, lot Q2)
        var service = s.App.Services.GetRequiredService<ServiceComptes>();
        Assert.True((await service.ActiverAsync(code, "off", default)).Succes);

        var moi = await Json(await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi", cookie: cookie)));
        Assert.Equal("actif", moi.GetProperty("etat").GetString());
        Assert.Equal("Samira", moi.GetProperty("prenom").GetString());
        Assert.False(moi.GetProperty("avertissementAJour").GetBoolean());

        foreach (var (type, version) in new[] { ("ordonnance", s.Options.Textes.VersionOrdonnance), ("avertissement_psychotrope", s.Options.Textes.VersionAvertissement) })
        {
            var c = await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/consentements/" + type, new { version }, cookie));
            Assert.Equal(HttpStatusCode.OK, c.StatusCode);
        }
        moi = await Json(await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi", cookie: cookie)));
        Assert.True(moi.GetProperty("avertissementAJour").GetBoolean());
        Assert.True(moi.GetProperty("ordonnanceAJour").GetBoolean());
        Assert.Equal(3, moi.GetProperty("consentements").GetArrayLength());

        var retrait = await s.Client.SendAsync(s.Requete(HttpMethod.Delete, "/consentements/avertissement_psychotrope", cookie: cookie));
        Assert.Equal(HttpStatusCode.OK, retrait.StatusCode);
        var compteRetrait = await s.Client.SendAsync(s.Requete(HttpMethod.Delete, "/consentements/compte", cookie: cookie));
        Assert.Equal(HttpStatusCode.Conflict, compteRetrait.StatusCode);

        var export = await Json(await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi/donnees", cookie: cookie)));
        Assert.Equal("+213" + tel[1..], export.GetProperty("telephone").GetString());

        var suppression = await s.Client.SendAsync(s.Requete(HttpMethod.Delete, "/moi", cookie: cookie));
        Assert.Equal(HttpStatusCode.Accepted, suppression.StatusCode);
        Assert.Contains("1970", suppression.Headers.GetValues("Set-Cookie").Single());   // cookie effacé (date passée)
        Assert.Equal(HttpStatusCode.Unauthorized, (await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi", cookie: cookie))).StatusCode);
    }

    [FactBase]
    public async Task Sans_cookie_ou_avec_un_cookie_inconnu_401_non_connecte()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        foreach (var (methode, chemin, corps) in new (HttpMethod, string, object?)[]
                 {
                     (HttpMethod.Get, "/moi", null), (HttpMethod.Get, "/moi/donnees", null), (HttpMethod.Delete, "/moi", null),
                     (HttpMethod.Get, "/comptes/activation", null), (HttpMethod.Post, "/comptes/activation/renouveler", null),
                     (HttpMethod.Post, "/consentements/ordonnance", new { version = "x" }), (HttpMethod.Delete, "/consentements/ordonnance", null),
                 })
        {
            foreach (var cookie in new string?[] { null, "inconnu" })
            {
                var r = await s.Client.SendAsync(s.Requete(methode, chemin, corps, cookie));
                Assert.Equal(HttpStatusCode.Unauthorized, r.StatusCode);
                Assert.Equal("non_connecte", (await Json(r)).GetProperty("code").GetString());
            }
        }
    }

    [FactBase]
    public async Task Renouvellement_du_code_d_activation()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        var (cookie, corps, _) = await s.CreerAsync();
        var ancien = corps.GetProperty("activation").GetProperty("code").GetString();
        var r = await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes/activation/renouveler", cookie: cookie));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var nouveau = (await Json(r)).GetProperty("code").GetString();
        Assert.NotEqual(ancien, nouveau);
        var service = s.App.Services.GetRequiredService<ServiceComptes>();
        Assert.False((await service.ActiverAsync(ancien, null, default)).Succes);
        Assert.True((await service.ActiverAsync(nouveau, null, default)).Succes);
        Assert.Equal(HttpStatusCode.Conflict, (await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes/activation/renouveler", cookie: cookie))).StatusCode);
    }

    [FactBase]
    public async Task Doublon_reponse_neutre_201_numero_bloque_423_avec_message_neutre_et_date()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        var (cookie, corps, tel) = await s.CreerAsync();
        var doublon = await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(tel)));
        Assert.Equal(HttpStatusCode.Created, doublon.StatusCode);
        var neutre = await Json(doublon);
        // Même forme que la vraie création, mais ni le code d'activation ni la session ne sont ceux du compte existant
        Assert.Equal(corps.EnumerateObject().Select(p => p.Name).Order(), neutre.EnumerateObject().Select(p => p.Name).Order());
        Assert.Equal(corps.GetProperty("activation").GetProperty("code").GetString()!.Length, neutre.GetProperty("activation").GetProperty("code").GetString()!.Length);
        Assert.NotEqual(corps.GetProperty("activation").GetProperty("code").GetString(), neutre.GetProperty("activation").GetProperty("code").GetString());
        Assert.Equal("a_activer", neutre.GetProperty("compte").GetProperty("etat").GetString());
        Assert.False(neutre.TryGetProperty("code", out _));

        var service = s.App.Services.GetRequiredService<ServiceComptes>();
        await service.ActiverAsync(corps.GetProperty("activation").GetProperty("code").GetString(), null, default);
        var sessions = s.App.Services.GetRequiredService<ServiceSessions>();
        var ligne = (await sessions.AuthentifierAsync(cookie, default))!;
        await s.App.Services.GetRequiredService<ServiceSanctions>().ConfirmerSignalementAsync(fixture.Coffre.Pseudonyme(ligne.CompteId), default);
        var bloque = await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(tel)));
        Assert.Equal((HttpStatusCode)423, bloque.StatusCode);
        var p = await Json(bloque);
        Assert.Equal("numero_bloque", p.GetProperty("code").GetString());
        Assert.EndsWith("+01:00", p.GetProperty("finLe").GetString());
        var texte = p.GetRawText();
        Assert.DoesNotContain("signalement", texte, StringComparison.OrdinalIgnoreCase);
        Assert.Equal("application/problem+json; charset=utf-8", bloque.Content.Headers.ContentType!.ToString());
    }

    [FactBase]
    public async Task Compte_clos_peut_lire_son_etat_et_messages_mais_pas_se_supprimer()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        var (cookie, corps, _) = await s.CreerAsync();
        var service = s.App.Services.GetRequiredService<ServiceComptes>();
        await service.ActiverAsync(corps.GetProperty("activation").GetProperty("code").GetString(), null, default);
        var ligne = (await s.App.Services.GetRequiredService<ServiceSessions>().AuthentifierAsync(cookie, default))!;
        var sanctions = s.App.Services.GetRequiredService<ServiceSanctions>();
        for (var i = 0; i < 5; i++) await sanctions.EnregistrerRefusAsync(fixture.Coffre.Pseudonyme(ligne.CompteId), "psychotrope_sensible", null, default);
        var moi = await Json(await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi?lang=en", cookie: cookie)));
        Assert.Equal("clos", moi.GetProperty("etat").GetString());
        Assert.NotEqual(JsonValueKind.Null, moi.GetProperty("bloqueJusquau").ValueKind);
        Assert.Contains(moi.GetProperty("messages").EnumerateArray(), m => m.GetProperty("type").GetString() == "cloture");
        Assert.Equal(HttpStatusCode.Conflict, (await s.Client.SendAsync(s.Requete(HttpMethod.Delete, "/moi", cookie: cookie))).StatusCode);
    }

    [FactBase]
    public async Task Entrees_invalides_400_et_corps_non_json_415()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture, o => o.Limites.CreationsParHeure = 100);
        async Task<(HttpStatusCode, string)> Poster(object corps)
        {
            var r = await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", corps));
            return (r.StatusCode, (await Json(r)).GetProperty("code").GetString()!);
        }
        Assert.Equal((HttpStatusCode.BadRequest, "telephone_invalide"), await Poster(new { telephone = "123", prenom = "A", versionConditions = "2026-12-04-1" }));
        Assert.Equal((HttpStatusCode.BadRequest, "prenom_invalide"), await Poster(new { telephone = Contexte.NumeroUnique(), prenom = "<b>", versionConditions = "2026-12-04-1" }));
        Assert.Equal((HttpStatusCode)422, (await Poster(new { telephone = Contexte.NumeroUnique(), prenom = "Alice", versionConditions = "autre" })).Item1);

        var texte = new HttpRequestMessage(HttpMethod.Post, "/api/patient/v1/comptes") { Content = new StringContent("telephone=1", Encoding.UTF8, "text/plain") };
        var r415 = await s.Client.SendAsync(texte);
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, r415.StatusCode);
        var cassé = new HttpRequestMessage(HttpMethod.Post, "/api/patient/v1/comptes") { Content = new StringContent("{pas du json", Encoding.UTF8, "application/json") };
        Assert.Equal(HttpStatusCode.BadRequest, (await s.Client.SendAsync(cassé)).StatusCode);
        var gros = new HttpRequestMessage(HttpMethod.Post, "/api/patient/v1/comptes") { Content = new StringContent("{\"prenom\":\"" + new string('a', 6000) + "\"}", Encoding.UTF8, "application/json") };
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await s.Client.SendAsync(gros)).StatusCode);
    }

    [FactBase]
    public async Task Avertissement_psychotrope_en_trois_langues_avec_sa_version()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        var r = await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/avertissement"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var j = await Json(r);
        Assert.Equal(s.Options.Textes.VersionAvertissement, j.GetProperty("version").GetString());
        Assert.Contains("psychotrope", j.GetProperty("textes").GetProperty("fr").GetString());
        Assert.False(string.IsNullOrWhiteSpace(j.GetProperty("textes").GetProperty("ar").GetString()));
        Assert.Contains("psychotropic", j.GetProperty("textes").GetProperty("en").GetString());
        Assert.Equal("J'ai compris", j.GetProperty("caseAcceptation").GetProperty("fr").GetString());
    }

    [FactBase]
    public async Task Les_textes_des_consentements_sont_servis_avec_leur_empreinte_sha256()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        var r = await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/consentements/textes"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        var textes = (await Json(r)).GetProperty("textes").EnumerateArray().ToList();
        Assert.Equal(9, textes.Count);   // 3 types × 3 langues
        Assert.All(textes, t => Assert.Equal(Pharma.Patient.Comptes.TextesConsentement.Empreinte(t.GetProperty("texte").GetString()!), t.GetProperty("empreinte").GetString()));
        Assert.Contains(textes, t => t.GetProperty("type").GetString() == "ordonnance" && t.GetProperty("langue").GetString() == "fr"
            && t.GetProperty("version").GetString() == s.Options.Textes.VersionOrdonnance && t.GetProperty("texte").GetString()!.Contains("sans prix", StringComparison.Ordinal));
        // Empreinte d'un autre texte : refusée
        var tel = Contexte.NumeroUnique();
        var c = await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", new { telephone = tel, prenom = "Nora", langue = "fr", versionConditions = s.Options.Textes.VersionConditions, empreinteConditions = new string('a', 64) }));
        Assert.Equal((HttpStatusCode)422, c.StatusCode);
        Assert.Equal("texte_modifie", (await Json(c)).GetProperty("code").GetString());
    }

    [FactBase]
    public async Task Erreurs_dans_la_langue_demandee()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        var requete = s.Requete(HttpMethod.Get, "/moi");
        requete.Headers.Add("Accept-Language", "ar-DZ,fr;q=0.8");
        var ar = await Json(await s.Client.SendAsync(requete));
        Assert.Equal(Problemes_Titre("non_connecte", "ar"), ar.GetProperty("title").GetString());
        var en = await Json(await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi?lang=en")));
        Assert.Equal("Session missing or expired", en.GetProperty("title").GetString());
        Assert.False(ar.TryGetProperty("stackTrace", out _));
        Assert.True(ar.TryGetProperty("traceId", out _));
    }

    private static string Problemes_Titre(string code, string langue) => Pharma.Patient.Api.Problemes.Titre(code, langue);

    [FactBase]
    public async Task Service_ferme_503_sauf_la_sante_et_routes_inconnues_404()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture, o => o.Ouvert = false);
        var r = await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/avertissement"));
        Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
        Assert.Equal("service_ferme", (await Json(r)).GetProperty("code").GetString());
        Assert.Equal("300", r.Headers.GetValues("Retry-After").Single());
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(Contexte.NumeroUnique())))).StatusCode);
        var sante = await s.Client.GetAsync("/sante");
        Assert.Equal(HttpStatusCode.OK, sante.StatusCode);
        Assert.Equal("ok", (await Json(sante)).GetProperty("etat").GetString());
        Assert.Equal(HttpStatusCode.NotFound, (await s.Client.GetAsync("/")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Client.GetAsync("/ingestion/v1/instantane")).StatusCode);
    }

    [FactBase]
    public async Task Route_inconnue_404_routes_supprimees_du_plan_404_et_ordonnances_sans_session_401()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/inconnue"))).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/ordonnances"))).StatusCode);   // route du lot Q2 : session exigée
        Assert.Equal(HttpStatusCode.NotFound, (await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/produits"))).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/recherches"))).StatusCode);
        Assert.Contains((await s.Client.SendAsync(s.Requete(HttpMethod.Put, "/moi"))).StatusCode, new[] { HttpStatusCode.NotFound, HttpStatusCode.MethodNotAllowed });
    }

    [FactBase]
    public async Task En_tetes_de_securite_sur_toutes_les_reponses_sans_cors()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        foreach (var chemin in new[] { "/avertissement", "/moi", "/inconnue" })
        {
            var r = await s.Client.SendAsync(s.Requete(HttpMethod.Get, chemin));
            Assert.Contains("default-src 'none'", r.Headers.GetValues("Content-Security-Policy").Single());
            Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
            Assert.Equal("no-store", r.Headers.CacheControl!.ToString());
            Assert.Equal("no-referrer", r.Headers.GetValues("Referrer-Policy").Single());
            Assert.StartsWith("max-age=", r.Headers.GetValues("Strict-Transport-Security").Single());
            Assert.False(r.Headers.Contains("Access-Control-Allow-Origin"));
            Assert.False(r.Headers.Contains("Server"));
            Assert.False(r.Headers.Contains("X-Powered-By"));
        }
    }

    [FactBase]
    public async Task Requete_qui_modifie_depuis_une_autre_origine_est_refusee()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture, o => o.OriginesAutorisees = ["https://qarib.example"]);
        var (cookie, _, _) = await s.CreerAsync();
        var etrangere = await s.Client.SendAsync(s.Requete(HttpMethod.Delete, "/moi", cookie: cookie, origine: "https://pirate.example"));
        Assert.Equal(HttpStatusCode.Forbidden, etrangere.StatusCode);
        Assert.Equal("origine_refusee", (await Json(etrangere)).GetProperty("code").GetString());
        var creation = await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(Contexte.NumeroUnique()), origine: "null"));
        Assert.Equal(HttpStatusCode.Forbidden, creation.StatusCode);
        // Le compte n'a pas été supprimé
        Assert.Equal(HttpStatusCode.OK, (await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi", cookie: cookie, origine: "https://pirate.example"))).StatusCode);
        // Origine du site (même hôte) ou autorisée : acceptée
        var propre = await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(Contexte.NumeroUnique()), origine: s.Adresse.GetLeftPart(UriPartial.Authority)));
        Assert.Equal(HttpStatusCode.Created, propre.StatusCode);
        var autorisee = await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(Contexte.NumeroUnique()), origine: "https://qarib.example"));
        Assert.Equal(HttpStatusCode.Created, autorisee.StatusCode);
    }

    [FactBase]
    public async Task Limite_de_creations_par_adresse_429_avec_retry_after()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture, o => { o.Limites.CreationsParHeure = 2; o.Limites.CreationsParJour = 50; });
        for (var i = 0; i < 2; i++)
            Assert.Equal(HttpStatusCode.Created, (await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(Contexte.NumeroUnique())))).StatusCode);
        var r = await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(Contexte.NumeroUnique())));
        Assert.Equal((HttpStatusCode)429, r.StatusCode);
        Assert.True(int.Parse(r.Headers.GetValues("Retry-After").Single()) >= 1);
        Assert.Equal("trop_de_requetes", (await Json(r)).GetProperty("code").GetString());
        // La lecture reste possible
        Assert.Equal(HttpStatusCode.OK, (await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/avertissement"))).StatusCode);
    }

    [FactBase]
    public async Task Limite_de_creations_par_numero()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture, o => { o.Limites.CreationsParNumeroParHeure = 2; o.Limites.CreationsParHeure = 100; });
        var tel = Contexte.NumeroUnique();
        Assert.Equal(HttpStatusCode.Created, (await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(tel)))).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(tel)))).StatusCode);   // doublon : réponse neutre, comptée dans la limite du numéro
        Assert.Equal((HttpStatusCode)429, (await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(tel)))).StatusCode);
        // Un autre numéro n'est pas touché
        Assert.Equal(HttpStatusCode.Created, (await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(Contexte.NumeroUnique())))).StatusCode);
    }

    [FactBase]
    public async Task Aucune_donnee_personnelle_dans_les_journaux()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        var tel = Contexte.NumeroUnique();
        var (cookie, corps, _) = await s.CreerAsync(tel, "Prenomsecret");
        var code = corps.GetProperty("activation").GetProperty("code").GetString()!;
        await s.App.Services.GetRequiredService<ServiceComptes>().ActiverAsync(code, null, default);
        await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi", cookie: cookie));
        await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi/donnees", cookie: cookie));
        await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation(tel, "Prenomsecret")));   // doublon : réponse neutre
        await s.Client.SendAsync(s.Requete(HttpMethod.Post, "/comptes", ServeurEssai.Creation("pas un numéro", "Prenomsecret")));
        await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi", cookie: "jeton-inconnu"));
        await s.Client.SendAsync(s.Requete(HttpMethod.Delete, "/moi", cookie: cookie));
        string[] journal;
        lock (s.Journal.Lignes) journal = s.Journal.Lignes.ToArray();
        var tout = string.Join('\n', journal);
        Assert.NotEmpty(journal);
        foreach (var secret in new[] { tel, tel[1..], "Prenomsecret", cookie, code, "pas un numéro" })
            Assert.DoesNotContain(secret, tout);
        Assert.DoesNotContain("127.0.0.1", tout);   // aucune adresse vue
        Assert.Contains(journal, l => l.Contains("POST") && l.Contains("/api/patient/v1/comptes"));
    }

    [FactBase]
    public async Task Une_session_ne_voit_que_son_compte()
    {
        await using var s = await ServeurEssai.DemarrerAsync(fixture);
        var (c1, _, _) = await s.CreerAsync(prenom: "Alice");
        var (c2, _, t2) = await s.CreerAsync(prenom: "Bruno");
        Assert.Equal("Alice", (await Json(await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi", cookie: c1)))).GetProperty("prenom").GetString());
        Assert.Equal("Bruno", (await Json(await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi", cookie: c2)))).GetProperty("prenom").GetString());
        Assert.DoesNotContain("Bruno", await (await s.Client.SendAsync(s.Requete(HttpMethod.Get, "/moi/donnees", cookie: c1))).Content.ReadAsStringAsync());
        Assert.NotEmpty(t2);
    }

    [Fact]
    public void La_construction_refuse_des_reglages_hors_bornes_ou_sans_cles()
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        var e = Assert.Throws<OptionsInvalidesException>(() => ServeurPatient.Construire(builder, new OptionsPatient { Sanctions = { SeuilCloture = 1 } },
            new OptionsConstruction { Coffre = CoffreCles.Depuis(CoffreCles.NouvelleCle(), CoffreCles.NouvelleCle()) }));
        Assert.Contains("Sanctions", e.Message);
        var builder2 = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = "Production" });
        Assert.Throws<OptionsInvalidesException>(() => ServeurPatient.Construire(builder2, new OptionsPatient(), new OptionsConstruction()));
    }
}
