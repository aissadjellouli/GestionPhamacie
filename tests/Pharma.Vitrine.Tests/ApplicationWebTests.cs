using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pharma.Vitrine.Tests;

/// <summary>Emplacement du wwwroot de l'application patient (lot P1), cherché depuis le dossier des tests.</summary>
public static class ApplicationWeb
{
    public static string Racine()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d is not null; d = d.Parent)
        {
            var candidat = Path.Combine(d.FullName, "src", "Pharma.Vitrine", "wwwroot");
            if (Directory.Exists(candidat)) return candidat;
        }
        throw new DirectoryNotFoundException("src/Pharma.Vitrine/wwwroot introuvable depuis " + AppContext.BaseDirectory);
    }

    public static IEnumerable<string> Textes() =>
        Directory.EnumerateFiles(Racine(), "*.*", SearchOption.AllDirectories).Where(f => Path.GetExtension(f) is ".html" or ".js" or ".css" or ".json" or ".webmanifest");
}

/// <summary>Application patient « Tracodex Qarib » servie par la vitrine : fichiers statiques, verrou, en-têtes, manifeste, textes, aucune ressource externe.</summary>
public class ApplicationWebTests
{
    private static async Task<HttpResponseMessage> GetAsync(ServeurEssai s, string chemin) => await s.Public.GetAsync(chemin);

    [Fact]
    public async Task Config_patient_livree_telle_quelle_par_defaut_et_simulee_en_developpement_seulement_sur_reglage()
    {
        // Par défaut (production) : le fichier livré, interrupteur coupé
        await using (var s = await ServeurEssai.DemarrerAsync(avecWeb: true))
        {
            var livre = await (await GetAsync(s, "/js/config.js")).Content.ReadAsStringAsync();
            Assert.Contains("PATIENT = Object.freeze({ actif: false, simule: true })", livre);
        }
        // Développement avec Vitrine:PatientEssai = simule : interrupteur ouvert, réponses simulées, reste du fichier inchangé
        await using (var s = await ServeurEssai.DemarrerAsync(regler: o => o.PatientEssai = "simule", avecWeb: true, environnement: "Development"))
        {
            var r = await GetAsync(s, "/js/config.js");
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
            Assert.Equal("text/javascript", r.Content.Headers.ContentType!.MediaType);
            Assert.Equal("no-cache", r.Headers.CacheControl!.ToString());
            var texte = await r.Content.ReadAsStringAsync();
            Assert.Contains("PATIENT = Object.freeze({ actif: true, simule: true })", texte);
            Assert.DoesNotContain("actif: false", texte);
            Assert.Contains("export const VERSIONS", texte);
        }
        // Développement avec PatientEssai = reel : vraies réponses
        await using (var s = await ServeurEssai.DemarrerAsync(regler: o => { o.PatientEssai = "reel"; o.PatientEssaiAdresse = "http://127.0.0.1:9"; }, avecWeb: true, environnement: "Development"))
            Assert.Contains("PATIENT = Object.freeze({ actif: true, simule: false })", await (await GetAsync(s, "/js/config.js")).Content.ReadAsStringAsync());
        // Le fichier du dépôt n'est jamais changé
        Assert.Contains("actif: false", File.ReadAllText(Path.Combine(ApplicationWeb.Racine(), "js", "config.js")));
    }

