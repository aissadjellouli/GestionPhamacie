<#
.SYNOPSIS
    Installe ou met à jour le service Windows « Tracodex Qarib » (Pharma.Vitrine, vitrine publique), avec un compte sans droit d'administrateur.

.DESCRIPTION
    Lot « service » de Tracodex Qarib (2026-12-01). Pharma.Vitrine appelle UseWindowsService : il se lance comme service Windows, et reste
    lançable en console. Ce script, à lancer en administrateur sur la machine de la vitrine (jamais sur le serveur central) :
      1. contrôle le dossier de publication (« dotnet publish src\Pharma.Vitrine -c Release -o <dossier> » : Pharma.Vitrine.exe et wwwroot) ;
      2. première installation : copie l'application dans -DossierInstallation, crée le dossier des données et celui des journaux, pose les
         droits, crée le service (démarrage automatique, redémarrage après une panne), compte virtuel « NT SERVICE\<nom du service> » ;
         mise à jour (le service existe) : arrête le service, garde une copie de la version précédente (-DossierInstallation + « .precedent »),
         remplace les fichiers de l'application sans toucher au dossier des données ni à appsettings.Production.json, puis redémarre ;
      3. crée appsettings.Production.json SEULEMENT s'il n'existe pas, avec Vitrine:Dossier, Journaux:Dossier et « Ouverte = false »
         (jamais écrasé : c'est le fichier de réglages de l'administrateur : ClesPubliques, Ingestion, Public, ProxysDeConfiance…) ;
      4. contrôle le port public (/api/v1/etat) après le démarrage.
    Droits : le compte du service lit l'application (jamais d'écriture), modifie le dossier des données et celui des journaux ; l'héritage est
    coupé sur les deux dossiers (administrateurs et compte système, plus le compte du service) ; aucun autre compte n'y accède.
    AUCUN SECRET dans ce script, dans ses paramètres ni dans les fichiers qu'il écrit : le mot de passe du certificat TLS du port d'ingestion
    (variable TRACODEX_VITRINE_CERTIFICAT_MDP, nom réglable par Vitrine:Ingestion:VariableMotDePasse) est posé par l'administrateur dans
    l'environnement du service (variable machine, ou valeur « Environment » du service dans le registre), jamais dans un fichier. Le script
    avertit si la variable machine est absente et ne l'affiche jamais.
    -Retirer arrête et supprime le service ; l'application, les données et les journaux ne sont PAS effacés.
    -WhatIf montre toutes les actions sans rien faire. Un échec arrête le script (code 1) ; pour une mise à jour, la version précédente reste
    dans le dossier « .precedent » (retour arrière : arrêter le service, recopier ce dossier sur l'installation, démarrer).
    Le service reste FERMÉ au public tant que Vitrine:Ouverte est à false (docs\vitrine-exploitation.md, § 10.5).
    Linux : pas de script ; unité systemd d'exemple dans docs\vitrine-exploitation.md, § 10.3 bis.

.PARAMETER DossierPublication
    Dossier produit par « dotnet publish » (obligatoire sauf avec -Retirer). Doit contenir Pharma.Vitrine.exe et wwwroot\index.html.

.PARAMETER DossierInstallation
    Dossier de l'application (défaut : C:\Program Files\Tracodex\Qarib).

.PARAMETER DossierDonnees
    Dossier des instantanés reçus (Vitrine:Dossier ; défaut : C:\ProgramData\Tracodex\Qarib). Écrit par le compte du service seulement.

.PARAMETER DossierJournaux
    Dossier des journaux (Journaux:Dossier ; défaut : <lecteur du système>\Logs\Tracodex\Vitrine).

.PARAMETER NomService
    Nom du service Windows (défaut : « Tracodex Qarib », celui de ServeurVitrine.NomService). Le compte virtuel est « NT SERVICE\<ce nom> ».

.PARAMETER PortPublic
    Port public contrôlé après le démarrage (défaut : 5096, celui de Vitrine:Public:Port ; à adapter si réglé autrement).

.PARAMETER Retirer
    Arrête et supprime le service ; ne touche ni à l'application, ni aux données, ni aux journaux.

.PARAMETER SansDemarrage
    Ne démarre pas le service après l'installation (réglages à poser d'abord : ClesPubliques, certificat TLS…).

.EXAMPLE
    .\scripts\mep\installer_vitrine_service.ps1 -DossierPublication D:\livraison\vitrine -WhatIf
    .\scripts\mep\installer_vitrine_service.ps1 -DossierPublication D:\livraison\vitrine -SansDemarrage
    .\scripts\mep\installer_vitrine_service.ps1 -Retirer -WhatIf
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [string]$DossierPublication = "",
    [string]$DossierInstallation = "C:\Program Files\Tracodex\Qarib",
    [string]$DossierDonnees = "C:\ProgramData\Tracodex\Qarib",
    [string]$DossierJournaux = "",
    [string]$NomService = "Tracodex Qarib",
    [int]$PortPublic = 5096,
    [switch]$Retirer,
    [switch]$SansDemarrage
)

