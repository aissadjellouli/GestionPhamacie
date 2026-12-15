using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Lancement de l'API, du poste et du serveur central depuis Visual Studio (profil « API + Poste + Central ») et outil de préparation
/// scripts/dev/preparer_central_vs.ps1 : garde-fous vérifiés sur le contenu des fichiers, sans rien exécuter
/// (docs/poste-de-developpement.md, « Lancer API + Poste + Central dans Visual Studio »).
/// </summary>
public partial class CentralVisualStudioTests
{
    private static string RacineDepot()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    private static string Chemin => Path.Combine(RacineDepot(), "scripts", "dev", "preparer_central_vs.ps1");

    private static string Script => File.ReadAllText(Chemin);

    /// <summary>Code sans l'aide en bloc ni les lignes de commentaire.</summary>
    private static string Code() =>
        string.Join('\n', BlocAide().Replace(Script, "").Split('\n').Where(l => !l.TrimStart().StartsWith('#')));

    [GeneratedRegex(@"<#.*?#>", RegexOptions.Singleline)]
    private static partial Regex BlocAide();

    private static string Corps(string code, string fonction)
    {
        var d = code.IndexOf("function " + fonction, StringComparison.Ordinal);
        Assert.True(d >= 0, fonction);
        return code[d..code.IndexOf("\n}", d, StringComparison.Ordinal)];
    }

