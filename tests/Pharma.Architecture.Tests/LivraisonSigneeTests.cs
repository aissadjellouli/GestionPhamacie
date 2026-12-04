using System.Diagnostics;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Pharma.Api.Securite;
using Pharma.Application.Livraison;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Lot S2 de la protection du code (2026-11-29) : manifeste de livraison signé, API qui refuse de démarrer si la livraison est modifiée,
/// scripts livrés qui refusent de s'exécuter s'ils sont modifiés. Les essais de scripts utilisent une clé de test générée en mémoire.
/// </summary>
public class LivraisonSigneeTests : IDisposable
{
    private static string Racine => BaseJetableM4.RacineDepot();
    private static string Powershell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");
    private static bool PowershellDisponible => OperatingSystem.IsWindows() && File.Exists(Powershell);

    private readonly string _dossier = Path.Combine(Path.GetTempPath(), $"pharma_s2_{Guid.NewGuid():N}");
    private readonly ECDsa _cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public void Dispose()
    {
        _cle.Dispose();
        try { Directory.Delete(_dossier, recursive: true); } catch (IOException) { }
    }

    // ---------- API ----------

    [Fact]
    public async Task L_api_de_developpement_n_a_aucun_controle_de_livraison()
    {
        // Seule la publication de creer_livraison.ps1 pose la métadonnée « ControleLivraison » ; aucun réglage local ne l'active
        Assert.False(ControleLivraisonDemarrage.Actif(typeof(ControleLivraisonDemarrage).Assembly));
        var config = new Microsoft.Extensions.Configuration.ConfigurationBuilder().Build();
        Assert.Null(await ControleLivraisonDemarrage.ControlerAsync(typeof(ControleLivraisonDemarrage).Assembly, _dossier, config, _dossier));
    }

    [Fact]
    public void Le_controle_porte_sur_le_dossier_de_l_api_et_sur_scripts_s_il_existe()
    {
        Directory.CreateDirectory(Path.Combine(_dossier, "Api"));
        var (racine, dossiers) = ControleLivraisonDemarrage.Perimetre(Path.Combine(_dossier, "Api") + Path.DirectorySeparatorChar);
        Assert.Equal(_dossier, racine);
        Assert.Equal(["Api"], dossiers);
        Directory.CreateDirectory(Path.Combine(_dossier, "scripts"));
        Assert.Equal(["Api", "scripts"], ControleLivraisonDemarrage.Perimetre(Path.Combine(_dossier, "Api")).Dossiers);
    }

    [Fact]
    public void L_api_est_publiee_avec_la_metadonnee_de_controle_seulement_par_les_scripts_de_fabrication()
    {
        var csproj = File.ReadAllText(Path.Combine(Racine, "src", "Pharma.Api", "Pharma.Api.csproj"));
        Assert.Matches(@"Condition=""'\$\(ControleLivraison\)' == 'true'""", csproj);
        Assert.Contains(@"<AssemblyMetadata Include=""ControleLivraison"" Value=""oui"" />", csproj);
        foreach (var fabrication in new[] { Path.Combine("mep", "creer_livraison.ps1"), "creer_paquet_essai.ps1" })
        {
            var f = File.ReadAllText(Path.Combine(Racine, "scripts", fabrication));
            Assert.Contains("-p:ControleLivraison=true", f);
            Assert.Contains("--self-contained true", f);
            Assert.Contains("-r win-x64", f);
            Assert.Contains("proteger_livraison.ps1", f);
            Assert.Contains("Write-ManifesteLivraison", f);
            Assert.Contains("Add-GardeScripts", f);
            Assert.Contains("[switch]$SansManifeste", f);
        }
        // Le contrôle passe avant toute autre commande de l'API (y compris les commandes d'administrateur)
        var programme = File.ReadAllText(Path.Combine(Racine, "src", "Pharma.Api", "Program.cs"));
        var controle = programme.IndexOf("ControleLivraisonDemarrage.ControlerAsync", StringComparison.Ordinal);
        Assert.True(controle > 0 && controle < programme.IndexOf("ConsoleCleServeur.Concerne", StringComparison.Ordinal));
        // Le refus est une sortie du programme, jamais un réglage : aucune clé de configuration ne désactive le contrôle
        var source = File.ReadAllText(Path.Combine(Racine, "src", "Pharma.Api", "Securite", "ControleLivraisonDemarrage.cs"));
        Assert.DoesNotContain("configuration[\"Livraison", source);
        Assert.DoesNotContain("GetValue", source);
    }