$ErrorActionPreference = "Stop"
if (-not $DossierJournaux) { $DossierJournaux = Join-Path $env:SystemDrive "Logs\Tracodex\Vitrine" }
$compte = "NT SERVICE\$NomService"
$exe = Join-Path $DossierInstallation "Pharma.Vitrine.exe"

function Etape([string]$t) { Write-Host ""; Write-Host "== $t" -ForegroundColor Cyan }
function Ok([string]$t) { Write-Host "   [OK] $t" -ForegroundColor Green }
function Avert([string]$t) { Write-Host "   [ATTENTION] $t" -ForegroundColor Yellow }
function Echec([string]$t) { throw $t }

function Executer-Sc([string[]]$Arguments) {
    $sortie = & sc.exe @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) { Echec ("sc.exe " + ($Arguments -join ' ') + " a échoué (code $LASTEXITCODE) : " + ($sortie -join ' ')) }
}

function Poser-Droits([string]$Dossier, [string]$Droit) {
    # Héritage coupé : administrateurs et système en contrôle total, compte du service avec le droit demandé, personne d'autre
    & icacls.exe $Dossier /inheritance:r /grant:r "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-18:(OI)(CI)F" "${compte}:(OI)(CI)$Droit" | Out-Null
    if ($LASTEXITCODE -ne 0) { Echec "icacls a échoué sur $Dossier (code $LASTEXITCODE)." }
}

