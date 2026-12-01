using System.Net;
using System.Text.Json;
using Pharma.Shared.Vitrine;

namespace Pharma.Vitrine.Tests;

/// <summary>API publique de bout en bout (Kestrel réel) : routes, bornes, ordre, fraîcheur, limites, en-têtes, absence de CORS et de cookie, ProblemDetails.</summary>
public class ApiPubliqueTests
{
    private static async Task<(HttpStatusCode Statut, JsonElement Corps, HttpResponseMessage Reponse)> GetAsync(ServeurEssai s, string chemin,
        Action<HttpRequestMessage>? regler = null)
    {
        using var demande = new HttpRequestMessage(HttpMethod.Get, chemin);
        regler?.Invoke(demande);
        var r = await s.Public.SendAsync(demande);
        var texte = await r.Content.ReadAsStringAsync();
        var corps = texte.Length > 0 ? JsonDocument.Parse(texte).RootElement.Clone() : default;
        return (r.StatusCode, corps, r);
    }

    private static List<OfficineVitrineV1> Officines(int nombre, int commune = 1601, int depart = 100) =>
        [.. Enumerable.Range(depart, nombre).Select(n => Jeu.Officine(Jeu.Id(n), commune, "Pharmacie " + n))];

    // ---------------------------------------------------------------- verrous et fraîcheur

