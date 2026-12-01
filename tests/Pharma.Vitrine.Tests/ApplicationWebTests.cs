using System.Net;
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
}
