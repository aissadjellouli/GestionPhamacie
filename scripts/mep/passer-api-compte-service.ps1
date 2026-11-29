<#
.SYNOPSIS
    Fait tourner l'API sous un compte de service virtuel (« NT SERVICE\<nom du service> ») au lieu de LocalSystem, avec les droits qu'il lui faut.

.DESCRIPTION
    Revue de sécurité du 2026-11-29 (M1). LocalSystem peut tout faire sur le PC : une faille de l'API devient une prise de contrôle du serveur. Un
    compte de service virtuel n'a de droits que ceux qu'on lui donne, sans mot de passe à gérer. Ce script :
      1. donne au compte le droit de MODIFIER les dossiers de données (C:\ProgramData\PharmaOfficine, dont GED, secrets, sauvegardes) et des journaux
         (C:\Logs\PharmaOfficine\Api, via creer_dossier_journaux.ps1) ; les fichiers de secrets déjà là (droits protégés) reçoivent aussi ce droit ;
      2. donne le même droit aux dossiers supplémentaires demandés (-DossiersEnPlus : dossier GED ou de sauvegardes réglés ailleurs, export CHIFA…) ;
      3. donne au compte le droit de LECTURE seule (jamais d'écriture) sur le fichier de la clé de CE serveur pour l'offre (décision du titulaire
         du 2026-11-29) : clé CNG de machine « PharmaOfficine-Serveur » (CleServeurCng.Nom, src\Pharma.Infrastructure\Offre\CleServeur.cs), créée par
         « Pharma.Api.exe --creer-cle-serveur » avec les droits système et administrateurs seulement. Windows range une clé de machine dans un
         fichier de C:\ProgramData\Microsoft\Crypto\Keys (fournisseur logiciel) ou PCPKSP (TPM), nommé par un condensé : le script le retrouve
         en cherchant le nom de la clé DANS ces fichiers (lecture seule, aucune valeur affichée) et ne pose le droit que sur ce(s) fichier(s) ;
      4. règle le service sur ce compte (sc.exe config … obj=) ;
      5. avec -Redemarrer : redémarre le service et contrôle /api/healthcheck.
    -Annuler remet LocalSystem (retour arrière immédiat) et RETIRE le droit de lecture donné sur le fichier de la clé de l'offre ; les droits de
    modification des dossiers de données ne sont pas retirés.

    À vérifier AVANT de basculer un serveur en production, après le redémarrage :
      - Administration › Mon offre : la clé de CE serveur doit rester lisible (offre reconnue, empreinte affichée). Le fichier de la clé est
        seulement l'un des deux contrôles de Windows : la clé porte aussi son propre descripteur de sécurité (système et administrateurs, posé à la
        création), qui peut refuser le compte virtuel même avec le droit de lecture du fichier. Si l'écran ne la trouve plus, lancer -Annuler ;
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
    Remet le service sur LocalSystem et retire le droit de lecture donné sur le fichier de la clé de l'offre.

.PARAMETER NomCleOffre
    Nom de la clé CNG de ce serveur pour l'offre (défaut : « PharmaOfficine-Serveur », CleServeurCng.Nom).

.PARAMETER DossiersCles
    Dossiers où Windows range les clés de machine (défaut : Crypto\Keys et Crypto\PCPKSP de C:\ProgramData\Microsoft).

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
    [switch]$Annuler,
    [string]$NomCleOffre = "PharmaOfficine-Serveur",
    [string[]]$DossiersCles = @("$env:ProgramData\Microsoft\Crypto\Keys", "$env:ProgramData\Microsoft\Crypto\PCPKSP")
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

