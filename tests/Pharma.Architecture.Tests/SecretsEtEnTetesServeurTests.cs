using System.Security.AccessControl;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Principal;
using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Pharma.Api.Securite;
using Pharma.Application.Postes;
using Pharma.Infrastructure.Securite;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Revue de sécurité du 2026-11-29 : secrets du serveur (fichier protégé au lieu des variables machine), en-têtes de sécurité de l'API locale,
/// détail du healthcheck, jeton sans poste (durée réduite et révocation à la déconnexion), script d'installation d'essai.
/// </summary>
public class SecretsEtEnTetesServeurTests : IDisposable
{
    private readonly string dossier = Path.Combine(Path.GetTempPath(), "pharma-secrets-" + Guid.NewGuid().ToString("N")[..8]);
    private static readonly string Cle = new('k', 72);
    private const string Chaine = "Host=localhost;Port=5432;Database=pharmacie_essai;Username=pharma_app;Password=MotDePasseSecret1";

    public SecretsEtEnTetesServeurTests() => Directory.CreateDirectory(dossier);

    public void Dispose()
    {
        try { Directory.Delete(dossier, true); }
        catch (IOException) { /* dossier temporaire : sans conséquence */ }
    }

    /// <summary>Protection d'essai : masque les octets (XOR) et lie l'usage (une donnée copiée d'un autre usage ou d'un autre PC est illisible).</summary>
    private sealed class ProtectionEssai : IProtectionDonnees
    {
        public string Description => "essai";
        public byte[] Proteger(byte[] clair, string usage) => [.. Encoding.UTF8.GetBytes(usage).Concat(clair.Select(b => (byte)(b ^ 0x5A)))];
        public byte[] Deproteger(byte[] protege, string usage)
        {
            var entete = Encoding.UTF8.GetBytes(usage);
            if (protege.Length < entete.Length || !protege.AsSpan(0, entete.Length).SequenceEqual(entete)) throw new CryptographicException("usage différent");
            return [.. protege.Skip(entete.Length).Select(b => (byte)(b ^ 0x5A))];
        }
    }

    private SecretsServeurFichier Fichier() => new(Path.Combine(dossier, SecretsServeurFichier.NomFichier), new ProtectionEssai());

    private static string[] Args(params string[] a) => a;

    // ---- E1 : secrets dans un fichier protégé -------------------------------------------------------------------

    [Fact]
    public void Le_fichier_est_protege_et_ne_contient_aucun_secret_en_clair()
    {
        var f = Fichier();
        f.Enregistrer(new Dictionary<string, string> { [SecretsServeurFichier.CleJwt] = Cle, [SecretsServeurFichier.ChaineConnexion] = Chaine });
        var brut = Encoding.UTF8.GetString(File.ReadAllBytes(f.Emplacement));
        Assert.DoesNotContain("MotDePasseSecret1", brut);
        Assert.DoesNotContain(Cle, brut);
        Assert.Equal(Cle, f.Lire()[SecretsServeurFichier.CleJwt]);
        Assert.Equal(Chaine, f.Lire()[SecretsServeurFichier.ChaineConnexion]);
        Assert.False(File.Exists(f.Emplacement + ".partiel"));
    }

    [Fact]
    public void Un_enregistrement_garde_les_autres_secrets()
    {
        var f = Fichier();
        f.Enregistrer(new Dictionary<string, string> { [SecretsServeurFichier.CleJwt] = Cle });
        f.Enregistrer(new Dictionary<string, string> { [SecretsServeurFichier.ChaineConnexion] = Chaine });
        Assert.Equal(2, f.Lire().Count);
        Assert.Throws<ArgumentException>(() => f.Enregistrer(new Dictionary<string, string> { ["Autre:Secret"] = "x" }));
    }

