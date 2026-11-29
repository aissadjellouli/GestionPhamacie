using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Configuration;
using Pharma.Api.Securite;
using Pharma.Application.SecondServeur;
using Pharma.Infrastructure.Securite;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Décision du titulaire du 2026-11-29 : la signature entre les deux serveurs a son propre secret « InterServeurs:Cle », distinct de la clé des
/// jetons « Jwt:Cle » ; tant qu'il est absent, la dérivation d'avant reste en service avec un avertissement sans valeur.
/// </summary>
public class CleInterServeursDedieeTests : IDisposable
{
    private static readonly string Jwt = new('j', 72);
    private static readonly string Inter = "inter-" + new string('i', 70);
    private static readonly string AutreInter = "autre-" + new string('a', 70);
    private static readonly DateTimeOffset T0 = new(2026, 11, 29, 10, 0, 0, TimeSpan.Zero);
    private readonly string dossier = Path.Combine(Path.GetTempPath(), "pharma-inter-" + Guid.NewGuid().ToString("N")[..8]);

    public CleInterServeursDedieeTests() => Directory.CreateDirectory(dossier);

    public void Dispose()
    {
        try { Directory.Delete(dossier, true); }
        catch (IOException) { /* dossier temporaire : sans conséquence */ }
    }

    private sealed class Horloge(DateTimeOffset debut) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => debut;
    }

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

    private static IConfiguration Config(params (string, string?)[] valeurs) =>
        new ConfigurationBuilder().AddInMemoryCollection(valeurs.ToDictionary(v => v.Item1, v => v.Item2)).Build();

    private static EnTetesRecus Recus(EnTetesSignes s) => new(s.Serveur, s.Horodatage, s.Nonce, s.Signature);

    // ---- Signature ----

    [Fact]
    public void Avec_la_cle_dediee_les_serveurs_se_font_confiance_meme_si_leurs_cles_des_jetons_different()
    {
        var h = new Horloge(T0);
        var a = new SignatureInterServeurs(Jwt, "SERVEUR1", 60, h, Inter);
        var b = new SignatureInterServeurs("une-AUTRE-cle-des-jetons-" + new string('z', 60), "SERVEUR2", 60, h, Inter);
        var s = a.SignerRequete("GET", "/api/inter-serveurs/etat", []);
        Assert.Null(b.VerifierRequete("GET", "/api/inter-serveurs/etat", Recus(s), []));
        Assert.True(a.CleDediee);
        // L'empreinte de la clé des jetons, elle, reste celle de Jwt:Cle (la comparaison des clés de jetons entre serveurs ne change pas)
        Assert.NotEqual(a.EmpreinteJeton, b.EmpreinteJeton);
        Assert.Equal(CleInterServeurs.Empreinte(Jwt), a.EmpreinteJeton);
    }

    [Fact]
    public void Avec_la_cle_dediee_la_meme_cle_des_jetons_ne_suffit_plus_a_signer()
    {
        var h = new Horloge(T0);
        var a = new SignatureInterServeurs(Jwt, "SERVEUR1", 60, h, Inter);
        var b = new SignatureInterServeurs(Jwt, "SERVEUR2", 60, h, AutreInter);
        var c = new SignatureInterServeurs(Jwt, "SERVEUR2", 60, h);   // transition : dérivée de Jwt:Cle
        var s = a.SignerRequete("GET", "/api/inter-serveurs/etat", []);
        Assert.Equal(RefusSignature.SignatureFausse, b.VerifierRequete("GET", "/api/inter-serveurs/etat", Recus(s), []));
        Assert.Equal(RefusSignature.SignatureFausse, c.VerifierRequete("GET", "/api/inter-serveurs/etat", Recus(s), []));
    }

    [Fact]
    public void Sans_cle_dediee_la_derivation_de_la_cle_des_jetons_reste_en_service()
    {
        var h = new Horloge(T0);
        var a = new SignatureInterServeurs(Jwt, "SERVEUR1", 60, h);
        var b = new SignatureInterServeurs(Jwt, "SERVEUR2", 60, h, "   ");
        var s = a.SignerRequete("GET", "/api/inter-serveurs/etat", []);
        Assert.Null(b.VerifierRequete("GET", "/api/inter-serveurs/etat", Recus(s), []));
        Assert.False(a.CleDediee);
        Assert.False(b.CleDediee);
    }

    // ---- Configuration et avertissement ----

    [Fact]
    public void La_cle_dediee_doit_etre_longue_distincte_de_la_cle_des_jetons_et_pas_un_exemple()
    {
        Assert.Equal(Inter, ReglagesInterServeurs.CleDediee(Config(("InterServeurs:Cle", Inter), ("Jwt:Cle", Jwt))));
        Assert.Null(ReglagesInterServeurs.CleDediee(Config(("Jwt:Cle", Jwt))));
        Assert.Null(ReglagesInterServeurs.CleDediee(Config(("InterServeurs:Cle", "courte"), ("Jwt:Cle", Jwt))));
        Assert.Null(ReglagesInterServeurs.CleDediee(Config(("InterServeurs:Cle", Jwt), ("Jwt:Cle", Jwt))));
        Assert.Null(ReglagesInterServeurs.CleDediee(Config(("InterServeurs:Cle", "A-REMPLACER-" + new string('x', 70)), ("Jwt:Cle", Jwt))));
        Assert.NotNull(ReglagesInterServeurs.MessageCleDediee(Config(("InterServeurs:Cle", Jwt), ("Jwt:Cle", Jwt))));
        Assert.Null(ReglagesInterServeurs.MessageCleDediee(Config(("Jwt:Cle", Jwt))));
    }

    [Fact]
    public void Avertissement_au_demarrage_seulement_avec_deux_serveurs_et_sans_cle_dediee_valable_et_jamais_avec_une_valeur()
    {
        var deux = ("SecondServeur:AutreServeur", "SERVEUR2");
        var sans = ReglagesInterServeurs.AvertissementCleDediee(Config(deux, ("Jwt:Cle", Jwt)));
        Assert.NotNull(sans);
        Assert.Contains("InterServeurs:Cle absente", sans);
        Assert.DoesNotContain(Jwt, sans);
        var refusee = ReglagesInterServeurs.AvertissementCleDediee(Config(deux, ("Jwt:Cle", Jwt), ("InterServeurs:Cle", Jwt)));
        Assert.NotNull(refusee);
        Assert.Contains("refusée", refusee);
        Assert.DoesNotContain(Jwt, refusee);
        Assert.Null(ReglagesInterServeurs.AvertissementCleDediee(Config(deux, ("Jwt:Cle", Jwt), ("InterServeurs:Cle", Inter))));
        Assert.Null(ReglagesInterServeurs.AvertissementCleDediee(Config(("Jwt:Cle", Jwt))));   // un seul serveur : rien à signaler
        // Branché au démarrage, et la signature reçoit la clé dédiée
        var programme = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "Program.cs"));
        Assert.Contains("AvertissementCleDediee(builder.Configuration)", programme);
        Assert.Contains("cleInterServeurs: Pharma.Api.Securite.ReglagesInterServeurs.CleDediee(builder.Configuration)", programme);
    }

    // ---- Fichier protégé et commande --definir-secret ----

    [Fact]
    public void La_cle_se_range_dans_le_fichier_protege_et_se_definit_par_l_entree_standard()
    {
        var f = Fichier();
        Assert.Equal("InterServeurs__Cle", SecretsServeurFichier.Variables[SecretsServeurFichier.CleEntreServeurs]);
        Assert.Equal(SecretsServeurFichier.CleEntreServeurs, SecretsServeurFichier.Reconnaitre("InterServeurs__Cle"));
        Assert.Equal(0, ConsoleSecrets.Executer([ConsoleSecrets.ArgumentDefinir, "Jwt:Cle"], f, new StringReader(Jwt), new StringWriter(), new StringWriter()));
        var sortie = new StringWriter();
        Assert.Equal(0, ConsoleSecrets.Executer([ConsoleSecrets.ArgumentDefinir, "InterServeurs:Cle"], f, new StringReader(Inter + "\n"), sortie, new StringWriter()));
        Assert.DoesNotContain(Inter, sortie.ToString());
        Assert.Equal(Inter, f.Lire()[SecretsServeurFichier.CleEntreServeurs]);
        Assert.DoesNotContain(Inter, Encoding.UTF8.GetString(File.ReadAllBytes(f.Emplacement)));
        // Les autres secrets sont gardés
        Assert.Equal(Jwt, f.Lire()[SecretsServeurFichier.CleJwt]);
    }

    [Fact]
    public void La_definition_refuse_une_cle_courte_ou_identique_a_la_cle_des_jetons()
    {
        var f = Fichier();
        Assert.Equal(0, ConsoleSecrets.Executer([ConsoleSecrets.ArgumentDefinir, "Jwt:Cle"], f, new StringReader(Jwt), new StringWriter(), new StringWriter()));
        var erreurs = new StringWriter();
        Assert.Equal(1, ConsoleSecrets.Executer([ConsoleSecrets.ArgumentDefinir, "InterServeurs:Cle"], f, new StringReader("trop-courte"), new StringWriter(), erreurs));
        Assert.Contains("64 caractères", erreurs.ToString());
        erreurs = new StringWriter();
        Assert.Equal(1, ConsoleSecrets.Executer([ConsoleSecrets.ArgumentDefinir, "InterServeurs:Cle"], f, new StringReader(Jwt), new StringWriter(), erreurs));
        Assert.Contains("différente de la clé des jetons", erreurs.ToString());
        Assert.DoesNotContain(Jwt, erreurs.ToString());
        Assert.False(f.Lire().ContainsKey(SecretsServeurFichier.CleEntreServeurs));
    }

    [Fact]
    public void La_verification_signale_la_transition_sans_echouer_puis_la_cle_presente_sans_la_montrer()
    {
        var f = Fichier();
        f.Enregistrer(new Dictionary<string, string>
        {
            [SecretsServeurFichier.CleJwt] = Jwt,
            [SecretsServeurFichier.ChaineConnexion] = "Host=localhost;Port=5432;Database=pharmacie_essai;Username=pharma_app;Password=MotDePasseSecret1"
        });
        var sortie = new StringWriter();
        Assert.Equal(0, ConsoleSecrets.Executer([ConsoleSecrets.ArgumentVerifier], f, TextReader.Null, sortie, new StringWriter()));
        Assert.Contains("InterServeurs:Cle : absente (transition", sortie.ToString());

        f.Enregistrer(new Dictionary<string, string> { [SecretsServeurFichier.CleEntreServeurs] = Inter });
        sortie = new StringWriter();
        Assert.Equal(0, ConsoleSecrets.Executer([ConsoleSecrets.ArgumentVerifier], f, TextReader.Null, sortie, new StringWriter()));
        Assert.Contains($"InterServeurs:Cle : présente ({Inter.Length} caractères), empreinte {CleInterServeurs.Empreinte(Inter)}", sortie.ToString());
        Assert.DoesNotContain(Inter, sortie.ToString().Replace(CleInterServeurs.Empreinte(Inter), ""));

        // Une clé identique à Jwt:Cle posée par un autre moyen fait échouer la vérification
        f.Enregistrer(new Dictionary<string, string> { [SecretsServeurFichier.CleEntreServeurs] = Jwt });
        var erreurs = new StringWriter();
        Assert.Equal(1, ConsoleSecrets.Executer([ConsoleSecrets.ArgumentVerifier], f, TextReader.Null, new StringWriter(), erreurs));
        Assert.Contains("InterServeurs:Cle", erreurs.ToString());
    }

    // ---- Scripts et procédures ----

    private static string Fichier(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    [Fact]
    public void Les_scripts_des_deux_serveurs_posent_la_meme_cle_par_le_fichier_protege_sans_variable_machine()
    {
        // La logique est dans l'outil (Pharma.Outils) : le script livré n'en garde que l'aide et les paramètres
        var script = Fichier("scripts", "second-serveur", "initialiser-second-serveur.ps1");
        Assert.Contains("[string]$EmpreinteCleInterServeursPrincipal", script);
        var initialiser = Fichier("src", "Pharma.Outils", "InitialiserSecondServeur.cs");
        Assert.Contains("\"EmpreinteCleInterServeursPrincipal\"", initialiser);
        Assert.Contains("LireCleInterServeursControlee", initialiser);
        Assert.Contains("\"InterServeurs:Cle\"", initialiser);
        Assert.Contains("DefinirSecretAsync(", initialiser);
        var commun = Fichier("src", "Pharma.Outils", "SecondServeurCommun.cs");
        Assert.Contains("Entree = valeur + Environment.NewLine", commun);   // entrée standard : ni argument, ni variable d'environnement
        Assert.DoesNotContain("SetEnvironmentVariable", initialiser + commun);
        Assert.DoesNotContain("PoserVariableMachine", initialiser + commun);
        Assert.Contains("public static string LireCleInterServeursControlee", commun);
        Assert.Contains("DIFFÉRENTE de la clé des jetons", commun);
        var migrer = Fichier("src", "Pharma.Outils", "CommandesSysteme.cs");
        Assert.Contains("[\"Jwt__Cle\", \"InterServeurs__Cle\", \"ConnectionStrings__Pharmacie\"]", migrer);
        var verifier = Fichier("src", "Pharma.Outils", "VerifierSecondServeur.cs");
        Assert.Contains("EmpreinteCleInterServeursPrincipal", verifier);
    }

    [Fact]
    public void Le_compte_virtuel_lit_seulement_le_fichier_de_la_cle_de_l_offre_et_le_perd_avec_Annuler()
    {
        var script = Fichier("src", "Pharma.Outils", "PasserApiCompteService.cs");
        var nom = Fichier("src", "Pharma.Infrastructure", "Offre", "CleServeur.cs");
        Assert.Contains("public const string Nom = \"PharmaOfficine-Serveur\"", nom);
        Assert.Contains("a.Texte(\"NomCleOffre\", \"PharmaOfficine-Serveur\")", script);
        Assert.Contains("\"/grant\", $\"{compte}:(R)\"", script);                 // lecture seule
        Assert.DoesNotContain("{compte}:(M)", script.Replace("(OI)(CI)M", ""));
        Assert.Contains("\"/remove:g\", compte", script);                        // retiré par -Annuler
        var annuler = script[script.IndexOf("if (annuler)", StringComparison.Ordinal)..];
        annuler = annuler[..annuler.IndexOf("== Compte du service", StringComparison.Ordinal)];
        Assert.Contains("RetirerLectureCleOffreAsync", annuler);
        Assert.Contains("DonnerLectureCleOffreAsync", script[script.IndexOf("droits des journaux", StringComparison.Ordinal)..]);
        // Le fichier est retrouvé par le nom de la clé dans les dossiers de clés de machine, jamais par un nom de fichier supposé
        Assert.Contains("\"Crypto\", \"Keys\"", script);
        Assert.Contains("\"Crypto\", \"PCPKSP\"", script);
    }

    [Fact]
    public void Une_variable_d_environnement_InterServeurs_Cle_est_signalee_et_la_cle_du_fichier_est_lue_sans_variable()
    {
        var f = Fichier();
        f.Enregistrer(new Dictionary<string, string> { [SecretsServeurFichier.CleEntreServeurs] = Inter });
        var config = new ConfigurationBuilder();
        Assert.Empty(SecretsServeur.Appliquer(config, f, _ => null));
        Assert.Equal(Inter, config.Build()["InterServeurs:Cle"]);
        var avertissements = SecretsServeur.Appliquer(new ConfigurationBuilder(), f, nom => nom == "InterServeurs__Cle" ? "valeur-de-la-variable" : null);
        var a = Assert.Single(avertissements);
        Assert.Contains("InterServeurs__Cle", a);
        Assert.DoesNotContain("valeur-de-la-variable", a);
    }
}