# Fichier(s) de la clé de CE serveur pour l'offre : ceux des dossiers de clés de machine qui contiennent le nom de la clé (ASCII ou UTF-16).
# Lecture seule des fichiers, rien n'est affiché de leur contenu. Aucun fichier trouvé : liste vide (la clé n'est pas encore créée, ou son
# fichier ne porte pas son nom en clair : le droit est alors à régler à la main, voir docs\mise-en-production.md, « Compte du service »).
function Find-FichiersCleOffre {
    $latin1 = [Text.Encoding]::GetEncoding(28591)
    $motifs = @($latin1.GetString([Text.Encoding]::ASCII.GetBytes($NomCleOffre)), $latin1.GetString([Text.Encoding]::Unicode.GetBytes($NomCleOffre)))
    foreach ($dossier in $DossiersCles) {
        if (-not (Test-Path $dossier)) { continue }
        foreach ($f in Get-ChildItem $dossier -Recurse -File -Force -ErrorAction SilentlyContinue) {
            if ($f.Length -gt 1MB) { continue }
            try { $texte = $latin1.GetString([IO.File]::ReadAllBytes($f.FullName)) } catch { continue }
            foreach ($m in $motifs) { if ($texte.Contains($m)) { $f.FullName; break } }
        }
    }
}

# Droit de LECTURE seule du compte du service sur le fichier de la clé de l'offre (jamais d'écriture) ; retiré par -Annuler
function Grant-LectureCleOffre {
    $fichiers = @(Find-FichiersCleOffre)
    if ($fichiers.Count -eq 0) {
        Write-Warning "Fichier de la clé de l'offre (« $NomCleOffre ») introuvable dans $($DossiersCles -join ', ') : clé non créée sur ce PC (Pharma.Api.exe --creer-cle-serveur) ou fichier non identifiable. Aucun droit posé ; contrôler Administration › Mon offre après le changement de compte."
        return
    }
    foreach ($f in $fichiers) {
        if (-not $PSCmdlet.ShouldProcess($f, "donner le droit de LECTURE seule à $compte")) { continue }
        $sortie = & icacls.exe $f /grant "${compte}:(R)" /C /Q
        if ($LASTEXITCODE -ne 0) { throw "Droit de lecture non posé sur la clé de l'offre (icacls, code $LASTEXITCODE) : $($sortie -join ' ')" }
        Write-Host "   [OK] lecture seule de la clé de l'offre : $f"
    }
}

function Revoke-LectureCleOffre {
    $fichiers = @(Find-FichiersCleOffre)
    if ($fichiers.Count -eq 0) { Write-Warning "Fichier de la clé de l'offre introuvable : aucun droit à retirer (contrôler à la main si le droit avait été posé)."; return }
    foreach ($f in $fichiers) {
        if (-not $PSCmdlet.ShouldProcess($f, "retirer le droit de lecture de $compte")) { continue }
        $sortie = & icacls.exe $f /remove:g $compte /C /Q
        if ($LASTEXITCODE -ne 0) { throw "Droit de lecture non retiré sur la clé de l'offre (icacls, code $LASTEXITCODE) : $($sortie -join ' ')" }
        Write-Host "   [OK] droit de lecture de la clé de l'offre retiré : $f"
    }
}

if ($Annuler) {
    if ($PSCmdlet.ShouldProcess($ServiceApi, "remettre le compte LocalSystem")) {
        & sc.exe config $ServiceApi obj= "LocalSystem" | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "sc.exe config a échoué (code $LASTEXITCODE)." }
        Write-Host "Service « $ServiceApi » : compte LocalSystem remis." -ForegroundColor Green
        Revoke-LectureCleOffre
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

# Clé de CE serveur pour l'offre : lecture seule (décision du 2026-11-29), posée avant le changement de compte (aucune coupure)
Grant-LectureCleOffre

if ($PSCmdlet.ShouldProcess($ServiceApi, "régler le service sur $compte")) {
    & sc.exe config $ServiceApi obj= $compte | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "sc.exe config a échoué (code $LASTEXITCODE) : le compte $compte n'a pas été appliqué." }
    Write-Host "Service « $ServiceApi » : compte $compte." -ForegroundColor Green
    Write-Warning "Contrôler Administration › Mon offre (clé de ce serveur), une sauvegarde manuelle et la GED. Retour arrière : -Annuler."
    Restart-ApiService
}
