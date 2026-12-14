using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Lot « central en service Windows » (2026-12-14) : l'API centrale (Pharma.Cloud.Api) et les écrans du central (Pharma.Cloud.Web) tournent
/// comme services Windows ou unités systemd (code, paquets épinglés), les commandes d'administration restent hors service, le script
/// d'installation (scripts\mep\installer_central_services.ps1) a les garde-fous exigés (simulation, arrêt sur erreur, compte virtuel, droits
/// minimaux, aucun secret ni variable machine, noms des variables du service contrôlés sans leurs valeurs, données conservées) et sa
/// documentation existe. Le script n'est jamais exécuté ici.
/// </summary>
public partial class CentralServiceTests
{
    private static string Racine => BaseJetableM4.RacineDepot();

    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([Racine, .. chemin]));

    private static string Script => Lire("scripts", "mep", "installer_central_services.ps1");

    /// <summary>Code sans l'aide en bloc ni les lignes de commentaire.</summary>
    private static string Code(string texte) =>
        string.Join('\n', BlocAide().Replace(texte, "").Split('\n').Where(l => !l.TrimStart().StartsWith('#')));

    [GeneratedRegex(@"<#.*?#>", RegexOptions.Singleline)]
    private static partial Regex BlocAide();

    [Fact]
    public void L_api_centrale_appelle_UseWindowsService_apres_les_commandes_d_administration()
    {
        var programme = Lire("src", "Pharma.Cloud.Api", "Program.cs");
        Assert.Contains("builder.Host.UseWindowsService(o => o.ServiceName = NomService)", programme);
        Assert.Contains("builder.Host.UseSystemd()", programme);
        Assert.Contains("public const string NomService = \"Tracodex Central\"", programme);
        // Les commandes d'administration sortent AVANT la création de l'hôte : jamais en service
        var administration = programme.IndexOf("if (ConsoleAdministration.Concerne(args)) return await ConsoleAdministration.ExecuterAsync(args);", StringComparison.Ordinal);
        var hote = programme.IndexOf("var builder = WebApplication.CreateBuilder(args);", StringComparison.Ordinal);
        var service = programme.IndexOf("builder.Host.UseWindowsService", StringComparison.Ordinal);
        Assert.True(administration > 0 && hote > administration && service > hote, "Ordre attendu : commandes d'administration, hôte, puis service.");
        Assert.Single(Regex.Matches(programme, @"UseWindowsService\("));
        Assert.DoesNotContain("UseWindowsService", Lire("src", "Pharma.Cloud.Api", "ConsoleAdministration.cs"));
    }

    [Fact]
    public void Les_ecrans_appellent_UseWindowsService_et_UseSystemd_seulement_au_lancement_reel()
    {
        var serveur = Lire("src", "Pharma.Cloud.Web", "ServeurEcrans.cs");
        Assert.Contains("builder.Host.UseWindowsService(o => o.ServiceName = NomService)", serveur);
        Assert.Contains("builder.Host.UseSystemd()", serveur);
        Assert.Contains("public const string NomService = \"Tracodex Central Ecrans\"", serveur);
        // Dans LancerAsync (lancement réel), pas dans Construire (utilisé par les tests)
        var debut = serveur.IndexOf("public static async Task<int> LancerAsync", StringComparison.Ordinal);
        var construire = serveur.IndexOf("public static WebApplication Construire", StringComparison.Ordinal);
        Assert.True(debut > 0 && construire > debut);
        var lancer = serveur[debut..construire];
        Assert.Contains("UseWindowsService", lancer);
        Assert.Contains("UseSystemd", lancer);
        Assert.DoesNotContain("UseWindowsService", serveur[construire..]);
        Assert.DoesNotContain("UseSystemd", serveur[construire..]);
        // Les écrans refusent toujours une adresse hors boucle locale en développement (règle gardée)
        Assert.Contains("seule la boucle locale est permise", Lire("src", "Pharma.Cloud.Web", "ReglagesEcrans.cs"));
    }

    [Fact]
    public void Encodage_de_la_console_sans_effet_sur_le_service()
    {
        foreach (var programme in new[] { Lire("src", "Pharma.Cloud.Api", "Program.cs"), Lire("src", "Pharma.Cloud.Web", "Program.cs") })
            Assert.Contains("try { Console.OutputEncoding = System.Text.Encoding.UTF8; } catch (IOException) { }", programme);
    }

    [Fact]
    public void Paquets_microsoft_officiels_aux_versions_epinglees()
    {
        var versions = Lire("Directory.Packages.props");
        Assert.Matches(@"<PackageVersion Include=""Microsoft\.Extensions\.Hosting\.WindowsServices"" Version=""\d+\.\d+\.\d+"" />", versions);
        Assert.Matches(@"<PackageVersion Include=""Microsoft\.Extensions\.Hosting\.Systemd"" Version=""\d+\.\d+\.\d+"" />", versions);
        foreach (var projet in new[] { new[] { "src", "Pharma.Cloud.Api", "Pharma.Cloud.Api.csproj" }, new[] { "src", "Pharma.Cloud.Web", "Pharma.Cloud.Web.csproj" } })
        {
            var texte = Lire(projet);
            Assert.Contains("<PackageReference Include=\"Microsoft.Extensions.Hosting.WindowsServices\" />", texte);
            Assert.Contains("<PackageReference Include=\"Microsoft.Extensions.Hosting.Systemd\" />", texte);
            Assert.DoesNotMatch(@"PackageReference Include=""Microsoft\.Extensions\.Hosting\.(WindowsServices|Systemd)""[^>]*Version=", texte);
        }
    }

    [Fact]
    public void Script_installation_garde_fous()
    {
        var texte = Script;
        var code = Code(texte);
        Assert.StartsWith("<#", texte.TrimStart('﻿'));
        Assert.True(File.ReadAllBytes(Path.Combine(Racine, "scripts", "mep", "installer_central_services.ps1")).AsSpan().StartsWith((byte[])[0xEF, 0xBB, 0xBF]),
            "UTF-8 avec BOM attendu (Windows PowerShell 5.1 lit sinon les accents de travers).");
        foreach (var rubrique in new[] { ".SYNOPSIS", ".DESCRIPTION", ".PARAMETER Partie", ".PARAMETER DossierPublication", ".PARAMETER DossierCentral", ".EXAMPLE", "-WhatIf", "-Retirer" })
            Assert.Contains(rubrique, texte);
        Assert.Contains("SupportsShouldProcess = $true", code);
        Assert.Contains("$ErrorActionPreference = \"Stop\"", code);
        Assert.Contains("exit 1", code);
        Assert.Contains("[ValidateSet(\"Api\", \"Ecrans\")]", code);
        // Mêmes noms que le code
        Assert.Contains("\"Tracodex Central\"", code);
        Assert.Contains("\"Tracodex Central Ecrans\"", code);
        // Simulation : chaque action passe par ShouldProcess ; contrôle de l'administrateur sauf en simulation
        Assert.True(Regex.Matches(code, @"\$PSCmdlet\.ShouldProcess").Count >= 12);
        Assert.Contains("if (-not $WhatIfPreference)", code);
        // Compte du service : compte virtuel, jamais LocalSystem ni un mot de passe
        Assert.Contains("NT SERVICE\\$NomService", code);
        Assert.Contains("\"obj=\", $compte", code);
        Assert.DoesNotMatch(@"(?i)LocalSystem|password=|obj=\s*""?\.\\", code);
        // Droits restreints : héritage coupé ; l'application jamais en écriture ; le dossier du central en lecture pour l'API
        Assert.Contains("/inheritance:r", code);
        Assert.Contains("*S-1-5-32-544", code);
        Assert.Contains("*S-1-5-18", code);
        Assert.Contains("Poser-Droits $DossierInstallation \"RX\"", code);
        Assert.Contains("Poser-Droits $DossierJournaux \"M\"", code);
        Assert.Contains("Poser-Droits $DossierCentral \"RX\"", code);
        Assert.DoesNotMatch(@"Poser-Droits \$DossierCentral ""(M|F|W)""", code);
        Assert.Contains("Poser-Droits $DossierCles \"M\"", code);
        Assert.Contains("${compte}:(WD)", code);                       // ajout de jetons.cle seulement, ni modification ni suppression
        Assert.Contains("Lire-Fichier $autorite", code);              // écrans : certificat public seul
        Assert.DoesNotMatch(@"Lire-Fichier[^\n]*(autorite\.cle|serveur\.pfx)", code);
        // Clé du service dans le registre réservée aux administrateurs et au système
        Assert.Contains("SetAccessRuleProtection($true, $false)", code);
        Assert.Contains("Restreindre-Cle", code);
        // Mise à jour : réglages de l'administrateur conservés ; version précédente gardée
        Assert.Contains("/XF \"appsettings.Production.json\"", code);
        Assert.Contains(".precedent", code);
        Assert.Contains("-not (Test-Path -LiteralPath $reglages)", code);
        // Contrôle de la publication (« publish », pas « build ») et du dossier du central
        Assert.Contains("Pharma.Cloud.Api.exe", code);
        Assert.Contains("Pharma.Cloud.Web.exe", code);
        Assert.Contains("wwwroot\\css\\app.css", code);
        Assert.Contains("Le dossier du central ne doit pas être dans le dossier de l'application", code);
        // Démarrage différé (base) et contrôle du port après le démarrage
        Assert.Contains("\"delayed-auto\"", code);
        Assert.Contains("System.Net.Sockets.TcpClient", code);
    }

    [Fact]
    public void Script_installation_sans_secret_ni_variable_machine_ni_suppression_de_donnees()
    {
        var texte = Script;
        var code = Code(texte);
        Assert.DoesNotMatch(@"(?im)^\s*\[(string|securestring)\]\s*\$\w*(MotDePasse|Password|Passwd|Mdp|Pwd|Secret|Connexion)\w*", code);
        Assert.DoesNotMatch(@"(?i)(Out-File|Set-Content|Add-Content|Set-ItemProperty|New-ItemProperty)", code);   // la valeur « Environment » est posée à la main
        Assert.DoesNotMatch(@"(?i)PGPASSWORD|SetEnvironmentVariable|\[Environment\]::GetEnvironmentVariable\([^)]*,\s*""?User", code);
        Assert.DoesNotMatch(@"(?i)\$\w*(mdp|motdepasse|valeur)\w*\s*=", code);
        // Variables machine : présence seulement, et refus (lisibles par tout compte du serveur)
        Assert.Contains("[Environment]::GetEnvironmentVariable($n, \"Machine\")", code);
        Assert.Contains("lisible(s) par tout compte du serveur", code);
        // Valeur « Environment » du service : seuls les NOMS (partie avant « = ») sortent de la lecture
        Assert.Contains(".GetValue(\"Environment\") | Where-Object { $_ } | ForEach-Object { ($_ -split '=', 2)[0].Trim() }", code);
        Assert.Single(Regex.Matches(code, @"GetValue\(""Environment""\)"));
        // Moindre droit : secrets interdits à chaque partie
        Assert.Contains("@(\"TRACODEX_CENTRAL_ADMIN_CONNEXION\", \"TRACODEX_CENTRAL_ECRANS_CONNEXION\")", code);
        Assert.Contains("@(\"TRACODEX_CENTRAL_ADMIN_CONNEXION\", \"TRACODEX_CENTRAL_MOT_DE_PASSE\", \"TRACODEX_CENTRAL_CONNEXION\")", code);
        Assert.Contains("Mot de passe du certificat HTTPS écrit dans", code);
        // Jamais de suppression des données ni des journaux : seul l'ancien « .precedent » est remplacé
        foreach (var l in code.Split('\n').Where(l => l.Contains("Remove-Item", StringComparison.OrdinalIgnoreCase)))
            Assert.Contains("$precedent", l);
        Assert.DoesNotMatch(@"(?i)robocopy[^\n]*\$(DossierCentral|DossierJournaux|DossierCles)", code);
    }

    [Fact]
    public void Script_installation_dans_les_deux_solutions_non_livre_et_documente()
    {
        Assert.Contains("scripts/mep/installer_central_services.ps1", Lire("PharmaOfficine.slnx"));
        Assert.Contains(@"scripts\mep\installer_central_services.ps1", Lire("PharmaOfficine.sln"));
        Assert.DoesNotContain("installer_central_services.ps1", Lire("scripts", "mep", "creer_livraison.ps1"));   // jamais livré en officine
        Assert.Contains("installer_central_services.ps1", Lire("docs", "scripts-mep.md"));
        var mep = Lire("docs", "mise-en-production.md");
        Assert.Contains("installer_central_services.ps1", mep);
        Assert.Contains("HKLM\\SYSTEM\\CurrentControlSet\\Services\\Tracodex Central", mep);
        Assert.Contains("[Service]", mep);                           // unités systemd d'exemple
        Assert.Contains("À VÉRIFIER selon l'hébergeur", mep);
        Assert.Contains("Type=notify", mep);
        Assert.DoesNotContain("n'appellent pas `UseWindowsService`", mep);   // constat du 2026-12-13 remplacé
    }
}