    [Fact]
    public void Les_droits_du_fichier_sont_limites()
    {
        var f = Fichier();
        f.Enregistrer(new Dictionary<string, string> { [SecretsServeurFichier.CleJwt] = Cle });
        if (OperatingSystem.IsWindows()) VerifierDroitsWindows(f.Emplacement);
        else Assert.Equal(UnixFileMode.UserRead | UnixFileMode.UserWrite, File.GetUnixFileMode(f.Emplacement));
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static void VerifierDroitsWindows(string fichier)
    {
        var droits = new FileInfo(fichier).GetAccessControl();
        var sids = droits.GetAccessRules(true, true, typeof(SecurityIdentifier)).Cast<FileSystemAccessRule>().Select(r => r.IdentityReference.Value).ToList();
        Assert.Contains("S-1-5-18", sids);           // système
        Assert.Contains("S-1-5-32-544", sids);       // administrateurs
        Assert.DoesNotContain("S-1-5-32-545", sids); // utilisateurs
        Assert.DoesNotContain("S-1-1-0", sids);      // tout le monde
        Assert.DoesNotContain("S-1-5-11", sids);     // utilisateurs authentifiés
        Assert.True(droits.AreAccessRulesProtected, "héritage coupé");
    }

    [Fact]
    public void Au_demarrage_le_fichier_alimente_la_configuration_sans_avertissement()
    {
        var f = Fichier();
        f.Enregistrer(new Dictionary<string, string> { [SecretsServeurFichier.CleJwt] = Cle, [SecretsServeurFichier.ChaineConnexion] = Chaine });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Cle"] = "A-REMPLACER-valeur-d-exemple" });
        var avertissements = SecretsServeur.Appliquer(config, f, _ => null);
        Assert.Empty(avertissements);
        var lue = config.Build();
        Assert.Equal(Cle, lue["Jwt:Cle"]);
        Assert.Equal(Chaine, lue.GetConnectionString("Pharmacie"));
    }

    [Fact]
    public void La_variable_d_environnement_reste_lue_avec_un_avertissement_sans_secret()
    {
        var f = Fichier();
        f.Enregistrer(new Dictionary<string, string> { [SecretsServeurFichier.CleJwt] = Cle });
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?> { ["Jwt:Cle"] = "valeur-de-la-variable" });
        var avertissements = SecretsServeur.Appliquer(config, f, nom => nom == "Jwt__Cle" ? "valeur-de-la-variable" : null);
        var a = Assert.Single(avertissements);
        Assert.Contains("Jwt__Cle", a);
        Assert.Contains("--migrer-secrets", a);
        Assert.DoesNotContain("valeur-de-la-variable", a);
        Assert.DoesNotContain(Cle, a);
        Assert.Equal("valeur-de-la-variable", config.Build()["Jwt:Cle"]);   // la variable l'emporte (compatibilité)
    }

    [Fact]
    public void Fichier_illisible_ou_absent_ne_fait_pas_tomber_le_demarrage()
    {
        var f = Fichier();
        Assert.Empty(SecretsServeur.Appliquer(new ConfigurationBuilder(), f, _ => null));   // absent : rien à signaler (poste de développement)
        File.WriteAllBytes(f.Emplacement, [1, 2, 3]);
        var a = Assert.Single(SecretsServeur.Appliquer(new ConfigurationBuilder(), f, _ => null));
        Assert.Contains("illisibles", a);
    }

    [Fact]
    public void Migration_copie_les_variables_dans_le_fichier_sans_rien_afficher_de_secret()
    {
        var f = Fichier();
        var sortie = new StringWriter();
        var erreurs = new StringWriter();
        var variables = new Dictionary<string, string> { ["Jwt__Cle"] = Cle, ["ConnectionStrings__Pharmacie"] = Chaine };
        var code = ConsoleSecrets.Executer(Args(ConsoleSecrets.ArgumentMigrer), f, TextReader.Null, sortie, erreurs,
            n => variables.GetValueOrDefault(n), _ => null);
        Assert.Equal(0, code);
        Assert.Equal(2, f.Lire().Count);
        Assert.DoesNotContain("MotDePasseSecret1", sortie + erreurs.ToString());
        Assert.DoesNotContain(Cle, sortie + erreurs.ToString());
    }

