using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Pharma.Api.Securite;
using Pharma.Application.Commun;
using Pharma.Application.Offre;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Code d'activation obligatoire (décision du titulaire du 2026-12-12) : après l'essai, le serveur refuse lui-même toute écriture hors d'une
/// liste fermée (LectureSeuleOffre), consultation et export permis ; la fabrication d'une livraison refuse un programme sans clé de l'éditeur.
/// </summary>
public class CodeOffreObligatoireTests
{
    private sealed class Horloge(DateOnly jour) : IHorloge
    {
        public DateTime MaintenantUtc => jour.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc);
        public DateOnly Aujourdhui => jour;
    }

    /// <summary>Aucun code ; essai commencé il y a <paramref name="joursDepuisInstallation"/> jours.</summary>
    private sealed class Depot(int joursDepuisInstallation) : IActivationsOffreDepot
    {
        public Task<IdentiteOffre> IdentiteAsync(CancellationToken ct = default) => Task.FromResult(new IdentiteOffre(Guid.NewGuid(), "000116001234567"));
        public Task<IReadOnlyList<ActivationEnregistree>> ListerAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ActivationEnregistree>>([]);
        public Task<bool> AjouterAsync(string code, DateTime emiseLeUtc, string source, long? saisiePar, Guid? ordreCentral, CancellationToken ct = default) => Task.FromResult(true);
        public Task<bool> SignalerRefusAsync(long id, string motif, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> RappelNoteAsync(string etape, DateOnly fin, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> NoterRappelAsync(string etape, DateOnly fin, CancellationToken ct = default) => Task.FromResult(false);
        public Task<DateTime?> DerniereDateFiscaleAsync(CancellationToken ct = default) => Task.FromResult<DateTime?>(null);
        public Task<bool> SignalerHorlogeReculeeAsync(DateTime plancherUtc, DateTime serveurUtc, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> SignalerHorlogeAvanceAsync(DateTime plancherUtc, DateTime serveurUtc, CancellationToken ct = default) => Task.FromResult(false);
        public Task<bool> LeverRefusAsync(long id, CancellationToken ct = default) => Task.FromResult(false);
        public Task<DateTime?> DebutEssaiAsync(CancellationToken ct = default) =>
            Task.FromResult<DateTime?>(Jour.AddDays(-joursDepuisInstallation).ToDateTime(new TimeOnly(12, 0), DateTimeKind.Utc));
    }

    private static readonly DateOnly Jour = new(2026, 12, 13);
    private static readonly byte[] CleEditeurEssai = ECDsa.Create(ECCurve.NamedCurves.nistP256).ExportSubjectPublicKeyInfo();

    private static (DefaultHttpContext Ctx, MemoryStream Corps) Requete(string methode, string chemin, int joursDepuisInstallation, bool cleCompilee = true)
    {
        var services = new ServiceCollection();
        services.AddScoped(_ => new OffreCourante(new Depot(joursDepuisInstallation), new Horloge(Jour), cleCompilee ? [CleEditeurEssai] : []));
        var corps = new MemoryStream();
        var ctx = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        ctx.Request.Method = methode;
        ctx.Request.Path = chemin;
        ctx.Response.Body = corps;
        return (ctx, corps);
    }

    private static async Task<(bool Suite, int Statut, string Corps)> Passer(string methode, string chemin, int jours, bool cleCompilee = true)
    {
        var (ctx, corps) = Requete(methode, chemin, jours, cleCompilee);
        var suite = false;
        await LectureSeuleOffre.FiltrerAsync(ctx, _ => { suite = true; return Task.CompletedTask; });
        return (suite, ctx.Response.StatusCode, System.Text.Encoding.UTF8.GetString(corps.ToArray()));
    }

    [Theory]
    [InlineData("POST", "/api/caisse/encaisser")]
    [InlineData("POST", "/api/receptions/12/valider")]
    [InlineData("PUT", "/api/produits/4")]
    [InlineData("DELETE", "/api/attente/3")]
    [InlineData("POST", "/api/stock/sorties")]
    [InlineData("POST", "/api/offres")]          // segment entier : « /api/offre » ne couvre pas « /api/offres »
    public async Task Apres_l_essai_une_ecriture_est_refusee_par_le_serveur(string methode, string chemin)
    {
        var (suite, statut, corps) = await Passer(methode, chemin, 30);
        Assert.False(suite);
        Assert.Equal(403, statut);
        using var doc = JsonDocument.Parse(corps);
        Assert.Equal(LectureSeuleOffre.Code, doc.RootElement.GetProperty("permission").GetString());
        Assert.Contains("lecture seule", doc.RootElement.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("GET", "/api/catalogue/produits")]        // consultation
    [InlineData("GET", "/api/rapports/ventes/export")]     // export
    [InlineData("POST", "/api/auth/connexion")]
    [InlineData("POST", "/api/offre/activation")]         // seule issue : la saisie du code
    [InlineData("POST", "/api/super-admin/restauration")]
    [InlineData("POST", "/api/admin/sauvegardes/lancer")]
    [InlineData("POST", "/api/vigie/rapport")]
    [InlineData("POST", "/mobile/x")]                     // hors /api
    public async Task Apres_l_essai_consultation_export_connexion_et_saisie_du_code_restent_permises(string methode, string chemin) =>
        Assert.True((await Passer(methode, chemin, 45)).Suite);

    [Fact]
    public async Task Pendant_l_essai_ou_sans_cle_de_l_editeur_rien_n_est_refuse()
    {
        Assert.True((await Passer("POST", "/api/caisse/encaisser", 29)).Suite);
        Assert.True((await Passer("POST", "/api/caisse/encaisser", 400, cleCompilee: false)).Suite);
    }

    [Fact]
    public void La_liste_fermee_n_ouvre_ni_la_vente_ni_le_stock_et_le_filtre_est_branche()
    {
        Assert.Equal(["/api/auth", "/api/offre", "/api/super-admin", "/api/admin/sauvegardes", "/api/healthcheck", "/api/vigie", "/api/inter-serveurs"],
            LectureSeuleOffre.Prefixes);
        string[] interdits = ["/api/caisse", "/api/ventes", "/api/stock", "/api/produits", "/api/receptions", "/api/attente", "/api/inventaires",
            "/api/achats", "/api/patients", "/api/chifa", "/api/tresorerie", "/api/psychotropes", "/api/admin/postes"];
        foreach (var p in LectureSeuleOffre.Prefixes)
            Assert.DoesNotContain(interdits, i => p == i || p.StartsWith(i + "/", StringComparison.Ordinal) || i.StartsWith(p + "/", StringComparison.Ordinal));
        // Branché après l'authentification et le contrôle du poste, avant les routes
        var programme = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "Program.cs"));
        var filtre = programme.IndexOf("app.Use(Pharma.Api.Securite.LectureSeuleOffre.FiltrerAsync);", StringComparison.Ordinal);
        Assert.True(filtre > programme.IndexOf("app.UseAuthentication();", StringComparison.Ordinal));
        Assert.True(filtre < programme.IndexOf("app.MapPharmaEndpoints();", StringComparison.Ordinal));
        // Aucun réglage ni variable ne le désactive
        Assert.DoesNotContain("LectureSeuleOffre", File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "appsettings.json")));
    }

    // ---- Vente ouverte avant le passage en lecture seule (Q5, 2026-12-13) ----

    private sealed class ProtectionEssai : IProtectionJetons
    {
        public byte[] Proteger(byte[] clair) => [42, .. clair.Select(b => (byte)(b ^ 42))];
        public byte[] Deproteger(byte[] protege) =>
            protege.Length == 0 || protege[0] != 42 ? throw new CryptographicException("faux") : protege.Skip(1).Select(b => (byte)(b ^ 42)).ToArray();
    }

    private static readonly Guid CleVente = Guid.Parse("aaaaaaaa-1111-2222-3333-444444444444");

    /// <summary>Requête POST authentifiée (employé 5, poste « CAISSE-1 ») avec le corps JSON donné, essai terminé ou non.</summary>
    private static async Task<(bool Suite, int Statut, string Corps, string CorpsRelu)> PasserVente(string chemin, string? corps, int joursDepuisInstallation,
        SuiviLectureSeule? suivi = null, string poste = "CAISSE-1", string employe = "5", DateTime? maintenant = null)
    {
        var horloge = new Horloge(Jour);
        var services = new ServiceCollection();
        services.AddScoped(_ => new OffreCourante(new Depot(joursDepuisInstallation), horloge, [CleEditeurEssai]));
        services.AddScoped(_ => new JetonsVenteOuverte(new ProtectionEssai(), new HorlogeInstant(maintenant ?? Jour.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc))));
        services.AddSingleton(suivi ?? new SuiviLectureSeule());
        services.AddSingleton<IHorloge>(new HorlogeInstant(maintenant ?? Jour.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc)));
        var reponse = new MemoryStream();
        var ctx = new DefaultHttpContext { RequestServices = services.BuildServiceProvider() };
        ctx.Request.Method = "POST";
        ctx.Request.Path = chemin;
        ctx.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(corps ?? ""));
        ctx.Response.Body = reponse;
        ctx.User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
            [new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, employe), new System.Security.Claims.Claim(PorteeConnexion.RevendicationPoste, poste)], "test"));
        var suite = false;
        var corpsRelu = "";
        await LectureSeuleOffre.FiltrerAsync(ctx, async c =>
        {
            suite = true;
            using var lecteur = new StreamReader(c.Request.Body, leaveOpen: true);
            corpsRelu = await lecteur.ReadToEndAsync();
        });
        return (suite, ctx.Response.StatusCode, System.Text.Encoding.UTF8.GetString(reponse.ToArray()), corpsRelu);
    }

    private sealed class HorlogeInstant(DateTime utc) : IHorloge
    {
        public DateTime MaintenantUtc => utc;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(utc);
    }

    private static string Corps(string? jeton, Guid? cle) =>
        JsonSerializer.Serialize(new Dictionary<string, object?> { ["jetonVente"] = jeton, ["cleEncaissement"] = cle, ["lignes"] = Array.Empty<object>() });

    /// <summary>Jeton émis par le serveur à l'instant donné pour l'employé 5 sur « CAISSE-1 ».</summary>
    private static string Jeton(DateTime emisLe, Guid? cle = null, string poste = "CAISSE-1", long employe = 5) =>
        new JetonsVenteOuverte(new ProtectionEssai(), new HorlogeInstant(emisLe)).Emettre(cle ?? CleVente, poste, employe);

    private static readonly DateTime Maintenant = Jour.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc);

    [Theory]
    [InlineData("/api/caisse/calculer")]
    [InlineData("/api/caisse/encaisser")]
    public async Task En_lecture_seule_une_vente_ouverte_avant_le_passage_peut_etre_calculee_et_encaissee_et_le_corps_reste_lisible(string chemin)
    {
        var corps = Corps(Jeton(Maintenant.AddHours(-2)), CleVente);
        var (suite, statut, _, relu) = await PasserVente(chemin, corps, 45);
        Assert.True(suite);
        Assert.Equal(200, statut);
        Assert.Equal(corps, relu);   // le corps est relu intact par la route
    }

    [Theory]
    [InlineData("/api/caisse/calculer")]
    [InlineData("/api/caisse/encaisser")]
    public async Task En_lecture_seule_une_nouvelle_vente_sans_jeton_est_refusee_avec_un_message_clair(string chemin)
    {
        var (suite, statut, corps, _) = await PasserVente(chemin, Corps(null, CleVente), 45);
        Assert.False(suite);
        Assert.Equal(403, statut);
        using var doc = JsonDocument.Parse(corps);
        Assert.Equal(LectureSeuleOffre.Code, doc.RootElement.GetProperty("permission").GetString());
        Assert.Contains("aucune nouvelle vente", doc.RootElement.GetProperty("message").GetString());
    }

    [Fact]
    public async Task En_lecture_seule_un_jeton_faux_expire_ou_emis_apres_le_debut_est_refuse()
    {
        // Faux : fabriqué ou illisible
        Assert.False((await PasserVente("/api/caisse/encaisser", Corps("abcdef", CleVente), 45)).Suite);
        Assert.False((await PasserVente("/api/caisse/encaisser", "pas du json", 45)).Suite);
        // Expiré : plus de 4 heures
        var expire = await PasserVente("/api/caisse/encaisser", Corps(Jeton(Maintenant.AddHours(-4).AddMinutes(-1)), CleVente), 45);
        Assert.False(expire.Suite);
        Assert.Contains("4 heures", JsonDocument.Parse(expire.Corps).RootElement.GetProperty("message").GetString());
        // Émis après le début de la lecture seule constaté par le serveur
        var suivi = new SuiviLectureSeule();
        suivi.Noter(true, Maintenant.AddHours(-1));
        Assert.False((await PasserVente("/api/caisse/encaisser", Corps(Jeton(Maintenant.AddMinutes(-30)), CleVente), 45, suivi)).Suite);
        // Émis avant ce début : accepté
        Assert.True((await PasserVente("/api/caisse/encaisser", Corps(Jeton(Maintenant.AddMinutes(-90)), CleVente), 45, suivi)).Suite);
    }

    [Fact]
    public async Task En_lecture_seule_un_jeton_ne_sert_qu_a_son_poste_son_employe_et_sa_vente()
    {
        var jeton = Jeton(Maintenant.AddHours(-1));
        Assert.True((await PasserVente("/api/caisse/encaisser", Corps(jeton, CleVente), 45)).Suite);
        Assert.False((await PasserVente("/api/caisse/encaisser", Corps(jeton, CleVente), 45, poste: "CAISSE-2")).Suite);
        Assert.False((await PasserVente("/api/caisse/encaisser", Corps(jeton, CleVente), 45, employe: "6")).Suite);
        Assert.False((await PasserVente("/api/caisse/encaisser", Corps(jeton, Guid.NewGuid()), 45)).Suite);   // autre panier
        Assert.False((await PasserVente("/api/caisse/encaisser", Corps(jeton, null), 45)).Suite);
    }

    [Theory]
    [InlineData("POST", "/api/caisse/attente")]               // mise en attente : écriture refusée
    [InlineData("POST", "/api/caisse/attente/12/reprendre")]   // reprise d'une vente en attente : refusée
    [InlineData("POST", "/api/caisse/ouvrir")]
    [InlineData("POST", "/api/caisse/encaisser/autre")]        // chemin exact seulement
    [InlineData("PUT", "/api/caisse/encaisser")]
    public async Task En_lecture_seule_seuls_calculer_et_encaisser_acceptent_le_jeton(string methode, string chemin)
    {
        var (ctx, _) = Requete(methode, chemin, 45);
        ctx.Request.Body = new MemoryStream(System.Text.Encoding.UTF8.GetBytes(Corps(Jeton(Maintenant.AddHours(-1)), CleVente)));
        var suite = false;
        await LectureSeuleOffre.FiltrerAsync(ctx, _ => { suite = true; return Task.CompletedTask; });
        Assert.False(suite);
        Assert.Equal(403, ctx.Response.StatusCode);
    }

    [Fact]
    public async Task Hors_lecture_seule_le_filtre_ne_lit_pas_le_corps_ni_ne_demande_de_jeton()
    {
        var (suite, statut, _, relu) = await PasserVente("/api/caisse/encaisser", "{}", 10);
        Assert.True(suite);
        Assert.Equal(200, statut);
        Assert.Equal("{}", relu);
    }

    [Fact]
    public void Le_calcul_n_emet_un_jeton_qu_hors_lecture_seule_et_les_routes_du_jeton_sont_fermees()
    {
        Assert.Equal(["/api/caisse/calculer", "/api/caisse/encaisser"], LectureSeuleOffre.RoutesVenteOuverte);
        var racine = BaseJetableM4.RacineDepot();
        var caisse = File.ReadAllText(Path.Combine(racine, "src", "Pharma.Api", "Endpoints", "CaisseEndpoints.cs"));
        Assert.Contains("!(await offre.LireAsync(ct)).LectureSeule", caisse);
        Assert.Contains("jetons.Emettre(cleVente, requete.Poste(), user.UtilisateurId())", caisse);
        var poste = File.ReadAllText(Path.Combine(racine, "src", "Pharma.Desktop", "Composants", "Pages", "Caisse.razor"));
        Assert.Contains("JetonVente: JetonDeLaVente,", poste);
        Assert.Contains("private string? JetonDeLaVente => jetonPourCle == cleEncaissement ? jetonVente : null;", poste);
        // Panier gardé (panne, bascule, changement d'utilisateur) : rendu avec son jeton, sinon la vente ouverte ne pourrait plus être terminée
        Assert.Contains("PanierActuel(), repriseAttenteId) { JetonVente = JetonDeLaVente };", poste);
        Assert.Contains("if (p.JetonVente is { Length: > 0 }) (jetonVente, jetonPourCle) = (p.JetonVente, p.Cle);", poste);
    }

    // ---- Fabrication de la livraison ----

    private static string Powershell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    private static (int Code, string Sortie) Controler(string principale, string secours)
    {
        var racine = Path.Combine(Path.GetTempPath(), "pharma_cle_offre_" + Guid.NewGuid().ToString("N"));
        var dossier = Path.Combine(racine, "src", "Pharma.Application", "Offre");
        Directory.CreateDirectory(dossier);
        try
        {
            File.WriteAllText(Path.Combine(dossier, "ActivationOffre.cs"),
                "namespace X;\r\npublic static class CleLivraisonLeurre\r\n{\r\n    public const string PrincipaleBase64 = \"LEURRE\";\r\n}\r\n"
                + "public static class CleEditeur\r\n{\r\n"
                + $"    public const string PrincipaleBase64 = \"{principale}\";\r\n    public const string SecoursBase64 = \"{secours}\";\r\n}}\r\n");
            var appel = Path.Combine(racine, "appel.ps1");
            var proteger = Path.Combine(BaseJetableM4.RacineDepot(), "scripts", "mep", "proteger_livraison.ps1");
            File.WriteAllText(appel, $". '{proteger}'\r\nAssert-CleEditeurOffre '{racine}'\r\nWrite-Output 'cle-presente'\r\n", new System.Text.UTF8Encoding(true));
            var info = new ProcessStartInfo(Powershell, $"-NoProfile -ExecutionPolicy Bypass -File \"{appel}\"")
            {
                RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true,
                StandardOutputEncoding = System.Text.Encoding.UTF8, StandardErrorEncoding = System.Text.Encoding.UTF8,
            };
            info.Environment.Remove("PSModulePath");
            using var p = Process.Start(info)!;
            var erreur = p.StandardError.ReadToEndAsync();
            var sortie = p.StandardOutput.ReadToEnd();
            p.WaitForExit();
            return (p.ExitCode, sortie + erreur.GetAwaiter().GetResult());
        }
        finally { Directory.Delete(racine, true); }
    }

    [Fact]
    public void La_fabrication_refuse_un_programme_sans_cle_de_l_editeur_pour_les_codes_d_offre()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(Powershell)) return;
        var (code, sortie) = Controler("", "");
        Assert.NotEqual(0, code);
        Assert.Contains("CleEditeur", sortie);
        Assert.DoesNotContain("cle-presente", sortie);
        var (codeSecours, sortieSecours) = Controler("", "MFkwEw");
        Assert.True(codeSecours == 0, sortieSecours);
        Assert.Contains("cle-presente", sortieSecours);
        // Appelé dans creer_livraison.ps1, avant toute publication et quelles que soient les options d'essai
        var fabrication = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "scripts", "mep", "creer_livraison.ps1"));
        var appel = fabrication.IndexOf("Assert-CleEditeurOffre $racine", StringComparison.Ordinal);
        Assert.True(appel > 0 && appel < fabrication.IndexOf("if ($SansManifeste)", StringComparison.Ordinal));
    }
}