try {
    if (-not $WhatIfPreference) {
        $admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
        if (-not $admin) { Echec "À lancer en administrateur." }
    }
    $service = Get-Service -Name $NomService -ErrorAction SilentlyContinue

    if ($Retirer) {
        Etape "Retrait du service « $NomService »"
        if (-not $service) { Ok "Le service n'existe pas : rien à faire."; exit 0 }
        if ($PSCmdlet.ShouldProcess($NomService, "arrêter et supprimer le service (application, données et journaux conservés)")) {
            if ($service.Status -ne 'Stopped') { Stop-Service -Name $NomService -Force; $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60)) }
            Executer-Sc @("delete", $NomService)
            Ok "Service supprimé. $DossierInstallation, $DossierDonnees et $DossierJournaux sont conservés."
        }
        exit 0
    }

    Etape "Contrôle du dossier de publication"
    if (-not $DossierPublication) { Echec "Préciser -DossierPublication (résultat de « dotnet publish src\Pharma.Vitrine -c Release -o <dossier> »)." }
    if (-not (Test-Path -LiteralPath (Join-Path $DossierPublication "Pharma.Vitrine.exe"))) { Echec "Pharma.Vitrine.exe introuvable dans $DossierPublication (publier avec dotnet publish, pas dotnet build)." }
    if (-not (Test-Path -LiteralPath (Join-Path $DossierPublication "wwwroot\index.html"))) { Echec "wwwroot\index.html introuvable dans $DossierPublication : « dotnet build » ne copie pas wwwroot, utiliser « dotnet publish »." }
    Ok "Publication reconnue : $DossierPublication"
    if ($DossierDonnees.TrimEnd('\') -eq $DossierInstallation.TrimEnd('\') -or $DossierDonnees.StartsWith($DossierInstallation.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
        Echec "Le dossier des données ne doit pas être dans le dossier de l'application (une mise à jour remplace ce dernier)."
    }

    $miseAJour = [bool]$service
    if ($miseAJour) {
        Etape "Mise à jour du service existant « $NomService »"
        if ($PSCmdlet.ShouldProcess($NomService, "arrêter le service")) {
            if ($service.Status -ne 'Stopped') { Stop-Service -Name $NomService -Force; $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60)) }
            Ok "Service arrêté."
        }
        $precedent = $DossierInstallation.TrimEnd('\') + ".precedent"
        if ((Test-Path -LiteralPath $DossierInstallation) -and $PSCmdlet.ShouldProcess($precedent, "copier la version précédente (remplace la copie plus ancienne)")) {
            if (Test-Path -LiteralPath $precedent) { Remove-Item -LiteralPath $precedent -Recurse -Force }
            Copy-Item -LiteralPath $DossierInstallation -Destination $precedent -Recurse
            Ok "Version précédente gardée : $precedent"
        }
    }
    else {
        Etape "Première installation"
    }

    Etape "Copie de l'application"
    if ($PSCmdlet.ShouldProcess($DossierInstallation, "copier l'application (appsettings.Production.json conservé)")) {
        New-Item -ItemType Directory -Force -Path $DossierInstallation | Out-Null
        # /MIR remplace tout sauf les fichiers exclus ; le fichier de réglages de l'administrateur n'est ni écrasé ni supprimé
        & robocopy.exe $DossierPublication $DossierInstallation /MIR /XF "appsettings.Production.json" /NFL /NDL /NJH /NJS /NP | Out-Null
        if ($LASTEXITCODE -ge 8) { Echec "robocopy a échoué (code $LASTEXITCODE)." }
        Ok "Application copiée."
    }

    Etape "Dossiers des données et des journaux"
    foreach ($d in $DossierDonnees, $DossierJournaux) {
        if ($PSCmdlet.ShouldProcess($d, "créer s'il manque")) { New-Item -ItemType Directory -Force -Path $d | Out-Null }
    }

    if (-not $miseAJour) {
        Etape "Création du service « $NomService »"
        if ($PSCmdlet.ShouldProcess($NomService, "créer le service sous le compte $compte (démarrage automatique)")) {
            Executer-Sc @("create", $NomService, "binPath=", "`"$exe`"", "start=", "auto", "obj=", $compte, "DisplayName=", $NomService)
            Executer-Sc @("description", $NomService, "Tracodex Qarib : vitrine publique (annuaire des pharmacies et gardes), lecture seule.")
            # Redémarrage après une panne : deux fois, après 1 minute (compteur remis à zéro après un jour)
            Executer-Sc @("failure", $NomService, "reset=", "86400", "actions=", "restart/60000/restart/60000")
            Ok "Service créé (compte virtuel, sans mot de passe)."
        }
    }

    Etape "Droits des dossiers (compte $compte)"
    if ($PSCmdlet.ShouldProcess($DossierInstallation, "lecture et exécution pour le compte du service")) { Poser-Droits $DossierInstallation "RX" }
    foreach ($d in $DossierDonnees, $DossierJournaux) {
        if ($PSCmdlet.ShouldProcess($d, "modification pour le compte du service, administrateurs et système seulement")) { Poser-Droits $d "M" }
    }
    Ok "Droits posés (héritage coupé)."

    $reglages = Join-Path $DossierInstallation "appsettings.Production.json"
    if (-not (Test-Path -LiteralPath $reglages)) {
        if ($PSCmdlet.ShouldProcess($reglages, "créer le fichier de réglages de base (Dossier, Journaux ; Ouverte = false)")) {
            $contenu = [ordered]@{ Vitrine = [ordered]@{ Ouverte = $false; Dossier = $DossierDonnees }; Journaux = [ordered]@{ Dossier = $DossierJournaux } } | ConvertTo-Json -Depth 4
            [System.IO.File]::WriteAllText($reglages, $contenu, (New-Object System.Text.UTF8Encoding($false)))
            Avert "Réglages à compléter dans $reglages : Vitrine:ClesPubliques, Vitrine:Ingestion (EmpreintesClients, CertificatServeur), Vitrine:Public:UrlPublique, ProxysDeConfiance. Aucun secret dans ce fichier."
        }
    }
    else { Ok "appsettings.Production.json conservé tel quel." }

    if (-not [Environment]::GetEnvironmentVariable("TRACODEX_VITRINE_CERTIFICAT_MDP", "Machine")) {
        Avert "Variable machine TRACODEX_VITRINE_CERTIFICAT_MDP absente (mot de passe du certificat TLS d'ingestion) : à poser par l'administrateur, ou dans l'environnement du service, si le port d'ingestion est utilisé. Jamais dans un fichier."
    }

    if ($SansDemarrage) { Avert "Service non démarré (-SansDemarrage) : poser les réglages, puis « Start-Service '$NomService' »."; exit 0 }

    Etape "Démarrage et contrôle"
    if ($PSCmdlet.ShouldProcess($NomService, "démarrer le service et contrôler http://127.0.0.1:$PortPublic/api/v1/etat")) {
        Start-Service -Name $NomService
        (Get-Service -Name $NomService).WaitForStatus('Running', [TimeSpan]::FromSeconds(60))
        $etat = $null
        for ($i = 0; $i -lt 15 -and -not $etat; $i++) {
            try { $etat = Invoke-RestMethod -Uri "http://127.0.0.1:$PortPublic/api/v1/etat" -TimeoutSec 5 } catch { Start-Sleep -Seconds 2 }
        }
        if ($etat) { Ok "Service démarré ; état public : $($etat.etat)." }
        else { Echec "Service démarré mais /api/v1/etat ne répond pas sur le port $PortPublic : lire le journal du service ($DossierJournaux) et vérifier Vitrine:Public:Port." }
    }
}
catch {
    Write-Host "ÉCHEC : $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