    [Fact]
    public async Task Essai_reel_renvoie_api_patient_au_service_et_503_s_il_est_arrete()
    {
        // Faux service patient : renvoie ce qu'il a reçu, pose un cookie
        var b = WebApplication.CreateBuilder();
        b.WebHost.UseUrls("http://127.0.0.1:0");
        b.Logging.ClearProviders();
        await using var faux = b.Build();
        faux.Run(async ctx =>
        {
            var corps = await new StreamReader(ctx.Request.Body).ReadToEndAsync();
            ctx.Response.StatusCode = 201;
            ctx.Response.Headers.SetCookie = "__Host-qarib_session=abc; Path=/; Secure; HttpOnly";
            ctx.Response.ContentType = "application/json";
            await ctx.Response.WriteAsync(JsonSerializer.Serialize(new { m = ctx.Request.Method, p = ctx.Request.Path.Value + ctx.Request.QueryString.Value, c = corps, o = ctx.Request.Headers.Origin.ToString(), k = ctx.Request.Headers.Cookie.ToString() }));
        });
        await faux.StartAsync();
        var adresse = faux.Urls.Single();

        await using (var s = await ServeurEssai.DemarrerAsync(regler: o => { o.PatientEssai = "reel"; o.PatientEssaiAdresse = adresse; }, avecWeb: true, environnement: "Development"))
        {
            using var m = new HttpRequestMessage(HttpMethod.Post, "/api/patient/v1/ordonnances?x=1") { Content = new StringContent("{\"a\":1}", System.Text.Encoding.UTF8, "application/json") };
            m.Headers.Add("Origin", "http://localhost:5096");
            m.Headers.Add("Cookie", "__Host-qarib_session=xyz");
            var r = await s.Public.SendAsync(m);
            Assert.Equal(HttpStatusCode.Created, r.StatusCode);
            Assert.Contains("__Host-qarib_session=abc", r.Headers.GetValues("Set-Cookie").Single());
            using var j = JsonDocument.Parse(await r.Content.ReadAsStringAsync());
            Assert.Equal(("POST", "/api/patient/v1/ordonnances?x=1", "{\"a\":1}", "http://localhost:5096", "__Host-qarib_session=xyz"),
                (j.RootElement.GetProperty("m").GetString(), j.RootElement.GetProperty("p").GetString(), j.RootElement.GetProperty("c").GetString(),
                 j.RootElement.GetProperty("o").GetString(), j.RootElement.GetProperty("k").GetString()));
        }
        // Service patient arrêté : 503 (l'application affiche « Envoi d'ordonnance indisponible »)
        await faux.StopAsync();
        await using (var s = await ServeurEssai.DemarrerAsync(regler: o => { o.PatientEssai = "reel"; o.PatientEssaiAdresse = adresse; }, avecWeb: true, environnement: "Development"))
            Assert.Equal(HttpStatusCode.ServiceUnavailable, (await GetAsync(s, "/api/patient/v1/avertissement")).StatusCode);
        // Sans le réglage : /api/patient n'est pas renvoyé (le port public n'accepte que GET et HEAD)
        await using (var s = await ServeurEssai.DemarrerAsync(avecWeb: true))
            Assert.Equal(HttpStatusCode.MethodNotAllowed, (await s.Public.PostAsync("/api/patient/v1/ordonnances", new StringContent("{}"))).StatusCode);
    }

