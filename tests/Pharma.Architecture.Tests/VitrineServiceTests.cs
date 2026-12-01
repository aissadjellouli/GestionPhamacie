using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Tracodex Qarib (2026-12-01) : la vitrine tourne comme service Windows ou unité systemd (code, paquets épinglés), son script d'installation
/// (scripts\mep\installer_vitrine_service.ps1) a les garde-fous exigés (simulation, arrêt sur erreur, compte sans droit d'administrateur, aucun
/// secret, données conservées à la mise à jour) et sa documentation existe. Le script n'est jamais exécuté ici.
/// </summary>
public partial class VitrineServiceTests
{
    private static string Racine => BaseJetableM4.RacineDepot();

    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([Racine, .. chemin]));

    private static string Script => Lire("scripts", "mep", "installer_vitrine_service.ps1");

    /// <summary>Code sans l'aide en bloc ni les lignes de commentaire.</summary>
    private static string Code(string texte) =>
        string.Join('\n', BlocAide().Replace(texte, "").Split('\n').Where(l => !l.TrimStart().StartsWith('#')));

    [GeneratedRegex(@"<#.*?#>", RegexOptions.Singleline)]
    private static partial Regex BlocAide();

    [Fact]
    public void La_vitrine_appelle_UseWindowsService_et_UseSystemd_seulement_au_lancement_reel()
    {
        var serveur = Lire("src", "Pharma.Vitrine", "ServeurVitrine.cs");
        Assert.Contains("builder.Host.UseWindowsService(o => o.ServiceName = NomService)", serveur);
        Assert.Contains("builder.Host.UseSystemd()", serveur);
        Assert.Contains("public const string NomService = \"Tracodex Qarib\"", serveur);
        // Dans LancerAsync (lancement réel), pas dans Construire (utilisé par les tests et l'essai)
        var lancer = serveur[serveur.IndexOf("public static async Task<int> LancerAsync", StringComparison.Ordinal)..serveur.IndexOf("public static WebApplication Construire", StringComparison.Ordinal)];
        Assert.Contains("UseWindowsService", lancer);
        Assert.Contains("UseSystemd", lancer);
        Assert.DoesNotContain("UseWindowsService", serveur[serveur.IndexOf("public static WebApplication Construire", StringComparison.Ordinal)..]);
    }

    [Fact]
    public void Paquets_microsoft_officiels_aux_versions_epinglees()
    {
        var versions = Lire("Directory.Packages.props");
        Assert.Matches(@"<PackageVersion Include=""Microsoft\.Extensions\.Hosting\.WindowsServices"" Version=""\d+\.\d+\.\d+"" />", versions);
        Assert.Matches(@"<PackageVersion Include=""Microsoft\.Extensions\.Hosting\.Systemd"" Version=""\d+\.\d+\.\d+"" />", versions);
        var projet = Lire("src", "Pharma.Vitrine", "Pharma.Vitrine.csproj");
        Assert.Contains("<PackageReference Include=\"Microsoft.Extensions.Hosting.WindowsServices\" />", projet);
        Assert.Contains("<PackageReference Include=\"Microsoft.Extensions.Hosting.Systemd\" />", projet);
        Assert.DoesNotMatch(@"PackageReference Include=""Microsoft\.Extensions\.Hosting\.(WindowsServices|Systemd)""[^>]*Version=", projet);   // version seulement dans Directory.Packages.props
    }

    [Fact]
    public void Script_installation_garde_fous()
    {
        var texte = Script;
        var code = Code(texte);
        Assert.StartsWith("<#", texte.TrimStart('﻿'));
        foreach (var rubrique in new[] { ".SYNOPSIS", ".DESCRIPTION", ".PARAMETER DossierPublication", ".EXAMPLE", "-WhatIf" })
            Assert.Contains(rubrique, texte);
        Assert.Contains("SupportsShouldProcess = $true", code);
        Assert.Contains("$ErrorActionPreference = \"Stop\"", code);
        Assert.Contains("exit 1", code);
        // Simulation : chaque action passe par ShouldProcess ; contrôle de l'administrateur sauf en simulation
        Assert.True(Regex.Matches(code, @"\$PSCmdlet\.ShouldProcess").Count >= 8);
        Assert.Contains("if (-not $WhatIfPreference)", code);
        // Compte du service : compte virtuel, jamais LocalSystem ni un mot de passe
        Assert.Contains("NT SERVICE\\$NomService", code);
        Assert.Contains("\"obj=\", $compte", code);
        Assert.DoesNotMatch(@"(?i)LocalSystem|password=|obj=\s*""?\.\\", code);
        // Droits restreints : héritage coupé, administrateurs et système seulement en plus du compte du service
        Assert.Contains("/inheritance:r", code);
        Assert.Contains("*S-1-5-32-544", code);
        Assert.Contains("*S-1-5-18", code);
        Assert.Contains("Poser-Droits $DossierInstallation \"RX\"", code);   // l'application n'est jamais accessible en écriture au compte du service
        Assert.Contains("Poser-Droits $d \"M\"", code);                    // données et journaux : modification
        // Mise à jour : données et réglages de l'administrateur conservés ; version précédente gardée ; vitrine fermée par défaut
        Assert.Contains("/XF \"appsettings.Production.json\"", code);
        Assert.Contains(".precedent", code);
        Assert.Contains("Ouverte = $false", code);
        Assert.Contains("-not (Test-Path -LiteralPath $reglages)", code);
        // Contrôle de la publication : wwwroot, donc « publish » et pas « build »
        Assert.Contains("wwwroot\\index.html", code);
        Assert.Contains("Pharma.Vitrine.exe", code);
        // Le dossier des données ne peut pas être dans l'application (une mise à jour la remplace)
        Assert.Contains("Le dossier des données ne doit pas être dans le dossier de l'application", code);
    }

    [Fact]
    public void Script_installation_sans_secret_ni_parametre_de_mot_de_passe_ni_suppression_de_donnees()
    {
        var texte = Script;
        var code = Code(texte);
        Assert.DoesNotMatch(@"(?im)^\s*\[(string|securestring)\]\s*\$\w*(MotDePasse|Password|Passwd|Mdp|Pwd|Secret)\w*", code);
        Assert.DoesNotMatch(@"(?i)(Out-File|Set-Content|Add-Content)", code);
        Assert.DoesNotMatch(@"(?i)PGPASSWORD|SetEnvironmentVariable|\[Environment\]::GetEnvironmentVariable\([^)]*,\s*""?User", code);
        // Le mot de passe du certificat TLS n'est jamais lu ni écrit : seulement la présence de la variable machine est contrôlée
        Assert.Contains("GetEnvironmentVariable(\"TRACODEX_VITRINE_CERTIFICAT_MDP\", \"Machine\")", code);
        Assert.DoesNotMatch(@"(?i)\$\w*(mdp|motdepasse)\w*\s*=", code);
        // Jamais de suppression des données ni des journaux : seul l'ancien « .precedent » est remplacé
        foreach (var l in code.Split('\n').Where(l => l.Contains("Remove-Item", StringComparison.OrdinalIgnoreCase)))
            Assert.Contains("$precedent", l);
        Assert.DoesNotMatch(@"(?i)robocopy[^\n]*\$DossierDonnees|robocopy[^\n]*\$DossierJournaux", code);
    }

    [Fact]
    public void Script_installation_dans_les_deux_solutions_non_livre_et_documente()
    {
        Assert.Contains("scripts/mep/installer_vitrine_service.ps1", Lire("PharmaOfficine.slnx"));
        Assert.Contains(@"scripts\mep\installer_vitrine_service.ps1", Lire("PharmaOfficine.sln"));
        Assert.Contains("installer_vitrine_service.ps1", Lire("docs", "scripts-mep.md"));
        var exploitation = Lire("docs", "vitrine-exploitation.md");
        Assert.Contains("installer_vitrine_service.ps1", exploitation);
        Assert.Contains("[Service]", exploitation);                   // unité systemd d'exemple
        Assert.Contains("À VÉRIFIER selon l'hébergeur", exploitation);
        Assert.Contains("Type=notify", exploitation);
    }

    [Fact]
    public void Procedure_cle_de_secours_documentee_et_commande_connue_de_la_console()
    {
        var exploitation = Lire("docs", "vitrine-exploitation.md");
        Assert.Contains("### 10.7", exploitation);
        Assert.Contains("--vitrine-cle basculer", exploitation);
        Assert.Contains("--confirmer", exploitation);
        Assert.Contains("TRACODEX_VITRINE_SECOURS_MDP", exploitation);
        var admin = Lire("src", "Pharma.Cloud.Api", "Vitrine", "VitrineAdministration.cs");
        Assert.Contains("case \"basculer\"", admin);
        var bascule = Lire("src", "Pharma.Cloud.Api", "Vitrine", "BasculeCleVitrine.cs");
        Assert.Contains("remplacee.pem", bascule);                    // l'ancien fichier est archivé, jamais supprimé
        Assert.DoesNotMatch(@"File\.Delete\([^)]*fichierActuel", bascule);
        Assert.Contains("cloud_vitrine_cle_promouvoir", bascule);
    }
}