    [Fact]
    public void Migration_lit_aussi_les_variables_machine_et_refuse_une_cle_trop_courte()
    {
        var f = Fichier();
        var machine = new Dictionary<string, string> { ["Jwt__Cle"] = Cle };
        Assert.Equal(0, ConsoleSecrets.Executer(Args(ConsoleSecrets.ArgumentMigrer), f, TextReader.Null, new StringWriter(), new StringWriter(), _ => null, n => machine.GetValueOrDefault(n)));
        Assert.Equal(Cle, f.Lire()[SecretsServeurFichier.CleJwt]);

        var autre = Fichier2();
        var erreurs = new StringWriter();
        Assert.Equal(1, ConsoleSecrets.Executer(Args(ConsoleSecrets.ArgumentMigrer), autre, TextReader.Null, new StringWriter(), erreurs, n => n == "Jwt__Cle" ? "trop-courte" : null, _ => null));
        Assert.Contains("64", erreurs.ToString());
        Assert.False(File.Exists(autre.Emplacement));
        Assert.Equal(1, ConsoleSecrets.Executer(Args(ConsoleSecrets.ArgumentMigrer), autre, TextReader.Null, new StringWriter(), new StringWriter(), _ => null, _ => null));
    }

    private SecretsServeurFichier Fichier2() => new(Path.Combine(dossier, "autre", SecretsServeurFichier.NomFichier), new ProtectionEssai());

    [Fact]
    public void Definition_d_un_secret_par_l_entree_standard_et_verification_sans_valeur()
    {
        var f = Fichier();
        Assert.Equal(0, ConsoleSecrets.Executer(Args(ConsoleSecrets.ArgumentDefinir, "Jwt__Cle"), f, new StringReader(Cle + "\n"), new StringWriter(), new StringWriter()));
        Assert.Equal(0, ConsoleSecrets.Executer(Args(ConsoleSecrets.ArgumentDefinir, "ConnectionStrings:Pharmacie"), f, new StringReader(Chaine), new StringWriter(), new StringWriter()));
        var sortie = new StringWriter();
        Assert.Equal(0, ConsoleSecrets.Executer(Args(ConsoleSecrets.ArgumentVerifier), f, TextReader.Null, sortie, new StringWriter()));
        var texte = sortie.ToString();
        Assert.Contains("72 caractères", texte);
        Assert.Contains("base pharmacie_essai", texte);
        Assert.DoesNotContain("MotDePasseSecret1", texte);
        Assert.DoesNotContain(Cle, texte);
    }

    [Fact]
    public void Definition_refuse_un_secret_inconnu_une_valeur_absente_et_une_chaine_illisible()
    {
        var f = Fichier();
        Assert.Equal(1, ConsoleSecrets.Executer(Args(ConsoleSecrets.ArgumentDefinir, "Autre"), f, new StringReader("x"), new StringWriter(), new StringWriter()));
        Assert.Equal(1, ConsoleSecrets.Executer(Args(ConsoleSecrets.ArgumentDefinir, "Jwt:Cle"), f, TextReader.Null, new StringWriter(), new StringWriter()));
        Assert.Equal(1, ConsoleSecrets.Executer(Args(ConsoleSecrets.ArgumentDefinir, "ConnectionStrings:Pharmacie"), f, new StringReader("pas une chaine"), new StringWriter(), new StringWriter()));
        Assert.False(File.Exists(f.Emplacement));
    }

    [Fact]
    public void Verification_signale_un_secret_manquant()
    {
        var f = Fichier();
        f.Enregistrer(new Dictionary<string, string> { [SecretsServeurFichier.CleJwt] = Cle });
        var erreurs = new StringWriter();
        Assert.Equal(1, ConsoleSecrets.Executer(Args(ConsoleSecrets.ArgumentVerifier), f, TextReader.Null, new StringWriter(), erreurs));
        Assert.Contains("ConnectionStrings:Pharmacie", erreurs.ToString());
    }