    // ---------- Scripts ----------

    private static List<string> ScriptsLivres()
    {
        var texte = File.ReadAllText(Path.Combine(Racine, "scripts", "mep", "creer_livraison.ps1"));
        var liste = Regex.Match(texte, @"\$scriptsLivres = @\((?<corps>[^)]*)\)");
        return Regex.Matches(liste.Groups["corps"].Value, "\"(?<f>[^\"]+)\"").Select(m => m.Groups["f"].Value).ToList();
    }

    [Fact]
    public void Chaque_script_livre_est_dans_le_manifeste_et_recoit_la_garde()
    {
        if (!PowershellDisponible) return;
        // Copie de tous les scripts livrés, garde ajoutée par les fonctions de fabrication : chacun reste lisible par PowerShell et se contrôle en tête
        var liv = Path.Combine(_dossier, "liv");
        var livres = ScriptsLivres();
        foreach (var s in livres)
        {
            var cible = Path.Combine(liv, "scripts", s);
            Directory.CreateDirectory(Path.GetDirectoryName(cible)!);
            File.Copy(ScriptsLivraisonTests.SourceDepot(s), cible);
        }
        var prep = Path.Combine(_dossier, "prep.ps1");
        File.WriteAllText(prep, $$"""
            . '{{Path.Combine(Racine, "scripts", "mep", "proteger_livraison.ps1")}}'
            $cibles = @(Get-ChildItem '{{Path.Combine(liv, "scripts")}}' -Recurse -Filter *.ps1 | ForEach-Object { $_.FullName })
            Add-GardeScripts '{{Path.Combine(liv, "scripts", "garde_script.ps1")}}' $cibles '{{Convert.ToBase64String(_cle.ExportSubjectPublicKeyInfo())}}' @{ 'creer_base_officine.ps1' = @('Api') }
            foreach ($c in $cibles) {
                $t = $null; $e = $null
                $ast = [System.Management.Automation.Language.Parser]::ParseFile($c, [ref]$t, [ref]$e)
                if ($e.Count -gt 0) { "ERREUR $c $($e[0].Message)"; continue }
                $texte = [System.IO.File]::ReadAllText($c)
                if ((Split-Path $c -Leaf) -ne 'garde_script.ps1' -and $texte -notmatch 'Assert-ScriptLivre \$PSCommandPath') { "SANS GARDE $c" }
                if ($texte -match '__CLE_PUBLIQUE_LIVRAISON__') { "CLE ABSENTE $c" }
            }
            "FINI $($cibles.Count)"
            """, new System.Text.UTF8Encoding(true));
        var (code, sortie) = Lancer(prep, "");
        Assert.True(code == 0, sortie);
        Assert.DoesNotContain("ERREUR", sortie);
        Assert.DoesNotContain("SANS GARDE", sortie);
        Assert.DoesNotContain("CLE ABSENTE", sortie);
        Assert.Contains($"FINI {livres.Count}", sortie);
        // Le script qui lit les scripts SQL de l'API contrôle aussi le dossier de l'API
        Assert.Contains("Assert-LivraisonIntacte", File.ReadAllText(Path.Combine(liv, "scripts", "mep", "creer_base_officine.ps1")));
    }

    private string PreparerLivraisonFactice(out string racine, ECDsa? signataire = null)
    {
        racine = Path.Combine(_dossier, "livraison");
        foreach (var d in new[] { "scripts", Path.Combine("scripts", "sous"), "Api" }) Directory.CreateDirectory(Path.Combine(racine, d));
        File.Copy(Path.Combine(Racine, "scripts", "garde_script.ps1"), Path.Combine(racine, "scripts", "garde_script.ps1"));
        File.Copy(Path.Combine(Racine, "scripts", "verifier_livraison.ps1"), Path.Combine(racine, "scripts", "verifier_livraison.ps1"));
        File.WriteAllText(Path.Combine(racine, "scripts", "essai.ps1"), "param([string]$Nom = \"x\")\r\nWrite-Output \"execute $Nom\"\r\n", new System.Text.UTF8Encoding(true));
        File.WriteAllText(Path.Combine(racine, "scripts", "sous", "essai2.ps1"), "$ErrorActionPreference = \"Stop\"\r\nWrite-Output \"execute2\"\r\n", new System.Text.UTF8Encoding(true));
        File.WriteAllText(Path.Combine(racine, "Api", "Tracodex.Api.dll"), "assembly");
        var prep = Path.Combine(_dossier, "prep.ps1");
        File.WriteAllText(prep, $$"""
            . '{{Path.Combine(Racine, "scripts", "mep", "proteger_livraison.ps1")}}'
            $cibles = @(Get-ChildItem '{{Path.Combine(racine, "scripts")}}' -Recurse -Filter *.ps1 | ForEach-Object { $_.FullName })
            Add-GardeScripts '{{Path.Combine(racine, "scripts", "garde_script.ps1")}}' $cibles '{{Convert.ToBase64String(_cle.ExportSubjectPublicKeyInfo())}}' @{ 'verifier_livraison.ps1' = @('Api') }
            """, new System.Text.UTF8Encoding(true));
        var (code, sortie) = Lancer(prep, "");
        Assert.True(code == 0, sortie);
        Signer(racine, signataire ?? _cle);
        return racine;
    }