    [Fact]
    public void Le_script_existe_dit_qu_il_n_est_jamais_pour_la_production_et_propose_WhatIf()
    {
        Assert.True(File.Exists(Chemin));
        var debut = Script.TrimStart('﻿');
        Assert.StartsWith("<#", debut);
        Assert.Contains("JAMAIS DE PRODUCTION", debut[..600]);
        foreach (var rubrique in new[] { ".SYNOPSIS", ".DESCRIPTION", ".PARAMETER Preparer", ".PARAMETER Activer", ".PARAMETER Etat", ".PARAMETER Retirer", ".EXAMPLE" })
            Assert.Contains(rubrique, debut);
        Assert.Matches(@"\[CmdletBinding\([^)]*SupportsShouldProcess\s*=\s*\$true", Script);
        // En simulation, -Preparer rend la main avant toute création (dossier, variable, rôle, compilation)
        var code = Code();
        var p = Corps(code, "Invoke-Preparer");
        var retour = p.IndexOf("return", p.IndexOf("Plan (simulation", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.True(retour > 0);
        foreach (var creation in new[] { "New-Item", "Set-DossierRestreint", "Set-VariableUtilisateur", "CREATE ROLE", "dotnet build", "Invoke-CodeActivation" })
            Assert.True(retour < p.IndexOf(creation, StringComparison.Ordinal), $"{creation} avant la fin de la simulation");
        var r = Corps(code, "Invoke-Retirer");
        var retourR = r.IndexOf("return", r.IndexOf("Plan (simulation", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.True(retourR > 0 && retourR < r.IndexOf("SetEnvironmentVariable", StringComparison.Ordinal) && retourR < r.IndexOf("Remove-Item", StringComparison.Ordinal));
    }

    [Fact]
    public void Seules_pharmacie_cloud_dev_et_pharmacie_dev_sont_permises()
    {
        var code = Code();
        Assert.Contains("$BaseCentrale = \"pharmacie_cloud_dev\"", code);
        Assert.Contains("$BaseOfficine = \"pharmacie_dev\"", code);
        var garde = Corps(code, "Assert-BaseAutorisee");
        Assert.Contains("$Base -cne \"pharmacie_cloud_dev\"", garde);
        Assert.Contains("$Base -cne \"pharmacie_dev\"", garde);
        // Aucune base en paramètre ; aucune autre base de démonstration nommée dans le code
        Assert.DoesNotMatch(@"(?im)^\s*\[(string)\]\s*\$Base\w*\s*[,=)]", code.Split("$ErrorActionPreference")[0]);
        Assert.DoesNotContain("pharmacie_test", code);
        // Toute requête vise la base de maintenance (rôles), la base centrale ou celle de l'officine
        foreach (Match m in Regex.Matches(code, @"Invoke-Psql[^\n]*-Base\s+(\S+)"))
            Assert.Contains(m.Groups[1].Value, new[] { "$BaseMaintenance", "$BaseCentrale", "$Base" });
        foreach (Match m in Regex.Matches(code, @"Invoke-Lecture\s+(\$\w+)"))
            Assert.Contains(m.Groups[1].Value, new[] { "$BaseCentrale", "$BaseOfficine" });
        Assert.Contains("Assert-BaseAutorisee $BaseCentrale \"central\"", Corps(code, "Get-VariablesOutil"));
        Assert.Contains("(Get-BaseDeChaine $cxOfficine) -cne \"pharmacie_dev\"", code);
    }

    [Fact]
    public void Jamais_de_DROP_DATABASE_ni_de_restauration_ni_de_compte_applicatif()
    {
        var texte = Script;
        Assert.DoesNotMatch(@"(?i)DROP\s+DATABASE|CREATE\s+DATABASE|dropdb|createdb|pg_restore|PgRestore|pg_dump|PgDump", texte);
        Assert.DoesNotMatch(@"(?i)\b(INSERT|UPDATE|DELETE|TRUNCATE)\s+(INTO\s+|FROM\s+)?\w+", Code().Replace("SELECT", "", StringComparison.Ordinal)
            .Replace("default_transaction_read_only", "", StringComparison.Ordinal));
        Assert.DoesNotMatch(@"(?i)(UPDATE|INSERT\s+INTO|DELETE\s+FROM)\s+utilisateur\b", texte);
        Assert.DoesNotContain("essai_activation", texte);
        Assert.DoesNotContain("/api/auth/connexion", texte);
        // Trois DROP ROLE seulement, sur les rôles de connexion dédiés, dans -Retirer (jamais les rôles sans connexion des scripts centraux)
        Assert.Equal(3, Regex.Matches(texte, @"(?i)DROP\s+ROLE").Count);
        Assert.Contains("DROP ROLE IF EXISTS $RoleEcrans", Corps(Code(), "Invoke-Retirer"));
        Assert.Contains("$RoleEcrans = \"pharma_cloud_ecrans_dev_vs\"", Code());
        Assert.Contains("DROP ROLE IF EXISTS $RoleCentral", Corps(Code(), "Invoke-Retirer"));
        Assert.Contains("DROP ROLE IF EXISTS $RoleEtat", Corps(Code(), "Invoke-Retirer"));
        Assert.Contains("$RoleCentral = \"pharma_cloud_dev_vs\"", Code());
        Assert.Contains("$RoleEtat = \"pharma_cloud_etat_vs\"", Code());
        Assert.DoesNotMatch(@"(?i)(ALTER|DROP)\s+ROLE\s+(IF\s+EXISTS\s+)?pharma_cloud_(api|etat|ecrans)\b", texte);
        Assert.DoesNotMatch(@"(?i)(ALTER|DROP)\s+ROLE\s+(IF\s+EXISTS\s+)?\$RoleGroupe(Etat|Ecrans)?\b", Code());
        // Un seul dossier supprimé, le dossier exact hors dépôt, après contrôle
        foreach (Match m in Regex.Matches(Code(), @"Remove-Item[^\n]*-Recurse[^\n]*"))
            Assert.Contains("-LiteralPath $Racine", m.Value);
        Assert.Contains("$Racine = Join-Path $env:LOCALAPPDATA \"PharmaOfficine\\central-dev\"", Code());
        // Aucun processus arrêté (Visual Studio et ce qu'il lance ne sont jamais touchés)
        Assert.DoesNotMatch(@"(?i)Stop-Process|taskkill|\.Kill\(", texte);
    }

    [Fact]
    public void Aucun_secret_dans_le_depot_et_jamais_la_connexion_du_proprietaire_au_niveau_utilisateur()
    {
        var texte = Script;
        var code = Code();
        // Aucun mot de passe en clair, en paramètre, ni écrit dans un fichier ; pas le mot de passe de développement documenté
        Assert.DoesNotMatch(@"(?i)Password=[A-Za-z0-9]", texte);
        Assert.DoesNotMatch(@"PGPASSWORD\s*=\s*[""'][^""'$]", texte);
        Assert.DoesNotContain("pharma_dev", texte);
        Assert.DoesNotMatch(@"(?im)^\s*(\[Parameter[^\]]*\]\s*)?\[(string|securestring)\]\s*\$\w*(MotDePasse|Password|Mdp|Secret)\w*", code.Split("$ErrorActionPreference")[0]);
        Assert.DoesNotMatch(@"(?i)(Set-Content|Out-File|Add-Content|Write-Host|Write-Ok|Write-Info|Write-Simul)[^\n]*\$(mdpAutorite|mdpRole|mdpEtat|cxEtat|mdpEcrans|cxEcrans|MotDePasseAutorite|cxOfficine)\b", code);
        Assert.Contains("RNGCryptoServiceProvider", code);
        // etat.json : seulement le code provisoire, le libellé et la base
        Assert.Contains("[pscustomobject]@{ OfficineProvisoire = $guid; Libelle = $LibelleOfficine; Base = $BaseOfficine;", code);
        Assert.DoesNotMatch(@"(?i)Set-Content[^\n]*\$Depot|Out-File[^\n]*\$Depot", code);
        // Variables d'utilisateur : liste fermée, sans la connexion du propriétaire
        Assert.Contains("$VariablesUtilisateur = @(\"PHARMA_CLOUD_DOSSIER\", \"PHARMA_CLOUD_MOT_DE_PASSE\", \"PHARMA_CLOUD_CONNEXION\", \"PHARMA_CLOUD_ETAT_CONNEXION\", \"PHARMA_CLOUD_ECRANS_CONNEXION\", \"ConnectionStrings__Pharmacie\", \"Synchronisation__Dossier\")", code);
        foreach (Match m in Regex.Matches(code, @"SetEnvironmentVariable\(([^,]+),[^,]+,\s*""User""\)"))
            Assert.Contains(m.Groups[1].Value.Trim(), new[] { "$Nom", "$n" });
        Assert.Contains("$VariablesUtilisateur -notcontains $Nom", Corps(code, "Set-VariableUtilisateur"));
        Assert.DoesNotMatch(@"PHARMA_CLOUD_ADMIN_CONNEXION[^\n]*""User""", code);
        Assert.Contains("PHARMA_CLOUD_ADMIN_CONNEXION = (Get-ChaineConnexion $BaseCentrale $CompteBase", Corps(code, "Get-VariablesOutil"));
        // Compte postgres jamais utilisé, superutilisateur refusé
        Assert.Contains("$CompteBase = \"pharma_app\"", code);
        Assert.DoesNotMatch(@"(?i)-Compte\s+[""']?postgres|-U\s+[""']?postgres|Username=postgres", code);
        Assert.Contains("ce script refuse de s'en servir", code);
        // Outil compilé hors du dépôt (Visual Studio verrouille bin)
        Assert.Contains("--artifacts-path $Outil", code);
        Assert.Contains("Assert-DossierRacine", Corps(code, "Invoke-Preparer"));
    }

    [Fact]
    public void Le_profil_du_central_n_a_aucun_secret_et_la_solution_a_les_deux_profils()
    {
        var racine = RacineDepot();
        var launch = File.ReadAllText(Path.Combine(racine, "src", "Pharma.Cloud.Api", "Properties", "launchSettings.json"));
        using (var doc = JsonDocument.Parse(launch))
        {
            var profil = doc.RootElement.GetProperty("profiles").GetProperty("Pharma.Cloud.Api");
            Assert.Equal("Project", profil.GetProperty("commandName").GetString());
            Assert.False(profil.GetProperty("launchBrowser").GetBoolean());
            Assert.False(profil.TryGetProperty("applicationUrl", out _));      // ignorée : le central écoute sur Cloud:Adresse / Cloud:Port
            // Development et la page d'état de développement (127.0.0.1:5092), rien d'autre
            var variables = profil.GetProperty("environmentVariables").EnumerateObject().ToDictionary(v => v.Name, v => v.Value.GetString());
            Assert.Equal(2, variables.Count);
            Assert.Equal("Development", variables["ASPNETCORE_ENVIRONMENT"]);
            Assert.Equal("true", variables["Cloud__PageEtat"]);
        }
        // Seule exception : le chemin %PHARMA_CLOUD_DOSSIER% du certificat client (profil « Central (publication dev) », 2026-12-01),
        // un nom de dossier et non un secret
        Assert.DoesNotMatch(@"(?i)password|mot_de_passe|PHARMA_CLOUD|ConnectionStrings", launch.Replace("%PHARMA_CLOUD_DOSSIER%", "", StringComparison.Ordinal));
        using (var doc = JsonDocument.Parse(launch))
            foreach (var p in doc.RootElement.GetProperty("profiles").EnumerateObject())
                foreach (var v in p.Value.GetProperty("environmentVariables").EnumerateObject())
                    Assert.DoesNotMatch(@"(?i)mdp|password|secret|connexion", v.Name);

        using var sln = JsonDocument.Parse(File.ReadAllText(Path.Combine(racine, "PharmaOfficine.slnLaunch")));
        var profils = sln.RootElement.EnumerateArray().ToDictionary(p => p.GetProperty("Name").GetString()!, p => p.GetProperty("Projects"));
        Assert.True(profils.ContainsKey("API + Poste client"));
        Assert.True(profils.ContainsKey("API + Poste + Central"));
        var projets = profils["API + Poste + Central"].EnumerateArray().Select(p => p.GetProperty("Path").GetString()).ToList();
        // Ordre choisi par le titulaire dans Visual Studio (2026-11-22) : API locale, API du central, écrans du central, poste
        Assert.Equal(new[] { @"src\Pharma.Api\Pharma.Api.csproj", @"src\Pharma.Cloud.Api\Pharma.Cloud.Api.csproj", @"src\Pharma.Cloud.Web\Pharma.Cloud.Web.csproj",
            @"src\Pharma.Desktop\Pharma.Desktop.csproj" }, projets);
        // Lot S7.1 : écrans du central seuls avec le central (https://127.0.0.1:5094)
        Assert.Equal(new[] { @"src\Pharma.Cloud.Api\Pharma.Cloud.Api.csproj", @"src\Pharma.Cloud.Web\Pharma.Cloud.Web.csproj" },
            profils["Central + Écrans"].EnumerateArray().Select(p => p.GetProperty("Path").GetString()).ToList());
        var ecrans = File.ReadAllText(Path.Combine(racine, "src", "Pharma.Cloud.Web", "Properties", "launchSettings.json"));
        Assert.Contains("https://127.0.0.1:5094", ecrans);
        // Lancement depuis Visual Studio : le navigateur s'ouvre sur la page de connexion des écrans du central (2026-11-22)
        using (var docEcrans = JsonDocument.Parse(ecrans))
        {
            var profilEcrans = docEcrans.RootElement.GetProperty("profiles").GetProperty("Pharma.Cloud.Web");
            Assert.True(profilEcrans.GetProperty("launchBrowser").GetBoolean());
            Assert.Equal("connexion", profilEcrans.GetProperty("launchUrl").GetString());
            // 2026-12-14 : lien de première demande essayable en développement : page publique de la vitrine servie en https
            // (profil « Vitrine (dev réelle) », Vitrine:Public:HttpsDeveloppement) ; réglage du profil de lancement seulement, jamais en production
            Assert.Equal("https://localhost:5096/", profilEcrans.GetProperty("environmentVariables").GetProperty("Ecrans__AdresseDemande").GetString());
        }
        Assert.DoesNotMatch(@"(?i)password|mot_de_passe|PHARMA_CLOUD|ConnectionStrings", ecrans);
        Assert.Equal(new[] { @"src\Pharma.Api\Pharma.Api.csproj", @"src\Pharma.Desktop\Pharma.Desktop.csproj" },
            profils["API + Poste client"].EnumerateArray().Select(p => p.GetProperty("Path").GetString()).ToList());
    }

    /// <summary>
    /// 2026-12-15 : service patient pour la vitrine « Vitrine (dev réelle) » (https://localhost:5096) : premières demandes ouvertes et
    /// origine https de la vitrine. Réglages du profil de lancement seulement : en production, Patient:Ouvert et Patient:Demandes:Ouvertes restent fermés.
    /// </summary>
    [Fact]
    public void Le_profil_Qarib_dev_reelle_ouvre_les_demandes_pour_la_vitrine_https()
    {
        var racine = RacineDepot();
        var texte = File.ReadAllText(Path.Combine(racine, "src", "Pharma.Patient", "Properties", "launchSettings.json"));
        using var doc = JsonDocument.Parse(texte);
        var profil = doc.RootElement.GetProperty("profiles").GetProperty("Qarib (dev réelle)");
        Assert.Equal("http://localhost:5098", profil.GetProperty("applicationUrl").GetString());
        var env = profil.GetProperty("environmentVariables");
        Assert.Equal("Development", env.GetProperty("ASPNETCORE_ENVIRONMENT").GetString());
        Assert.Equal("true", env.GetProperty("Patient__Ouvert").GetString());
        Assert.Equal("true", env.GetProperty("Patient__Demandes__Ouvertes").GetString());
        Assert.Equal("https://localhost:5096", env.GetProperty("Patient__OriginesAutorisees__0").GetString());
        Assert.DoesNotMatch(@"(?i)password|mot_de_passe|ConnectionStrings", texte);

        // La vitrine « dev réelle » renvoie /api/patient/ au service patient sur 5098 (adresse par défaut de Vitrine:PatientEssaiAdresse)
        using var vitrine = JsonDocument.Parse(File.ReadAllText(Path.Combine(racine, "src", "Pharma.Vitrine", "Properties", "launchSettings.json")));
        var v = vitrine.RootElement.GetProperty("profiles").GetProperty("Vitrine (dev réelle)");
        Assert.Equal("https://localhost:5096", v.GetProperty("applicationUrl").GetString());
        Assert.Equal("reel", v.GetProperty("environmentVariables").GetProperty("Vitrine__PatientEssai").GetString());
        Assert.Contains("\"http://127.0.0.1:5098\"", File.ReadAllText(Path.Combine(racine, "src", "Pharma.Vitrine", "OptionsVitrine.cs")));

        // La configuration de démarrage multiple « dev réelle » lance aussi le service patient avec ce profil
        using var lancement = JsonDocument.Parse(File.ReadAllText(Path.Combine(racine, "PharmaOfficine.slnLaunch")));
        var config = lancement.RootElement.EnumerateArray().Single(c => c.GetProperty("Name").GetString() == "API + Poste + Central + Vitrine (dev réelle)");
        Assert.Contains(config.GetProperty("Projects").EnumerateArray(), p =>
            p.GetProperty("Path").GetString() == @"src\Pharma.Patient\Pharma.Patient.csproj" && p.GetProperty("DebugTarget").GetString() == "Qarib (dev réelle)");

        // Les fichiers livrés gardent les deux verrous fermés
        foreach (var f in Directory.GetFiles(Path.Combine(racine, "src", "Pharma.Patient"), "appsettings*.json"))
            Assert.DoesNotMatch(@"""Ouvertes""\s*:\s*true", File.ReadAllText(f));
    }

    [Fact]
    public void Les_documents_sont_relies()
    {
        var guide = File.ReadAllText(Path.Combine(RacineDepot(), "docs", "poste-de-developpement.md"));
        Assert.Contains("Lancer API + Poste + Central dans Visual Studio", guide);
        foreach (var mot in new[] { @"scripts\dev\preparer_central_vs.ps1", "-Preparer", "-Activer", "-Etat", "-Retirer", "API + Poste + Central", "pharma_cloud_dev_vs", "https://127.0.0.1:5090/" })
            Assert.Contains(mot, guide);
        Assert.Contains("preparer_central_vs.ps1", File.ReadAllText(Path.Combine(RacineDepot(), "docs", "essai-cloud-officine.md")));
    }
}