    [Fact]
    public void Le_programme_lit_les_secrets_avant_la_verification_de_la_cle_et_garde_les_commandes_hors_demarrage()
    {
        var programme = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "Program.cs"));
        var secrets = programme.IndexOf("SecretsServeur.Appliquer(", StringComparison.Ordinal);
        Assert.True(secrets > 0);
        Assert.True(secrets < programme.IndexOf("JetonService.VerifierCle(", StringComparison.Ordinal), "fichier lu avant le contrôle de la clé");
        Assert.True(programme.IndexOf("ConsoleSecrets.Concerne(args)", StringComparison.Ordinal) < secrets, "commandes de gestion avant la lecture");
    }

    // ---- F1 / F9 : en-têtes de sécurité et healthcheck -----------------------------------------------------------

    [Fact]
    public void En_tetes_de_securite_sur_la_page_mobile_et_sur_l_api()
    {
        var ctx = new DefaultHttpContext();
        EnTetesSecurite.Poser(ctx.Response, "/mobile/");
        var h = ctx.Response.Headers;
        Assert.Equal("nosniff", h.XContentTypeOptions);
        Assert.Equal("no-referrer", h["Referrer-Policy"]);
        Assert.Contains("default-src 'self'", h.ContentSecurityPolicy.ToString());
        Assert.Contains("frame-ancestors 'none'", h.ContentSecurityPolicy.ToString());
        Assert.DoesNotContain("unsafe-inline", h.ContentSecurityPolicy.ToString());
        Assert.DoesNotContain("unsafe-eval", h.ContentSecurityPolicy.ToString());

        var api = new DefaultHttpContext();
        EnTetesSecurite.Poser(api.Response, "/api/healthcheck");
        Assert.StartsWith("default-src 'none'", api.Response.Headers.ContentSecurityPolicy.ToString());
        Assert.Contains("frame-ancestors 'none'", api.Response.Headers.ContentSecurityPolicy.ToString());
    }

    [Fact]
    public void La_page_mobile_passe_la_csp_aucun_script_style_ou_gestionnaire_en_ligne()
    {
        var mobile = Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "wwwroot", "mobile");
        var html = File.ReadAllText(Path.Combine(mobile, "index.html"));
        Assert.DoesNotMatch(@"<style", html);
        Assert.DoesNotMatch(@"\sstyle\s*=", html);
        Assert.DoesNotMatch(@"\son[a-z]+\s*=", html);
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(html, @"<script[^>]*>"))
            Assert.Contains("src=", m.Value);
        var js = File.ReadAllText(Path.Combine(mobile, "mobile.js"));
        Assert.DoesNotContain("style:", js);          // setAttribute("style", …) serait bloqué par style-src 'self'
        Assert.DoesNotContain("innerHTML", js);
        Assert.DoesNotContain("eval(", js);
        // ZXing : chargé comme script du même serveur (script-src 'self')
        Assert.Contains("lib/zxing-0.23.0/zxing.min.js", js);
        Assert.DoesNotContain("http://", js.Replace("http://www.w3.org", ""));
    }

    [Fact]
    public void Le_detail_du_healthcheck_est_reserve_a_un_appel_authentifie_a_un_poste_prouve_ou_local()
    {
        DefaultHttpContext Contexte(string ip)
        {
            var c = new DefaultHttpContext();
            c.Connection.RemoteIpAddress = System.Net.IPAddress.Parse(ip);
            return c;
        }

        Assert.False(DetailSante.Autorise(Contexte("192.168.1.50")));   // anonyme venu du réseau : statut et heure seulement
        Assert.True(DetailSante.Autorise(Contexte("127.0.0.1")));       // scripts de bascule et de contrôle, sur le PC serveur
        Assert.True(DetailSante.Autorise(Contexte("::1")));

        var connecte = Contexte("192.168.1.50");
        connecte.User = new ClaimsPrincipal(new ClaimsIdentity([new Claim(ClaimTypes.NameIdentifier, "7")], "Test"));
        Assert.True(DetailSante.Autorise(connecte));

        var poste = Contexte("192.168.1.50");
        poste.Items[PorteeConnexion.ItemPosteProuve] = new PosteProuve(3, "CAISSE-1");
        Assert.True(DetailSante.Autorise(poste));

        // Appel local relayé par l'autre serveur : pas « local »
        var relais = Contexte("127.0.0.1");
        relais.Items[RelaisOrigineMiddleware.ItemViaRelais] = true;
        Assert.False(DetailSante.Autorise(relais));
    }

    [Fact]
    public void La_route_healthcheck_n_expose_le_role_et_le_serveur_retenu_qu_avec_le_detail_autorise()
    {
        var texte = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "Endpoints", "PharmaEndpoints.cs"));
        var debut = texte.IndexOf("\"/api/healthcheck\"", StringComparison.Ordinal);
        var bloc = texte[debut..texte.IndexOf("MapInterServeurs", debut, StringComparison.Ordinal)];
        Assert.Contains("DetailSante.Autorise(ctx)", bloc);
        // Les trois champs de détail sont dans la branche autorisée, avant le « : » de la réponse réduite
        var reduite = bloc.IndexOf(": Results.Ok(new { statut", StringComparison.Ordinal);
        Assert.True(reduite > 0);
        Assert.True(bloc.IndexOf("serveurRetenu", StringComparison.Ordinal) < reduite);
        Assert.True(bloc.IndexOf("role =", StringComparison.Ordinal) < reduite);
        Assert.DoesNotContain("role", bloc[reduite..]);
    }

    // ---- F4 : jeton sans poste ------------------------------------------------------------------------------------

    private static JetonService Jetons(int? sansPoste) => new(Microsoft.Extensions.Options.Options.Create(
        new ReglagesJwt { Cle = new string('k', 64), Emetteur = "pharma", DureeHeures = 12, DureeSansPosteHeures = sansPoste }));

    [Fact]
    public void Le_jeton_sans_poste_a_la_duree_reduite_et_le_jeton_de_poste_garde_la_duree_normale()
    {
        var (_, sans) = Jetons(2).Creer(1, "Mobile");
        var (_, avec) = Jetons(2).Creer(1, "Caisse", poste: "CAISSE-1");
        Assert.InRange(sans - DateTime.UtcNow, TimeSpan.FromHours(1.9), TimeSpan.FromHours(2.1));
        Assert.InRange(avec - DateTime.UtcNow, TimeSpan.FromHours(11.9), TimeSpan.FromHours(12.1));
    }

    [Fact]
    public void Par_defaut_le_jeton_de_la_page_mobile_dure_deux_heures()
    {
        // Décision du titulaire (2026-11-29) : 2 h sans réglage (et non plus 12 h) ; le jeton d'un poste garde 12 h
        Assert.Equal(2, new ReglagesJwt().DureeSansPosteHeures);
        var service = new JetonService(Microsoft.Extensions.Options.Options.Create(new ReglagesJwt { Cle = new string('k', 64), Emetteur = "pharma" }));
        var (_, sans) = service.Creer(1, "Mobile");
        var (_, avec) = service.Creer(1, "Caisse", poste: "CAISSE-1");
        Assert.InRange(sans - DateTime.UtcNow, TimeSpan.FromHours(1.9), TimeSpan.FromHours(2.1));
        Assert.InRange(avec - DateTime.UtcNow, TimeSpan.FromHours(11.9), TimeSpan.FromHours(12.1));
        Assert.Contains("\"DureeSansPosteHeures\": 2", File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "appsettings.json")));
    }

    [Fact]
    public void Sans_reglage_la_duree_du_jeton_sans_poste_reste_celle_d_avant()
    {
        var (_, expire) = Jetons(null).Creer(1, "Mobile");
        Assert.InRange(expire - DateTime.UtcNow, TimeSpan.FromHours(11.9), TimeSpan.FromHours(12.1));
        // Une durée plus longue que la durée normale n'allonge jamais un jeton
        var (_, long_) = Jetons(48).Creer(1, "Mobile");
        Assert.InRange(long_ - DateTime.UtcNow, TimeSpan.FromHours(11.9), TimeSpan.FromHours(12.1));
    }

    [Fact]
    public void Chaque_jeton_porte_un_identifiant_unique_pour_pouvoir_etre_revoque()
    {
        var service = Jetons(null);
        var h = new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler();
        var a = h.ReadJsonWebToken(service.Creer(1, "A").Jeton).Id;
        var b = h.ReadJsonWebToken(service.Creer(1, "A").Jeton).Id;
        Assert.False(string.IsNullOrEmpty(a));
        Assert.NotEqual(a, b);
    }

    private sealed class Temps(DateTimeOffset debut) : TimeProvider
    {
        public DateTimeOffset Maintenant { get; set; } = debut;
        public override DateTimeOffset GetUtcNow() => Maintenant;
    }

    [Fact]
    public async Task Un_jeton_revoque_est_refuse_jusqu_a_son_expiration_puis_oublie()
    {
        var temps = new Temps(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var revocation = new RevocationJetons(null, temps);
        await revocation.RevoquerAsync("abc", temps.Maintenant.UtcDateTime.AddHours(2));
        Assert.True(await revocation.EstRevoqueAsync("abc"));
        Assert.False(await revocation.EstRevoqueAsync("autre"));
        Assert.False(await revocation.EstRevoqueAsync(null));
        temps.Maintenant = temps.Maintenant.AddHours(3);
        Assert.False(await revocation.EstRevoqueAsync("abc"));
        await revocation.RevoquerAsync("def", temps.Maintenant.UtcDateTime.AddHours(1));
        Assert.Equal(1, revocation.Nombre);   // « abc » expiré a été purgé
        await revocation.RevoquerAsync("deja-expire", temps.Maintenant.UtcDateTime.AddHours(-1));
        Assert.False(await revocation.EstRevoqueAsync("deja-expire"));
    }

    /// <summary>Magasin en mémoire qui simule la table jeton_revoque (script local 186), partagée entre deux « serveurs ».</summary>
    private sealed class MagasinEnMemoire(TimeProvider temps) : Pharma.Application.Securite.IJetonsRevoques
    {
        public Dictionary<string, DateTime> Lignes { get; } = new(StringComparer.Ordinal);
        public int Lectures { get; private set; }
        public bool Panne { get; set; }

        public Task RevoquerAsync(string jti, DateTime expireUtc, CancellationToken ct = default)
        {
            if (Panne) throw new InvalidOperationException("base en lecture seule");
            foreach (var cle in Lignes.Where(l => l.Value <= temps.GetUtcNow().UtcDateTime).Select(l => l.Key).ToList()) Lignes.Remove(cle);   // purge des expirés
            Lignes[jti] = Lignes.TryGetValue(jti, out var avant) && avant > expireUtc ? avant : expireUtc;
            return Task.CompletedTask;
        }

        public Task<DateTime?> ExpirationRevoqueAsync(string jti, CancellationToken ct = default)
        {
            Lectures++;
            if (Panne) throw new InvalidOperationException("base illisible");
            return Task.FromResult<DateTime?>(Lignes.TryGetValue(jti, out var fin) && fin > temps.GetUtcNow().UtcDateTime ? fin : null);
        }
    }

    [Fact]
    public async Task La_revocation_survit_au_redemarrage_et_est_vue_par_l_autre_serveur()
    {
        var temps = new Temps(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var table = new MagasinEnMemoire(temps);
        var serveurA = new RevocationJetons(table, temps);
        await serveurA.RevoquerAsync("jeton-a-revoquer", temps.Maintenant.UtcDateTime.AddHours(2));
        Assert.Contains("jeton-a-revoquer", table.Lignes.Keys);
        // Redémarrage : une nouvelle instance (mémoire vide) lit la base ; 2e serveur : même table (réplication)
        var apresRedemarrage = new RevocationJetons(table, temps);
        var serveurB = new RevocationJetons(table, temps);
        Assert.True(await apresRedemarrage.EstRevoqueAsync("jeton-a-revoquer"));
        Assert.True(await serveurB.EstRevoqueAsync("jeton-a-revoquer"));
        Assert.False(await serveurB.EstRevoqueAsync("jeton-valide"));
        // Une fois connu, un jeton révoqué n'est plus relu en base (il ne redevient jamais valable)
        var lectures = table.Lectures;
        Assert.True(await serveurB.EstRevoqueAsync("jeton-a-revoquer"));
        Assert.Equal(lectures, table.Lectures);
        // Fin de validité du jeton : plus révoqué (la ligne est purgée à la révocation suivante)
        temps.Maintenant = temps.Maintenant.AddHours(3);
        Assert.False(await serveurB.EstRevoqueAsync("jeton-a-revoquer"));
        Assert.False(await new RevocationJetons(table, temps).EstRevoqueAsync("jeton-a-revoquer"));
        await serveurA.RevoquerAsync("autre-jeton-1", temps.Maintenant.UtcDateTime.AddHours(1));
        Assert.DoesNotContain("jeton-a-revoquer", table.Lignes.Keys);
        Assert.Single(table.Lignes);
    }

    [Fact]
    public async Task Le_cache_court_limite_les_lectures_et_une_revocation_de_l_autre_serveur_est_vue_en_cinq_secondes()
    {
        var temps = new Temps(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var table = new MagasinEnMemoire(temps);
        var serveurB = new RevocationJetons(table, temps);
        Assert.False(await serveurB.EstRevoqueAsync("jeton-b-valide"));
        Assert.False(await serveurB.EstRevoqueAsync("jeton-b-valide"));
        Assert.Equal(1, table.Lectures);   // « non révoqué » gardé en mémoire quelques secondes
        // L'autre serveur révoque ce jeton : vu après la durée du cache, pas avant
        await new RevocationJetons(table, temps).RevoquerAsync("jeton-b-valide", temps.Maintenant.UtcDateTime.AddHours(1));
        Assert.False(await serveurB.EstRevoqueAsync("jeton-b-valide"));
        temps.Maintenant = temps.Maintenant + RevocationJetons.DureeCacheNegatif + TimeSpan.FromSeconds(1);
        Assert.True(await serveurB.EstRevoqueAsync("jeton-b-valide"));
        Assert.True(RevocationJetons.DureeCacheNegatif <= TimeSpan.FromSeconds(10), "cache court");
        // Une révocation locale est vue tout de suite, sans attendre le cache
        Assert.False(await serveurB.EstRevoqueAsync("jeton-c-valide"));
        await serveurB.RevoquerAsync("jeton-c-valide", temps.Maintenant.UtcDateTime.AddHours(1));
        Assert.True(await serveurB.EstRevoqueAsync("jeton-c-valide"));
    }

    [Fact]
    public async Task Une_base_indisponible_ne_bloque_pas_la_deconnexion_et_la_memoire_protege_ce_serveur()
    {
        var temps = new Temps(new DateTimeOffset(2026, 11, 29, 10, 0, 0, TimeSpan.Zero));
        var table = new MagasinEnMemoire(temps) { Panne = true };
        var revocation = new RevocationJetons(table, temps);
        await revocation.RevoquerAsync("jeton-sans-base", temps.Maintenant.UtcDateTime.AddHours(1));   // aucune exception
        Assert.True(await revocation.EstRevoqueAsync("jeton-sans-base"));
        Assert.False(await revocation.EstRevoqueAsync("autre-jeton-x"));   // lecture en panne : pas d'exception
        // Annulation de la requête : propagée, jamais avalée
        var annule = new CancellationTokenSource();
        await annule.CancelAsync();
        var table2 = new MagasinQuiAnnule();
        await Assert.ThrowsAsync<OperationCanceledException>(() => new RevocationJetons(table2, temps).EstRevoqueAsync("jeton-annule", annule.Token));
    }

    private sealed class MagasinQuiAnnule : Pharma.Application.Securite.IJetonsRevoques
    {
        public Task RevoquerAsync(string jti, DateTime expireUtc, CancellationToken ct = default) { ct.ThrowIfCancellationRequested(); return Task.CompletedTask; }
        public Task<DateTime?> ExpirationRevoqueAsync(string jti, CancellationToken ct = default) { ct.ThrowIfCancellationRequested(); return Task.FromResult<DateTime?>(null); }
    }

    [Fact]
    public void La_revocation_est_en_base_locale_avec_son_script_son_retour_et_l_init()
    {
        var racine = BaseJetableM4.RacineDepot();
        var script = File.ReadAllText(Path.Combine(racine, "database", "migration", "officine", "186_jetons_revoques.sql"));
        Assert.Contains("CREATE TABLE IF NOT EXISTS jeton_revoque", script);
        Assert.DoesNotContain("CREATE UNLOGGED TABLE", script);   // table journalisée : répliquée vers le 2e serveur
        Assert.Contains("ix_jeton_revoque_expire", script);
        Assert.True(File.Exists(Path.Combine(racine, "database", "migration", "officine", "retour", "186_jetons_revoques_retour.sql")));
        Assert.True(File.Exists(Path.Combine(racine, "database", "migration", "officine", "tests", "186_jetons_revoques_tests.sql")));
        Assert.Contains("CREATE TABLE public.jeton_revoque", File.ReadAllText(Path.Combine(racine, "database", "init", "officine", "01_schema.sql")));
        Assert.Contains("'jeton_revoque'", File.ReadAllText(Path.Combine(racine, "database", "init", "officine", "03_seed_referentiel.sql")));
        var sql = File.ReadAllText(Path.Combine(racine, "src", "Pharma.Infrastructure", "Securite", "JetonsRevoquesSql.cs"));
        Assert.Contains("DELETE FROM jeton_revoque WHERE expire_le <= now()", sql);   // purge des expirés
    }

    [Fact]
    public void La_deconnexion_revoque_le_jeton_et_la_page_mobile_l_appelle()
    {
        var racine = BaseJetableM4.RacineDepot();
        var auth = File.ReadAllText(Path.Combine(racine, "src", "Pharma.Api", "Endpoints", "AuthEndpoints.cs"));
        Assert.Contains("\"/api/auth/deconnexion\"", auth);
        Assert.Contains("revocation.RevoquerAsync(", auth);
        Assert.True(JetonsSansPoste.RouteAutorisee("POST", "/api/auth/deconnexion"), "route permise à un jeton sans poste");
        var validation = File.ReadAllText(Path.Combine(racine, "src", "Pharma.Api", "Securite", "ValidationJeton.cs"));
        Assert.Contains("RevocationJetons", validation);
        var js = File.ReadAllText(Path.Combine(racine, "src", "Pharma.Api", "wwwroot", "mobile", "mobile.js"));
        Assert.Contains("/api/auth/deconnexion", js);
    }

    // ---- F2 : installation d'essai ----------------------------------------------------------------------------------

    [Fact]
    public void L_installation_d_essai_ne_passe_aucun_mot_de_passe_en_ligne_de_commande_et_restreint_la_configuration()
    {
        var script = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "scripts", "paquet", "installer.ps1"));
        Assert.DoesNotContain("\"-c\", \"ALTER ROLE", script);
        Assert.DoesNotContain("\"-c\", \"CREATE ROLE", script);
        Assert.Contains("-f -", script);                                  // ordre transmis par l'entrée standard de psql
        Assert.Contains("Restreindre-Fichier $config", script);
        Assert.Contains("/inheritance:r", script);
        Assert.DoesNotContain("\"*S-1-1-0", script);
    }

    [Fact]
    public void Les_procedures_ne_posent_plus_les_secrets_en_variables_machine()
    {
        var racine = BaseJetableM4.RacineDepot();
        foreach (var rel in new[] { "scripts/second-serveur/initialiser-second-serveur.ps1", "docs/mise-en-production.md", "docs/manuel-mep.md" })
        {
            var texte = File.ReadAllText(Path.Combine(racine, rel));
            Assert.DoesNotMatch(@"SetEnvironmentVariable\(""(Jwt__Cle|ConnectionStrings__Pharmacie)"",\s*[^,)]+,\s*""Machine""\)", texte);
        }
        Assert.True(File.Exists(Path.Combine(racine, "scripts", "mep", "migrer-secrets-serveur.ps1")));
        Assert.True(File.Exists(Path.Combine(racine, "scripts", "mep", "passer-api-compte-service.ps1")));
    }
}