    /// <summary>Manifeste écrit par le code C# (celui de l'éditeur) : relu ensuite par PowerShell, deux implémentations du même contrôle.</summary>
    private static void Signer(string racine, ECDsa cle)
    {
        var m = ControleLivraison.ConstruireAsync(racine, essai: false, DateTime.UtcNow).GetAwaiter().GetResult();
        var contenu = ManifesteLivraison.Serialiser(m);
        File.WriteAllBytes(Path.Combine(racine, ManifesteLivraison.NomManifeste), contenu);
        File.WriteAllText(Path.Combine(racine, ManifesteLivraison.NomSignature), Convert.ToBase64String(ManifesteLivraison.Signer(contenu, cle)));
    }

    [Fact]
    public void Les_scripts_s_executent_tant_que_la_livraison_est_intacte_et_se_refusent_des_qu_elle_change()
    {
        if (!PowershellDisponible) return;
        PreparerLivraisonFactice(out var racine);
        var scripts = Path.Combine(racine, "scripts");
        var journaux = Path.Combine(_dossier, "journaux");

        var (c1, s1) = Lancer(Path.Combine(scripts, "essai.ps1"), "-Nom a", journaux);
        Assert.True(c1 == 0 && s1.Contains("execute a"), s1);
        var (c2, s2) = Lancer(Path.Combine(scripts, "sous", "essai2.ps1"), "", journaux);
        Assert.True(c2 == 0 && s2.Contains("execute2"), s2);
        var (c3, s3) = Lancer(Path.Combine(scripts, "verifier_livraison.ps1"), $"-Racine \"{racine}\"", journaux);
        Assert.True(c3 == 0 && s3.Contains("[OK]"), s3);

        // Un programme livré modifié : la vérification de la livraison est refusée, avec une trace
        File.AppendAllText(Path.Combine(racine, "Api", "Tracodex.Api.dll"), "x");
        var (c4, s4) = Lancer(Path.Combine(scripts, "verifier_livraison.ps1"), $"-Racine \"{racine}\"", journaux);
        Assert.NotEqual(0, c4);
        Assert.Contains("Api/Tracodex.Api.dll", s4);
        Assert.True(File.Exists(Path.Combine(journaux, "controle-livraison.log")));
        Assert.DoesNotContain(Racine, File.ReadAllText(Path.Combine(journaux, "controle-livraison.log")));   // aucun chemin du PC des sources, aucune clé

        // Un script modifié refuse de s'exécuter : ses nouvelles instructions ne tournent jamais
        File.AppendAllText(Path.Combine(scripts, "essai.ps1"), "Write-Output 'pirate'\r\n");
        var (c5, s5) = Lancer(Path.Combine(scripts, "essai.ps1"), "", journaux);
        Assert.NotEqual(0, c5);
        Assert.DoesNotContain("pirate", s5.Replace("Write-Output 'pirate'", ""));
        Assert.DoesNotContain("execute", s5);

        // La garde modifiée est refusée par les autres scripts
        File.AppendAllText(Path.Combine(scripts, "garde_script.ps1"), "\r\n$x = 1\r\n");
        var (c6, s6) = Lancer(Path.Combine(scripts, "sous", "essai2.ps1"), "", journaux);
        Assert.NotEqual(0, c6);
        Assert.DoesNotContain("execute2", s6);
    }

