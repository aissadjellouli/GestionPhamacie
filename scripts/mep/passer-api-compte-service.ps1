<#
.SYNOPSIS
    Fait tourner l'API sous un compte de service virtuel (« NT SERVICE\<nom du service> ») au lieu de LocalSystem, avec les droits qu'il lui faut.

.DESCRIPTION
    Revue de sécurité du 2026-11-29 (M1). LocalSystem peut tout faire sur le PC : une faille de l'API devient une prise de contrôle du serveur. Un
    compte de service virtuel n'a de droits que ceux qu'on lui donne, sans mot de passe à gérer. Ce script :
      1. donne au compte le droit de MODIFIER les dossiers de données (C:\ProgramData\PharmaOfficine, dont GED, secrets, sauvegardes) et des journaux
         (C:\Logs\PharmaOfficine\Api, via creer_dossier_journaux.ps1) ; les fichiers de secrets déjà là (droits protégés) reçoivent aussi ce droit ;
      2. donne le même droit aux dossiers supplémentaires demandés (-DossiersEnPlus : dossier GED ou de sauvegardes réglés ailleurs, export CHIFA…) ;
      3. règle le service sur ce compte (sc.exe config … obj=) ;
      4. avec -Redemarrer : redémarre le service et contrôle /api/healthcheck.
    -Annuler remet LocalSystem (retour arrière immédiat, aucun droit retiré).

    À vérifier AVANT de basculer un serveur en production, après le redémarrage :
      - Administration › Mon offre : la clé de CE serveur (clé machine du fournisseur de chiffrement, droits système et administrateurs seulement
        à sa création) doit rester lisible. Si l'écran ne la trouve plus, lancer -Annuler et faire ajuster les droits de la clé avant de réessayer ;
      - une sauvegarde manuelle, l'écriture d'un document dans la GED, l'envoi de la synchronisation ;
      - le dossier d'export CHIFA et les dossiers partagés en réseau (le compte virtuel y est vu sous le nom du PC, « <PC>$ » : adapter les partages).
    Les secrets du serveur (fichier protégé) se lisent par DPAPI machine : aucun changement.
    À lancer en administrateur ; -WhatIf montre sans rien faire. Voir docs\mise-en-production.md (« Compte du service »).

.PARAMETER ServiceApi
    Nom du service de l'API (défaut : « PharmaOfficine API »). Le compte virtuel est « NT SERVICE\<ce nom> ».

.PARAMETER DossierDonnees
    Racine des données (défaut : C:\ProgramData\PharmaOfficine).

.PARAMETER DossiersEnPlus
    Autres dossiers où l'API écrit (Ged:Dossier, Sauvegardes, Chifa:DossierExport…), s'ils ne sont pas sous la racine des données.

.PARAMETER Redemarrer
    Redémarre le service après le changement de compte et contrôle /api/healthcheck.

.PARAMETER Annuler
    Remet le service sur LocalSystem.

.EXAMPLE
    .\scripts\mep\passer-api-compte-service.ps1 -WhatIf
    .\scripts\mep\passer-api-compte-service.ps1 -DossiersEnPlus "D:\GED","D:\Sauvegardes" -Redemarrer
    .\scripts\mep\passer-api-compte-service.ps1 -Annuler -Redemarrer
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [string]$ServiceApi = "PharmaOfficine API",
    [string]$DossierDonnees = "C:\ProgramData\PharmaOfficine",
    [string[]]$DossiersEnPlus = @(),
    [switch]$Redemarrer,
    [switch]$Annuler
)

$ErrorActionPreference = "Stop"
$identite = [Security.Principal.WindowsIdentity]::GetCurrent()
$administrateur = (New-Object Security.Principal.WindowsPrincipal $identite).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $administrateur -and -not $WhatIfPreference) { throw "À lancer dans une fenêtre PowerShell ouverte en administrateur." }
if (-not (Get-Service $ServiceApi -ErrorAction SilentlyContinue)) { throw "Service « $ServiceApi » introuvable : le créer d'abord (docs\mise-en-production.md)." }

$compte = "NT SERVICE\$ServiceApi"

function Test-Healthcheck {
    for ($i = 0; $i -lt 30; $i++) {
        Start-Sleep -Seconds 2
        foreach ($url in "https://localhost:5443/api/healthcheck", "http://localhost:5080/api/healthcheck") {
            try { return (Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 3).StatusCode } catch { }
        }
    }
    return $null
}

function Restart-ApiService {
    if (-not $Redemarrer) { Write-Host "Redémarrer le service « $ServiceApi » (officine fermée) pour que le changement s'applique." -ForegroundColor Yellow; return }
    Restart-Service $ServiceApi
    $etat = Test-Healthcheck
    if ($etat) { Write-Host "API redémarrée : /api/healthcheck répond ($etat)." -ForegroundColor Green }
    else { Write-Warning "L'API ne répond pas : voir son journal (C:\Logs\PharmaOfficine\Api), puis -Annuler si besoin." }
}

if ($Annuler) {
    if ($PSCmdlet.ShouldProcess($ServiceApi, "remettre le compte LocalSystem")) {
        & sc.exe config $ServiceApi obj= "LocalSystem" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "sc.exe config a échoué (code $LASTEXITCODE)." }
        Write-Host "Service « $ServiceApi » : compte LocalSystem remis." -ForegroundColor Green
        Restart-ApiService
    }
    return
}

Write-Host ""
Write-Host "== Compte du service : $compte" -ForegroundColor Cyan

function Grant-Modification([string]$Dossier) {
    if (-not $PSCmdlet.ShouldProcess($Dossier, "donner le droit de modification à $compte")) { return }
    New-Item -ItemType Directory -Force -Path $Dossier | Out-Null
    # /T : les fichiers déjà présents, dont ceux à droits protégés (secrets), reçoivent aussi le droit ; /C : continue si un fichier est verrouillé
    $sortie = & icacls.exe $Dossier /grant "${compte}:(OI)(CI)M" /T /C /Q
    if ($LASTEXITCODE -ne 0) { throw "Droits non réglés sur $Dossier (icacls, code $LASTEXITCODE) : $($sortie -join ' ')" }
    Write-Host "   [OK] $Dossier"
}

# Le compte virtuel est connu de Windows dès que le service existe ; les droits sont posés avant le changement de compte (aucune coupure)
Grant-Modification $DossierDonnees
foreach ($d in $DossiersEnPlus) { Grant-Modification $d }

$journaux = Join-Path $PSScriptRoot "creer_dossier_journaux.ps1"
if ($PSCmdlet.ShouldProcess("C:\Logs\PharmaOfficine\Api", "droits des journaux pour $compte")) {
    & $journaux -Roles Api -CompteService $compte
}

if ($PSCmdlet.ShouldProcess($ServiceApi, "régler le service sur $compte")) {
    & sc.exe config $ServiceApi obj= $compte | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe config a échoué (code $LASTEXITCODE) : le compte $compte n'a pas été appliqué." }
    Write-Host "Service « $ServiceApi » : compte $compte." -ForegroundColor Green
    Write-Warning "Contrôler Administration › Mon offre (clé de ce serveur), une sauvegarde manuelle et la GED. Retour arrière : -Annuler."
    Restart-ApiService
}