    [Fact]
    public async Task Racine_sert_la_page_avec_les_en_tetes_de_securite_sans_cookie()
    {
        await using var s = await ServeurEssai.DemarrerAsync(avecWeb: true);
        var r = await GetAsync(s, "/");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("text/html", r.Content.Headers.ContentType!.MediaType);
        Assert.Contains("Tracodex Qarib", await r.Content.ReadAsStringAsync());
        Assert.Equal("no-cache", r.Headers.CacheControl!.ToString());
        Assert.Contains("default-src 'self'", r.Headers.GetValues("Content-Security-Policy").Single());
        Assert.False(r.Headers.Contains("Set-Cookie"));
        Assert.False(r.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task Service_ferme_ne_sert_aucun_fichier_mais_l_etat_repond()
    {
        await using var s = await ServeurEssai.DemarrerAsync(regler: o => o.Ouverte = false, avecWeb: true);
        foreach (var chemin in new[] { "/", "/index.html", "/js/app.js", "/manifest.webmanifest" })
        {
            var r = await GetAsync(s, chemin);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
            Assert.Contains("service_ferme", await r.Content.ReadAsStringAsync());
        }
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, "/api/v1/etat")).StatusCode);
    }

    [Fact]
    public async Task Manifeste_nom_icones_et_type()
    {
        await using var s = await ServeurEssai.DemarrerAsync(avecWeb: true);
        var r = await GetAsync(s, "/manifest.webmanifest");
        Assert.Equal("application/manifest+json", r.Content.Headers.ContentType!.MediaType);
        var m = JsonDocument.Parse(await r.Content.ReadAsStringAsync()).RootElement;
        Assert.Equal("Tracodex Qarib", m.GetProperty("name").GetString());
        Assert.Equal("Qarib", m.GetProperty("short_name").GetString());
        Assert.Equal("standalone", m.GetProperty("display").GetString());
        var icones = m.GetProperty("icons").EnumerateArray().ToList();
        Assert.Contains(icones, i => i.GetProperty("sizes").GetString() == "192x192");
        Assert.Contains(icones, i => i.GetProperty("sizes").GetString() == "512x512");
        Assert.Contains(icones, i => i.GetProperty("purpose").GetString() == "maskable");
        foreach (var i in icones) Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, i.GetProperty("src").GetString()!)).StatusCode);
    }

    [Fact]
    public async Task Fichiers_precaches_par_le_service_worker_existent_et_sont_servis()
    {
        await using var s = await ServeurEssai.DemarrerAsync(avecWeb: true);
        var sw = await File.ReadAllTextAsync(Path.Combine(ApplicationWeb.Racine(), "sw.js"));
        var liste = Regex.Match(sw, @"const FICHIERS = \[(.*?)\];", RegexOptions.Singleline).Groups[1].Value;
        var chemins = Regex.Matches(liste, "'(/[^']*)'").Select(m => m.Groups[1].Value).ToList();
        Assert.True(chemins.Count > 15);
        foreach (var chemin in chemins) Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, chemin)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, "/sw.js")).StatusCode);
    }

    [Fact]
    public async Task Polices_embarquees_avec_licence_et_cache_d_une_semaine()
    {
        await using var s = await ServeurEssai.DemarrerAsync(avecWeb: true);
        var r = await GetAsync(s, "/polices/NotoNaskhArabic-variable.ttf");
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal("public, max-age=604800", r.Headers.CacheControl!.ToString());
        foreach (var licence in new[] { "/polices/OFL-NotoNaskhArabic.txt", "/polices/OFL-Poppins.txt" })
            Assert.Equal(HttpStatusCode.OK, (await GetAsync(s, licence)).StatusCode);
    }

    [Fact]
    public async Task Textes_fr_ar_en_memes_cles_nom_arabe_et_aucune_cle_vide()
    {
        var racine = ApplicationWeb.Racine();
        var textes = new Dictionary<string, Dictionary<string, string>>();
        foreach (var l in new[] { "fr", "ar", "en" })
            textes[l] = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(Path.Combine(racine, "i18n", l + ".json")))!;
        Assert.Equal(textes["fr"].Keys.Order(), textes["ar"].Keys.Order());
        Assert.Equal(textes["fr"].Keys.Order(), textes["en"].Keys.Order());
        Assert.Equal("تراكودكس قريب", textes["ar"]["nom"]);
        Assert.Equal("Tracodex Qarib", textes["fr"]["nom"]);
        Assert.All(textes.Values.SelectMany(d => d.Values), v => Assert.False(string.IsNullOrWhiteSpace(v)));
        // Chaque clé utilisée de façon littérale dans le code existe en français
        var utilisees = Regex.Matches(string.Join('\n', Directory.EnumerateFiles(Path.Combine(racine, "js"), "*.js").Select(File.ReadAllText)), @"\bt\('([a-z_]+(?:\.[a-z_]+)+|[a-z_]+)'")
            .Select(m => m.Groups[1].Value).Distinct();
        Assert.All(utilisees, k => Assert.True(textes["fr"].ContainsKey(k), "clé absente : " + k));
        // Textes provisoires marqués
        Assert.Contains("à valider", textes["fr"]["provisoire"]);
    }

    [Fact]
    public void Aucune_ressource_externe_ni_style_ou_script_en_ligne()
    {
        // Seule exception : l'adresse de l'itinéraire Google Maps (lien ouvert par le patient, aucune requête de l'application ;
        // « go itinéraire A » du titulaire du 2026-12-01), une seule fois, dans util.js
        const string itineraire = "https://www.google.com/maps/dir/?api=1&destination=";
        var util = File.ReadAllText(Path.Combine(ApplicationWeb.Racine(), "js", "util.js"));
        Assert.Equal(1, util.Split(itineraire).Length - 1);
        foreach (var f in ApplicationWeb.Textes())
        {
            var texte = File.ReadAllText(f).Replace(itineraire, "", StringComparison.Ordinal);
            Assert.False(Regex.IsMatch(texte, @"https?://|(?<![:\w])//cdn|fonts\.googleapis|fonts\.gstatic"), "adresse externe dans " + f);
        }
        // Le lien d'itinéraire s'ouvre à part et sans référent
        Assert.Contains("rel: 'noopener noreferrer'", util);
        var html = File.ReadAllText(Path.Combine(ApplicationWeb.Racine(), "index.html"));
        Assert.DoesNotContain("<style", html);
        Assert.DoesNotMatch(@"\sstyle\s*=", html);
        Assert.DoesNotMatch(@"\son[a-z]+\s*=", html);
        Assert.DoesNotMatch(@"<script(?![^>]*\ssrc=)", html);
        var js = string.Join('\n', Directory.EnumerateFiles(Path.Combine(ApplicationWeb.Racine(), "js"), "*.js").Select(File.ReadAllText));
        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotContain("document.cookie =", js);
        Assert.DoesNotContain("eval(", js);
    }

    [Fact]
    public async Task Methodes_autres_que_get_refusees_et_port_d_ingestion_sans_fichiers()
    {
        await using var s = await ServeurEssai.DemarrerAsync(avecWeb: true);
        var post = await s.Public.PostAsync("/", new StringContent(""));
        Assert.Equal(HttpStatusCode.MethodNotAllowed, post.StatusCode);
        using var ingestion = s.ClientIngestion(null);
        Assert.Equal(HttpStatusCode.NotFound, (await ingestion.GetAsync("/index.html")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await GetAsync(s, "/fichier-inconnu")).StatusCode);
    }

    // ---- Logo Tracodex (chantier « Diffusion », 2026-12-01) : Qarib prend la gélule teal du poste et du central ----

    private static string LogoTracodex() =>
        Regex.Match(File.ReadAllText(Path.Combine(ApplicationWeb.Racine(), "..", "..", "Pharma.Desktop", "wwwroot", "img", "logo.svg")), @"<svg[^>]*>(.*)</svg>", RegexOptions.Singleline)
            .Groups[1].Value.ReplaceLineEndings("").Trim();

    private static (int Largeur, int Hauteur) DimensionsPng(string chemin)
    {
        var o = File.ReadAllBytes(chemin);
        Assert.Equal(new byte[] { 0x89, 0x50, 0x4E, 0x47 }, o[..4]);
        return (System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(o.AsSpan(16, 4)), System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(o.AsSpan(20, 4)));
    }

    [Fact]
    public void Les_icones_et_le_logo_de_l_en_tete_sont_le_logo_tracodex_et_le_cache_change_de_version()
    {
        var icones = Path.Combine(ApplicationWeb.Racine(), "icones");
        var logo = LogoTracodex();
        Assert.Contains("#0F766E", logo);
        foreach (var svg in new[] { "icone.svg", "favicon.svg", "icone-masquable.svg" })
            Assert.Contains(logo, File.ReadAllText(Path.Combine(icones, svg)).ReplaceLineEndings(""));   // même dessin que le poste et le central
        foreach (var (png, cote) in new[] { ("icone-180.png", 180), ("icone-192.png", 192), ("icone-512.png", 512), ("icone-masquable-512.png", 512) })
            Assert.Equal((cote, cote), DimensionsPng(Path.Combine(icones, png)));
        // Icône masquable : le logo reste dans la zone sûre (cercle central de 80 % de la largeur) ; l'ancien dessin (pastille blanche) a disparu
        var masquable = File.ReadAllText(Path.Combine(icones, "icone-masquable.svg"));
        var m = Regex.Match(masquable, @"<svg x=""(\d+)"" y=""(\d+)"" width=""(\d+)"" height=""(\d+)""");
        Assert.True(m.Success);
        var (x, taille) = (int.Parse(m.Groups[1].Value), int.Parse(m.Groups[3].Value));
        Assert.True(x >= 512 * 0.1 && x + taille <= 512 * 0.9, "logo hors de la zone sûre de l'icône masquable");
        Assert.DoesNotContain("M256 92C190 92", File.ReadAllText(Path.Combine(icones, "icone.svg")));
        // L'en-tête de l'application montre ce logo ; le cache de l'application change de version (les anciennes icônes sont remplacées)
        Assert.Contains("src=\"/icones/icone.svg\"", File.ReadAllText(Path.Combine(ApplicationWeb.Racine(), "index.html")));
        // Version 12 au moins (v13 le 2026-12-13 : réservations sans prix) : le cache ne revient jamais en arrière
        var version = Regex.Match(File.ReadAllText(Path.Combine(ApplicationWeb.Racine(), "sw.js")), @"const VERSION = 'qarib-v(\d+)';");
        Assert.True(version.Success && int.Parse(version.Groups[1].Value) >= 12);
    }

    [Fact]
    public void Style_du_poste_repris_coins_de_8_px_relief_et_selection_en_bronze_et_cache_renouvele()
    {
        // Go du titulaire du 2026-12-15 : le style du poste est la référence (contrôle complet des trois feuilles : JetonsCommunsTroisFeuillesTests)
        var css = File.ReadAllText(Path.Combine(ApplicationWeb.Racine(), "css", "qarib.css")).ReplaceLineEndings("\n");
        Assert.Contains("padding: 6px 16px; border-radius: 8px; border: 1px solid var(--bordure-champ);", css);   // puce : plus de pilule
        Assert.DoesNotContain(".puce[aria-current=\"true\"] { background: var(--accent);", css);   // plus de sélection pleine (vert, texte blanc)
        Assert.Contains(".onglets a[aria-current=\"page\"],\n.onglets a[aria-current=\"page\"]:is(:hover, :focus-visible, :active) { background: var(--menu-entree); border-color: var(--bronze-selection);", css);
        Assert.Contains("--bronze-selection: #9C6327; --bronze-selection-bord: #B5762F; --bronze-selection-entete: #E3A869;", css);
        Assert.Contains(".btn-langue[aria-pressed=\"true\"],", css);
        // Le cache de l'application change de version pour que les téléphones reçoivent la nouvelle feuille
        var version = Regex.Match(File.ReadAllText(Path.Combine(ApplicationWeb.Racine(), "sw.js")), @"const VERSION = 'qarib-v(\d+)';");
        Assert.True(version.Success && int.Parse(version.Groups[1].Value) >= 14);
    }

    [Fact]
    public void La_route_de_la_fiche_d_une_officine_est_celle_du_QR_des_tickets_et_des_affiches()
    {
        // Le QR de l'affiche et du ticket encode <adresse>/#/officine/<identifiant public> : même route que l'application
        var js = File.ReadAllText(Path.Combine(ApplicationWeb.Racine(), "js", "app.js"));
        Assert.Contains("`#/officine/${", js);
        Assert.Contains(@"/^\/officine\/[a-z2-7]{12}$/.test(chemin)", js);   // identifiant public de 12 caractères a-z, 2-7
    }

    [Fact]
    public async Task Le_QR_ouvre_la_fiche_avec_l_invitation_a_installer_Qarib_dans_les_trois_langues()
    {
        // Décision du titulaire du 2026-12-09 : le QR de l'affiche et du ticket sert à faire installer Qarib
        var racine = ApplicationWeb.Racine();
        var js = File.ReadAllText(Path.Combine(racine, "js", "app.js"));
        Assert.Contains("await vueFiche(chemin.slice('/officine/'.length), params);", js);
        Assert.Contains("const parQr = params.get('via') === 'qr';", js);
        Assert.Contains("if (parQr) ecrire(CLES.officine, id);", js);                          // « Ma pharmacie »
        Assert.Contains("parQr ? bandeauInstallation() : null,", js);
        Assert.Contains("if (estInstallee() || lire(CLES.plusTard)) return null;", js);        // déjà installée ou « Plus tard » : rien
        Assert.Contains("t(estApple() ? 'installer.apple' : 'installer.navigateur')", js);    // iPhone : consigne « Partager »
        Assert.Contains("surInvitation?.();", js);                                              // invitation du navigateur arrivée après l'affichage
        Assert.Contains("history.replaceState(null, '', `#/officine/${maPharmacie}`);", js);   // première ouverture de l'application installée
        Assert.Contains("'data-champ': 'ma_pharmacie'", js);
        foreach (var l in new[] { "fr", "ar", "en" })
        {
            var d = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(Path.Combine(racine, "i18n", l + ".json")))!;
            foreach (var cle in new[] { "installer.titre", "installer.texte", "installer.bouton", "installer.apple", "installer.navigateur", "installer.plus_tard",
                         "accueil.ma_pharmacie", "accueil.ma_pharmacie_aide" })
                Assert.False(string.IsNullOrWhiteSpace(d.GetValueOrDefault(cle)), $"{l} : {cle}");
        }
        Assert.Contains(".bandeau-installer {", File.ReadAllText(Path.Combine(racine, "css", "qarib.css")));
    }

    [Fact]
    public async Task Mentions_et_confidentialite_affichent_les_valeurs_du_service_et_A_COMPLETER_quand_vide_en_trois_langues()
    {
        var racine = ApplicationWeb.Racine();
        var js = File.ReadAllText(Path.Combine(racine, "js", "app.js"));
        Assert.Contains("get('/mentions'", js);                                   // lecture de GET /api/v1/mentions
        Assert.Contains("t('acompleter')", js);                                   // valeur vide : « À COMPLÉTER »
        Assert.Contains("m.journalProxyJours", js);                               // durée du journal du proxy reçue du service
        Assert.Contains("m.droits.adresse", js);
        Assert.DoesNotContain("textContent = m.", js);                            // jamais de HTML : valeurs posées par le DOM (h)
        var attendu = new Dictionary<string, string> { ["fr"] = "À COMPLÉTER", ["ar"] = "يجب استكماله", ["en"] = "TO BE COMPLETED" };
        foreach (var (l, texte) in attendu)
        {
            var d = JsonSerializer.Deserialize<Dictionary<string, string>>(await File.ReadAllTextAsync(Path.Combine(racine, "i18n", l + ".json")))!;
            Assert.Equal(texte, d["acompleter"]);
            Assert.False(d.ContainsKey("mentions.editeur") || d.ContainsKey("mentions.hebergeur") || d.ContainsKey("confidentialite.droits"));   // plus de « [À COMPLÉTER : …] » en dur
            Assert.DoesNotContain(d.Values, v => v.Contains("COMPLÉTER :", StringComparison.Ordinal) || v.Contains("COMPLETED:", StringComparison.Ordinal) || v.Contains("يجب استكماله:", StringComparison.Ordinal));
            Assert.Contains("{duree}", d["confidentialite.serveur"]);
            Assert.DoesNotContain("30", d["confidentialite.serveur"]);            // la durée n'est plus écrite en dur
            foreach (var cle in new[] { "mentions.l.raison", "mentions.l.forme", "mentions.l.adresse", "mentions.l.rc", "mentions.l.nif", "mentions.l.directeur", "mentions.l.tel",
                         "mentions.l.courriel", "mentions.l.nom", "mentions.l.postal", "mentions.l.mel", "mentions.indisponible", "duree.jours" })
                Assert.True(d.ContainsKey(cle), l + " : " + cle);
        }
        Assert.Contains(".a-completer", File.ReadAllText(Path.Combine(racine, "css", "qarib.css")));
    }
}