    [Fact]
    public async Task Ferme_par_defaut_etat_fermee_et_503_service_ferme()
    {
        await using var s = await ServeurEssai.DemarrerAsync(regler: o => o.Ouverte = false);
        var (statut, corps, _) = await GetAsync(s, "/api/v1/etat");
        Assert.Equal(HttpStatusCode.OK, statut);
        Assert.Equal("fermee", corps.GetProperty("etat").GetString());
        var (s503, probleme, r) = await GetAsync(s, "/api/v1/officines?commune=1601");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, s503);
        Assert.Equal("service_ferme", probleme.GetProperty("code").GetString());
        Assert.Equal("300", r.Headers.RetryAfter!.ToString());
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
    }

    [Fact]
    public async Task Instantane_etat_fermee_503_service_ferme()
    {
        await using var s = await ServeurEssai.DemarrerAsync(Jeu.Instantane(officines: [], etat: "fermee"));
        Assert.Equal("fermee", (await GetAsync(s, "/api/v1/etat")).Corps.GetProperty("etat").GetString());
        var (statut, corps, _) = await GetAsync(s, "/api/v1/gardes?commune=1601");
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "service_ferme"), (statut, corps.GetProperty("code").GetString()));
    }

    [Fact]
    public async Task Mentions_rendues_avec_null_pour_les_valeurs_vides_etag_et_304()
    {
        var mentions = new MentionsVitrineV1(new MentionsEditeurV1("Éditeur d'essai (fictif)", null, null, null, null, null, null, "contact@exemple.dz"),
            new MentionsHebergeurV1(null, null, null), new MentionsDroitsV1(null, null), 30);
        await using var s = await ServeurEssai.DemarrerAsync(Jeu.Instantane(mentions: mentions));
        var (statut, corps, r) = await GetAsync(s, "/api/v1/mentions");
        Assert.Equal(HttpStatusCode.OK, statut);
        Assert.Equal("Éditeur d'essai (fictif)", corps.GetProperty("editeur").GetProperty("raisonSociale").GetString());
        Assert.Equal(JsonValueKind.Null, corps.GetProperty("editeur").GetProperty("nif").ValueKind);
        Assert.Equal(JsonValueKind.Null, corps.GetProperty("hebergeur").GetProperty("nom").ValueKind);
        Assert.Equal(JsonValueKind.Null, corps.GetProperty("droits").GetProperty("courriel").ValueKind);
        Assert.Equal(30, corps.GetProperty("journalProxyJours").GetInt32());
        Assert.Equal("public, max-age=300", r.Headers.CacheControl!.ToString());
        var etag = r.Headers.ETag!.ToString();
        var (s304, _, _) = await GetAsync(s, "/api/v1/mentions", d => d.Headers.TryAddWithoutValidation("If-None-Match", etag));
        Assert.Equal(HttpStatusCode.NotModified, s304);
        Assert.Equal(HttpStatusCode.BadRequest, (await GetAsync(s, "/api/v1/mentions?langue=xx")).Statut);
    }

    [Fact]
    public async Task Mentions_servies_meme_si_l_instantane_est_ferme_503_seulement_service_ferme_ou_sans_instantane()
    {
        await using (var s = await ServeurEssai.DemarrerAsync(Jeu.Instantane(officines: [], etat: "fermee")))
            Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, "/api/v1/mentions")).Statut);
        await using (var s = await ServeurEssai.DemarrerAsync(regler: o => o.Ouverte = false))
        {
            var (statut, corps, _) = await GetAsync(s, "/api/v1/mentions");
            Assert.Equal((HttpStatusCode.ServiceUnavailable, "service_ferme"), (statut, corps.GetProperty("code").GetString()));
        }
        await using (var s = await ServeurEssai.DemarrerAsync(sansInstantane: true))
        {
            var (statut, corps, _) = await GetAsync(s, "/api/v1/mentions");
            Assert.Equal((HttpStatusCode.ServiceUnavailable, "indisponible"), (statut, corps.GetProperty("code").GetString()));
        }
    }

    [Fact]
    public async Task Sans_instantane_indisponible()
    {
        await using var s = await ServeurEssai.DemarrerAsync(sansInstantane: true);
        Assert.Equal("indisponible", (await GetAsync(s, "/api/v1/etat")).Corps.GetProperty("etat").GetString());
        var (statut, corps, _) = await GetAsync(s, "/api/v1/referentiel");
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "indisponible"), (statut, corps.GetProperty("code").GetString()));
    }

    [Fact]
    public async Task Gardes_masquees_apres_6_heures_service_503_apres_7_jours()
    {
        var garde = new GardeVitrineV1(null, "Pharmacie G", "1 rue G", "0210000009", 1601, "nuit", "commune", Jeu.Mardi10h.AddHours(-1), Jeu.Mardi10h.AddDays(2));
        await using var s = await ServeurEssai.DemarrerAsync(Jeu.Instantane(gardes: [garde]));
        var aJour = (await GetAsync(s, "/api/v1/gardes?commune=1601")).Corps;
        Assert.True(aJour.GetProperty("aJour").GetBoolean());
        Assert.Equal(1, aJour.GetProperty("gardes").GetArrayLength());

        s.Contexte.Horloge.Avancer(TimeSpan.FromHours(7));
        var perimees = (await GetAsync(s, "/api/v1/gardes?commune=1601")).Corps;
        Assert.False(perimees.GetProperty("aJour").GetBoolean());
        Assert.Equal(0, perimees.GetProperty("gardes").GetArrayLength());
        Assert.NotEqual(JsonValueKind.Null, perimees.GetProperty("majLe").ValueKind);
        Assert.False((await GetAsync(s, "/api/v1/etat")).Corps.GetProperty("gardesAJour").GetBoolean());

        s.Contexte.Horloge.Avancer(TimeSpan.FromDays(7));
        var (statut, corps, _) = await GetAsync(s, "/api/v1/officines?commune=1601");
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "instantane_trop_ancien"), (statut, corps.GetProperty("code").GetString()));
        Assert.Equal("indisponible", (await GetAsync(s, "/api/v1/etat")).Corps.GetProperty("etat").GetString());
    }

    [Fact]
    public async Task Gardes_perimees_ni_statut_de_garde_ni_gardes_a_venir_dans_la_liste_et_la_fiche()
    {
        // Défaut n° 1 de la recette du lot M (2026-12-01) : après le seuil de fraîcheur, la liste et la fiche ne disent plus « de garde »
        var garde = new GardeVitrineV1(Jeu.Id(101), "Pharmacie 101", "12 rue Exemple", "0210000000", 1601, "nuit", "commune", Jeu.Mardi10h.AddHours(-1), Jeu.Mardi10h.AddDays(2));
        await using var s = await ServeurEssai.DemarrerAsync(Jeu.Instantane(officines: Officines(5), gardes: [garde]));
        var fiche = (await GetAsync(s, $"/api/v1/officines/{Jeu.Id(101)}")).Corps;
        Assert.Equal("de_garde", fiche.GetProperty("statut").GetProperty("code").GetString());
        Assert.Equal(1, fiche.GetProperty("gardes").GetArrayLength());

        s.Contexte.Horloge.Avancer(TimeSpan.FromHours(7));
        var perimee = (await GetAsync(s, $"/api/v1/officines/{Jeu.Id(101)}")).Corps;
        Assert.NotEqual("de_garde", perimee.GetProperty("statut").GetProperty("code").GetString());
        Assert.Equal(0, perimee.GetProperty("gardes").GetArrayLength());
        var liste = (await GetAsync(s, "/api/v1/officines?commune=1601")).Corps.GetProperty("elements").EnumerateArray();
        Assert.DoesNotContain(liste, e => e.GetProperty("deGarde").GetBoolean());
    }

    // ---------------------------------------------------------------- recherche, bornes, ordre

    [Fact]
    public async Task Pagination_bornee_et_100_resultats_au_plus()
    {
        await using var s = await ServeurEssai.DemarrerAsync(Jeu.Instantane(officines: Officines(130)));
        var p1 = (await GetAsync(s, "/api/v1/officines?commune=1601")).Corps;
        Assert.Equal((20, 100, 1, 20), (p1.GetProperty("elements").GetArrayLength(), p1.GetProperty("total").GetInt32(), p1.GetProperty("page").GetInt32(), p1.GetProperty("taille").GetInt32()));
        Assert.Equal(20, (await GetAsync(s, "/api/v1/officines?commune=1601&page=5")).Corps.GetProperty("elements").GetArrayLength());
        Assert.Equal(7, (await GetAsync(s, "/api/v1/officines?commune=1601&taille=7")).Corps.GetProperty("elements").GetArrayLength());
        foreach (var mauvais in new[] { "page=6", "page=0", "taille=21", "taille=0", "page=abc", "page=-1", "page=1&page=2" })
        {
            var (statut, corps, _) = await GetAsync(s, "/api/v1/officines?commune=1601&" + mauvais);
            Assert.Equal(HttpStatusCode.BadRequest, statut);
            Assert.Equal("parametres", corps.GetProperty("code").GetString());
        }
        // Toutes les pages réunies : 100 officines distinctes, jamais plus
        var ids = new HashSet<string>();
        for (var page = 1; page <= 5; page++)
            foreach (var e in (await GetAsync(s, $"/api/v1/officines?commune=1601&page={page}")).Corps.GetProperty("elements").EnumerateArray())
                ids.Add(e.GetProperty("id").GetString()!);
        Assert.Equal(100, ids.Count);
    }

    [Theory]
    [InlineData("/api/v1/officines")]
    [InlineData("/api/v1/officines?commune=1601&wilaya=16")]
    [InlineData("/api/v1/officines?commune=9999")]
    [InlineData("/api/v1/officines?wilaya=99")]
    [InlineData("/api/v1/officines?autour=x")]
    [InlineData("/api/v1/officines?commune=1601&langue=de")]
    [InlineData("/api/v1/officines?commune=1601&ouvertes=oui")]
    [InlineData("/api/v1/gardes?commune=1601&quand=hier")]
    [InlineData("/api/v1/officines/ABC")]
    public async Task Parametres_invalides_400(string chemin)
    {
        await using var s = await ServeurEssai.DemarrerAsync();
        var (statut, corps, _) = await GetAsync(s, chemin);
        Assert.Equal(HttpStatusCode.BadRequest, statut);
        Assert.Equal("parametres", corps.GetProperty("code").GetString());
    }

    [Fact]
    public async Task Autour_voisines_puis_elargissement_a_la_wilaya()
    {
        // Peu d'officines proches : élargissement à la wilaya (la commune lointaine apparaît), ordre par distance
        var peu = new List<OfficineVitrineV1> { Jeu.Officine(Jeu.Id(1), 1640), Jeu.Officine(Jeu.Id(2), 1601), Jeu.Officine(Jeu.Id(3), 1650), Jeu.Officine(Jeu.Id(4), 3101) };
        await using (var s = await ServeurEssai.DemarrerAsync(Jeu.Instantane(officines: peu)))
        {
            var elements = (await GetAsync(s, "/api/v1/officines?autour=1601")).Corps.GetProperty("elements").EnumerateArray().ToList();
            Assert.Equal([Jeu.Id(2), Jeu.Id(1), Jeu.Id(3)], elements.Select(e => e.GetProperty("id").GetString()));
            Assert.True(elements[0].GetProperty("memeCommune").GetBoolean());
            Assert.Equal(0, elements[0].GetProperty("distanceKm").GetDouble());
            Assert.Equal(20, elements[1].GetProperty("distanceKm").GetDouble());
            Assert.False(elements[1].GetProperty("memeCommune").GetBoolean());
        }
        // Assez d'officines proches : pas d'élargissement
        var assez = Officines(5, 1602).Append(Jeu.Officine(Jeu.Id(3), 1650)).ToList();
        await using (var s = await ServeurEssai.DemarrerAsync(Jeu.Instantane(officines: assez)))
        {
            var ids = (await GetAsync(s, "/api/v1/officines?autour=1601")).Corps.GetProperty("elements").EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
            Assert.Equal(5, ids.Count);
            Assert.DoesNotContain(Jeu.Id(3), ids);
        }
    }

    [Fact]
    public async Task Rotation_stable_dans_la_journee_et_ordre_wilaya_par_distance()
    {
        await using var s = await ServeurEssai.DemarrerAsync(Jeu.Instantane(officines: [.. Officines(10), Jeu.Officine(Jeu.Id(1), 1650)]));
        async Task<List<string?>> Ordre() => (await GetAsync(s, "/api/v1/officines?wilaya=16")).Corps.GetProperty("elements").EnumerateArray().Select(e => e.GetProperty("id").GetString()).ToList();
        var matin = await Ordre();
        s.Contexte.Horloge.Avancer(TimeSpan.FromHours(3));
        Assert.Equal(matin, await Ordre());
        Assert.Equal(11, matin.Count);
        // Centre de la wilaya 16 (moyenne des centres) plus proche d'Alger-Centre que de la commune lointaine
        Assert.Equal(Jeu.Id(1), matin[^1]);
    }

    [Fact]
    public async Task Filtre_ouvertes_garde_comprise()
    {
        // Mardi 13:00 : fermées entre deux plages ; l'officine de garde reste
        var garde = new GardeVitrineV1(Jeu.Id(101), "Pharmacie 101", "12 rue Exemple", "0210000000", 1601, "nuit", "commune", Jeu.Mardi10h, Jeu.Mardi10h.AddHours(12));
        await using var s = await ServeurEssai.DemarrerAsync(Jeu.Instantane(officines: Officines(5), gardes: [garde]));
        s.Contexte.Horloge.Avancer(TimeSpan.FromHours(3));
        var page = (await GetAsync(s, "/api/v1/officines?commune=1601&ouvertes=true")).Corps;
        Assert.Equal(1, page.GetProperty("total").GetInt32());
        var e = page.GetProperty("elements")[0];
        Assert.True(e.GetProperty("deGarde").GetBoolean());
        Assert.Equal("de_garde", e.GetProperty("statut").GetProperty("code").GetString());
        Assert.Equal(5, (await GetAsync(s, "/api/v1/officines?commune=1601")).Corps.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Fiche_complete_et_officine_inconnue_404()
    {
        var o = Jeu.Officine(Jeu.Id(1), exceptions: [new ExceptionVitrineV1(new DateOnly(2026, 12, 24), new DateOnly(2026, 12, 26), "fermee", [])]) with { Telephones = ["0210000000", "0550000000"] };
        await using var s = await ServeurEssai.DemarrerAsync(Jeu.Instantane(officines: [o]));
        var (statut, f, _) = await GetAsync(s, $"/api/v1/officines/{Jeu.Id(1)}?langue=ar");
        Assert.Equal(HttpStatusCode.OK, statut);
        Assert.Equal(7, f.GetProperty("semaine")[0].GetProperty("jour").GetInt32()); // dimanche d'abord (Q20)
        Assert.Equal(6, f.GetProperty("semaine")[6].GetProperty("jour").GetInt32());
        Assert.Equal("الجزائر الوسطى", f.GetProperty("commune").GetProperty("nom").GetString());
        Assert.Equal("1601", f.GetProperty("daira").GetProperty("code").GetString());
        Assert.Equal("commune", f.GetProperty("position").GetProperty("precision").GetString());
        Assert.Equal("0550000000", f.GetProperty("telephone2").GetString());
        Assert.Equal(1, f.GetProperty("exceptions").GetArrayLength());
        Assert.StartsWith("geo:0,0?q=", f.GetProperty("lienItineraire").GetString());
        Assert.Equal("Pharmacie Exemple", f.GetProperty("nom").GetString()); // jamais traduit
        Assert.EndsWith("+01:00", f.GetProperty("majLe").GetString());

        var (s404, p, _) = await GetAsync(s, $"/api/v1/officines/{Jeu.Id(2)}");
        Assert.Equal((HttpStatusCode.NotFound, "officine_inconnue"), (s404, p.GetProperty("code").GetString()));
    }

    [Fact]
    public async Task Gardes_zone_wilaya_et_officine_sans_accord()
    {
        var gardes = new List<GardeVitrineV1>
        {
            new(null, "Pharmacie Sans Accord", null, "0210000005", 1602, "nuit", "commune", Jeu.Mardi10h.AddHours(-2), Jeu.Mardi10h.AddHours(10)),
            new(Jeu.Id(1), "Pharmacie Exemple", "12 rue Exemple", "0210000000", 1650, "week_end", "wilaya", Jeu.Mardi10h.AddHours(-2), Jeu.Mardi10h.AddHours(10)),
            new(null, "Pharmacie Oran", null, null, 3101, "nuit", "commune", Jeu.Mardi10h.AddHours(-2), Jeu.Mardi10h.AddHours(10)),
            new(null, "Pharmacie Demain", null, null, 1601, "nuit", "commune", Jeu.Mardi10h.AddDays(1), Jeu.Mardi10h.AddDays(1).AddHours(10)),
        };
        await using var s = await ServeurEssai.DemarrerAsync(Jeu.Instantane(officines: [Jeu.Officine(Jeu.Id(1), 1650)], gardes: gardes));
        var maintenant = (await GetAsync(s, "/api/v1/gardes?commune=1601")).Corps.GetProperty("gardes").EnumerateArray().ToList();
        Assert.Equal(["Pharmacie Exemple"], maintenant.Select(g => g.GetProperty("nom").GetString())); // zone wilaya ; commune voisine exclue
        Assert.Equal(Jeu.Id(1), maintenant[0].GetProperty("officineId").GetString());
        var autour = (await GetAsync(s, "/api/v1/gardes?autour=1601")).Corps.GetProperty("gardes").EnumerateArray().ToList();
        Assert.Equal(JsonValueKind.Null, autour.Single(g => g.GetProperty("nom").GetString() == "Pharmacie Sans Accord").GetProperty("officineId").ValueKind);
        Assert.DoesNotContain(autour, g => g.GetProperty("nom").GetString() == "Pharmacie Oran");
        var demain = (await GetAsync(s, "/api/v1/gardes?commune=1601&quand=demain")).Corps.GetProperty("gardes").EnumerateArray().Select(g => g.GetProperty("nom").GetString()).ToList();
        Assert.Contains("Pharmacie Demain", demain);
    }

    [Fact]
    public async Task Referentiel_et_ETag_304()
    {
        await using var s = await ServeurEssai.DemarrerAsync();
        var (_, referentiel, r) = await GetAsync(s, "/api/v1/referentiel");
        Assert.Equal("050-054", referentiel.GetProperty("version").GetString());
        Assert.Equal("public, max-age=86400", r.Headers.CacheControl!.ToString());
        var etag = r.Headers.ETag!.ToString();
        var (s304, _, _) = await GetAsync(s, "/api/v1/referentiel", d => d.Headers.TryAddWithoutValidation("If-None-Match", etag));
        Assert.Equal(HttpStatusCode.NotModified, s304);

        var (_, _, liste) = await GetAsync(s, "/api/v1/officines?commune=1601");
        var etagListe = liste.Headers.ETag!.ToString();
        Assert.StartsWith("\"1-", etagListe);
        Assert.Equal("public, max-age=60", liste.Headers.CacheControl!.ToString());
        Assert.Equal(HttpStatusCode.NotModified, (await GetAsync(s, "/api/v1/officines?commune=1601", d => d.Headers.TryAddWithoutValidation("If-None-Match", etagListe))).Statut);
        // Une minute plus tard, le statut d'ouverture peut avoir changé : nouvel ETag
        s.Contexte.Horloge.Avancer(TimeSpan.FromMinutes(1));
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, "/api/v1/officines?commune=1601", d => d.Headers.TryAddWithoutValidation("If-None-Match", etagListe))).Statut);
    }

    // ---------------------------------------------------------------- limites

    [Fact]
    public async Task Limite_par_minute_429_avec_Retry_After_sans_la_valeur_de_la_limite()
    {
        await using var s = await ServeurEssai.DemarrerAsync(regler: o => o.Limites.ParMinute = 3);
        for (var n = 0; n < 3; n++) Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, "/api/v1/officines?commune=1601")).Statut);
        var (statut, corps, r) = await GetAsync(s, "/api/v1/gardes?commune=1601");
        Assert.Equal(HttpStatusCode.TooManyRequests, statut);
        Assert.Equal("trop_de_requetes", corps.GetProperty("code").GetString());
        Assert.True(int.Parse(r.Headers.GetValues("Retry-After").Single()) is > 0 and <= 60);
        Assert.DoesNotContain("3", corps.GetProperty("detail").GetString()!);
        // /etat a sa propre limite
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, "/api/v1/etat")).Statut);
    }

    [Fact]
    public async Task Limite_par_jour_et_referentiel_par_heure()
    {
        await using var s = await ServeurEssai.DemarrerAsync(regler: o => { o.Limites.ParJour = 2; o.Limites.ReferentielParHeure = 1; });
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, "/api/v1/officines?commune=1601")).Statut);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, "/api/v1/officines?commune=1601")).Statut);
        var (statut, _, r) = await GetAsync(s, "/api/v1/officines?commune=1601");
        Assert.Equal(HttpStatusCode.TooManyRequests, statut);
        Assert.True(int.Parse(r.Headers.GetValues("Retry-After").Single()) > 60);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, "/api/v1/referentiel")).Statut);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await GetAsync(s, "/api/v1/referentiel")).Statut);
    }

    [Fact]
    public async Task En_tete_X_Forwarded_For_ignore_sans_proxy_de_confiance()
    {
        await using var s = await ServeurEssai.DemarrerAsync(regler: o => o.Limites.ParMinute = 2);
        HttpStatusCode? dernier = null;
        for (var n = 1; n <= 3; n++)
            dernier = (await GetAsync(s, "/api/v1/officines?commune=1601", d => d.Headers.TryAddWithoutValidation("X-Forwarded-For", $"203.0.113.{n}"))).Statut;
        Assert.Equal(HttpStatusCode.TooManyRequests, dernier);
    }

    [Fact]
    public async Task En_tete_X_Forwarded_For_cru_pour_le_proxy_de_confiance()
    {
        await using var s = await ServeurEssai.DemarrerAsync(regler: o => { o.Limites.ParMinute = 2; o.ProxysDeConfiance.Add("127.0.0.1"); });
        for (var n = 1; n <= 4; n++)
            Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, "/api/v1/officines?commune=1601", d => d.Headers.TryAddWithoutValidation("X-Forwarded-For", $"203.0.113.{n}"))).Statut);
    }

    [Fact]
    public void Cle_de_limite_IPv6_reduite_au_prefixe_64()
    {
        Assert.Equal(Api.Limites.Cle(IPAddress.Parse("2001:db8:1:2:aaaa::1")), Api.Limites.Cle(IPAddress.Parse("2001:db8:1:2:bbbb::9")));
        Assert.NotEqual(Api.Limites.Cle(IPAddress.Parse("2001:db8:1:2::1")), Api.Limites.Cle(IPAddress.Parse("2001:db8:1:3::1")));
        Assert.Equal("192.0.2.7", Api.Limites.Cle(IPAddress.Parse("::ffff:192.0.2.7")));
    }

    // ---------------------------------------------------------------- en-têtes, CORS, cookies, méthodes, ProblemDetails

    [Theory]
    [InlineData("/api/v1/etat")]
    [InlineData("/api/v1/officines?commune=1601")]
    [InlineData("/api/v1/officines/aaaaaaaaaaaa")]
    [InlineData("/api/v1/inconnue")]
    [InlineData("/autre")]
    public async Task En_tetes_de_securite_sur_toutes_les_reponses_sans_CORS_ni_cookie(string chemin)
    {
        await using var s = await ServeurEssai.DemarrerAsync();
        var (_, _, r) = await GetAsync(s, chemin, d => d.Headers.TryAddWithoutValidation("Origin", "https://site-tiers.example"));
        Assert.Equal("max-age=31536000; includeSubDomains", r.Headers.GetValues("Strict-Transport-Security").Single());
        Assert.Contains("default-src 'self'", r.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Contains("frame-ancestors 'none'", r.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Equal("nosniff", r.Headers.GetValues("X-Content-Type-Options").Single());
        Assert.Equal("no-referrer", r.Headers.GetValues("Referrer-Policy").Single());
        Assert.Equal("geolocation=(self), camera=(), microphone=(), payment=()", r.Headers.GetValues("Permissions-Policy").Single());
        Assert.Equal("same-origin", r.Headers.GetValues("Cross-Origin-Opener-Policy").Single());
        Assert.Equal("same-origin", r.Headers.GetValues("Cross-Origin-Resource-Policy").Single());
        Assert.False(r.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(r.Headers.Contains("Set-Cookie"));
        Assert.False(r.Headers.Contains("Server"));
    }

    [Theory]
    [InlineData("OPTIONS")]
    [InlineData("POST")]
    [InlineData("PUT")]
    [InlineData("DELETE")]
    public async Task Autre_methode_que_GET_HEAD_405_y_compris_preflight_CORS(string methode)
    {
        await using var s = await ServeurEssai.DemarrerAsync();
        using var d = new HttpRequestMessage(new HttpMethod(methode), "/api/v1/officines?commune=1601");
        d.Headers.TryAddWithoutValidation("Origin", "https://site-tiers.example");
        d.Headers.TryAddWithoutValidation("Access-Control-Request-Method", "GET");
        var r = await s.Public.SendAsync(d);
        Assert.Equal(HttpStatusCode.MethodNotAllowed, r.StatusCode);
        Assert.Equal("GET, HEAD", string.Join(", ", r.Content.Headers.Allow));
        Assert.False(r.Headers.Contains("Access-Control-Allow-Origin"));
        Assert.False(r.Headers.Contains("Access-Control-Allow-Methods"));
    }

    [Fact]
    public async Task HEAD_sans_corps()
    {
        await using var s = await ServeurEssai.DemarrerAsync();
        var r = await s.Public.SendAsync(new HttpRequestMessage(HttpMethod.Head, "/api/v1/officines?commune=1601"));
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Empty(await r.Content.ReadAsByteArrayAsync());
    }

    [Fact]
    public async Task ProblemDetails_traduit_sans_detail_technique()
    {
        await using var s = await ServeurEssai.DemarrerAsync();
        var (statut, p, r) = await GetAsync(s, "/api/v1/officines?langue=ar");
        Assert.Equal(HttpStatusCode.BadRequest, statut);
        Assert.Equal("application/problem+json", r.Content.Headers.ContentType!.MediaType);
        Assert.Equal("no-store", r.Headers.CacheControl!.ToString());
        Assert.Equal("/erreurs/parametres", p.GetProperty("type").GetString());
        Assert.Equal("معطيات غير صالحة", p.GetProperty("title").GetString());
        Assert.Equal(400, p.GetProperty("status").GetInt32());
        Assert.Equal("parametres", p.GetProperty("code").GetString());
        Assert.True(p.TryGetProperty("traceId", out _));
        Assert.True(p.TryGetProperty("detail", out _));
        Assert.False(p.TryGetProperty("exception", out _));
    }

    [Fact]
    public async Task Port_public_sans_route_d_ingestion_ni_sante()
    {
        await using var s = await ServeurEssai.DemarrerAsync();
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(s, "/sante")).Statut);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(s, SignatureInstantane.RouteIngestion)).Statut);
        var post = await s.Public.PostAsync(SignatureInstantane.RouteIngestion, new ByteArrayContent([1]));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, post.StatusCode);
    }
}