    [Fact]
    public void Un_manifeste_remplace_ou_absent_fait_refuser_les_scripts()
    {
        if (!PowershellDisponible) return;
        using var pirate = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        PreparerLivraisonFactice(out var racine);
        var scripts = Path.Combine(racine, "scripts");
        var journaux = Path.Combine(_dossier, "journaux");

        Signer(racine, pirate);   // manifeste refait avec une autre clé : la clé publique de la garde ne le reconnaît pas
        var (c1, s1) = Lancer(Path.Combine(scripts, "sous", "essai2.ps1"), "", journaux);
        Assert.NotEqual(0, c1);
        Assert.DoesNotContain("execute2", s1);

        File.Delete(Path.Combine(racine, ManifesteLivraison.NomSignature));
        var (c2, s2) = Lancer(Path.Combine(scripts, "sous", "essai2.ps1"), "", journaux);
        Assert.NotEqual(0, c2);
        Assert.DoesNotContain("execute2", s2);
    }

    [Fact]
    public void Un_programme_ajoute_dans_un_dossier_controle_fait_refuser_la_verification()
    {
        if (!PowershellDisponible) return;
        PreparerLivraisonFactice(out var racine);
        File.WriteAllText(Path.Combine(racine, "Api", "pirate.dll"), "x");
        var (c, s) = Lancer(Path.Combine(racine, "scripts", "verifier_livraison.ps1"), $"-Racine \"{racine}\"", Path.Combine(_dossier, "journaux"));
        Assert.NotEqual(0, c);
        Assert.Contains("pirate.dll", s);
    }

    [Fact]
    public void La_signature_authenticode_se_pose_et_se_controle_avec_un_certificat_de_test_jetable()
    {
        if (!PowershellDisponible) return;
        var dossier = Path.Combine(_dossier, "signe");
        Directory.CreateDirectory(dossier);
        File.WriteAllText(Path.Combine(dossier, "un.ps1"), "Write-Output 'a'\r\n", new System.Text.UTF8Encoding(true));
        var (code, sortie) = Lancer(Path.Combine(Racine, "scripts", "mep", "signer_livraison.ps1"), $"-Dossier \"{dossier}\" -CertificatEssai");
        Assert.True(code == 0, sortie);
        Assert.Contains("# SIG # Begin signature block", File.ReadAllText(Path.Combine(dossier, "un.ps1")));
        // Aucun certificat réel ni horodatage : refus
        var (refus, message) = Lancer(Path.Combine(Racine, "scripts", "mep", "signer_livraison.ps1"), $"-Dossier \"{dossier}\" -Empreinte 0000");
        Assert.NotEqual(0, refus);
        Assert.Contains("horodatage", message);
    }

    [Fact]
    public void La_fabrication_refuse_une_cle_absente_ou_non_ecrite_dans_le_programme()
    {
        var texte = File.ReadAllText(Path.Combine(Racine, "scripts", "mep", "proteger_livraison.ps1"));
        Assert.Contains("Assert-ClePubliqueReelle", texte);
        Assert.Contains("ne correspond à aucune clé publique de CleLivraison", texte);
        // La clé privée et son mot de passe ne sont jamais affichés ni écrits
        Assert.DoesNotMatch(@"Write-(Host|Output|Verbose)[^\r\n]*\$ClePrivee", texte);
        Assert.DoesNotMatch(@"Write-(Host|Output|Verbose)[^\r\n]*PHARMA_EDITEUR_MDP", texte);
        var fabrication = File.ReadAllText(Path.Combine(Racine, "scripts", "mep", "creer_livraison.ps1"));
        Assert.DoesNotMatch(@"Write-(Host|Output|Verbose|Warning)[^\r\n]*\$ClePrivee", fabrication);
        // Aucune clé privée de l'éditeur dans les dossiers versionnés du dépôt
        foreach (var dossier in new[] { "src", "scripts", "database", "docs" })
            Assert.Empty(Directory.GetFiles(Path.Combine(Racine, dossier), "cle-editeur*.pem", SearchOption.AllDirectories));
    }

    private static (int Code, string Sortie) Lancer(string script, string arguments, string? journaux = null)
    {
        var info = new ProcessStartInfo(Powershell, $"-NoProfile -ExecutionPolicy Bypass -File \"{script}\" {arguments}")
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = System.Text.Encoding.UTF8,
            StandardErrorEncoding = System.Text.Encoding.UTF8,
        };
        info.Environment.Remove("PSModulePath");   // modules de Windows PowerShell 5.1 par défaut (un PSModulePath hérité de PowerShell 7 les masque)
        info.Environment["PHARMA_LOGS_SCRIPTS"] = journaux ?? Path.Combine(Path.GetTempPath(), "pharma_s2_journaux_non_utilises");
        using var p = Process.Start(info)!;
        var erreur = p.StandardError.ReadToEndAsync();
        var sortie = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, sortie + erreur.GetAwaiter().GetResult());
    }
}
