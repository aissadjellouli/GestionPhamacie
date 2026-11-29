<#
.SYNOPSIS
    Déplace la clé des jetons (Jwt__Cle), la clé entre serveurs (InterServeurs__Cle, si elle existe en variable) et la chaîne de connexion
    (ConnectionStrings__Pharmacie) des variables d'environnement « machine » vers le fichier protégé des secrets du serveur, puis retire ces variables.

.DESCRIPTION
    Revue de sécurité du 2026-11-29 (E1). Une variable d'environnement « machine » est lisible par tout compte du PC (une simple commande suffit) :
    le mot de passe de la base et la clé qui signe les connexions n'ont rien à y faire. Elles vont dans C:\ProgramData\PharmaOfficine\secrets-serveur.dat :
    fichier protégé par DPAPI (portée machine), droits limités au système, aux administrateurs et, si on le donne, au compte du service de l'API.
    L'API le lit au démarrage ; une variable d'environnement encore présente reste lue (avec un avertissement au journal) : rien ne casse si ce
    script n'a pas encore été lancé sur un PC.

    Étapes (à lancer en administrateur, sur le PC serveur, idéalement hors des heures d'ouverture : l'API est redémarrée avec -Redemarrer) :
      1. contrôle : l'API est présente ; les variables machine à déplacer sont listées (leurs NOMS seulement, jamais leurs valeurs) ;
      2. « Pharma.Api.exe --migrer-secrets » copie les valeurs dans le fichier protégé ;
      3. « Pharma.Api.exe --verifier-secrets » relit le fichier (présence, longueur de la clé, base visée ; jamais une valeur) ;
      4. SEULEMENT si le contrôle réussit : les variables machine sont retirées ;
      5. avec -Redemarrer : le service de l'API est redémarré et /api/healthcheck contrôlé.
    Sans -Redemarrer, le service garde en mémoire les valeurs d'avant jusqu'à son prochain redémarrage (rien ne change pour les postes).

    Retour arrière : remettre les variables machine (valeurs du coffre) suffit, l'API les relit et elles l'emportent sur le fichier.
    Le fichier n'est jamais supprimé par ce script.

    Clé entre serveurs (InterServeurs__Cle, décision du 2026-11-29) : secret distinct de la clé des jetons, qui signe les échanges entre les deux
    serveurs ; elle n'est jamais obligatoire ici. Absente (cas normal d'un poste installé avant cette décision), elle se pose avec
    « Pharma.Api.exe --definir-secret InterServeurs:Cle » sur les DEUX serveurs (même valeur, scripts\second-serveur\initialiser-second-serveur.ps1) ;
    jusque-là la signature reste dérivée de la clé des jetons, avec un avertissement au journal.

    Même opération sur le 2e serveur : lancer ce script sur chaque PC serveur. Ce PC ne doit avoir AUCUNE session Windows d'employé (DPAPI en
    portée machine ne distingue pas les comptes Windows locaux : voir docs/mise-en-production.md, « Secrets du serveur »).

.PARAMETER DossierApi
    Dossier de l'API (défaut : C:\Program Files\PharmaOfficine\Api).

.PARAMETER ServiceApi
    Nom du service Windows de l'API (défaut : « PharmaOfficine API »).

.PARAMETER CompteService
    Compte Windows du service s'il n'est pas LocalSystem (ex. « NT SERVICE\PharmaOfficine API », voir passer-api-compte-service.ps1) : il reçoit la
    lecture du fichier.

.PARAMETER Redemarrer
    Redémarre le service de l'API à la fin et contrôle /api/healthcheck.

.EXAMPLE
    .\scripts\mep\migrer-secrets-serveur.ps1 -WhatIf
    .\scripts\mep\migrer-secrets-serveur.ps1 -Redemarrer
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [string]$DossierApi = "C:\Program Files\PharmaOfficine\Api",
    [string]$ServiceApi = "PharmaOfficine API",
    [string]$CompteService = "",
    [switch]$Redemarrer
)

$ErrorActionPreference = "Stop"
$identite = [Security.Principal.WindowsIdentity]::GetCurrent()
$administrateur = (New-Object Security.Principal.WindowsPrincipal $identite).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $administrateur -and -not $WhatIfPreference) { throw "À lancer dans une fenêtre PowerShell ouverte en administrateur." }

$exe = Join-Path $DossierApi "Pharma.Api.exe"
if (-not (Test-Path $exe)) { throw "API introuvable ($exe) : indiquer -DossierApi." }
$variables = @("Jwt__Cle", "InterServeurs__Cle", "ConnectionStrings__Pharmacie")

Write-Host ""
Write-Host "== Secrets du serveur : variables machine vers le fichier protégé" -ForegroundColor Cyan
$presentes = @($variables | Where-Object { [Environment]::GetEnvironmentVariable($_, "Machine") })
foreach ($v in $variables) { Write-Host ("   {0,-32} {1}" -f $v, $(if ($v -in $presentes) { "variable machine présente" } else { "absente" })) }

$argumentsMigration = @("--migrer-secrets")
if ($CompteService) { $argumentsMigration += @("--compte-service", $CompteService) }

if ($presentes.Count -eq 0) {
    Write-Host "Aucune variable machine à déplacer. Contrôle du fichier :" -ForegroundColor Yellow
    & $exe --verifier-secrets
    if ($LASTEXITCODE -ne 0) { throw "Le fichier des secrets est incomplet : saisir les secrets manquants avec « Pharma.Api.exe --definir-secret Jwt:Cle » (valeur sur l'entrée standard). La clé entre serveurs (InterServeurs:Cle) est facultative pendant la transition." }
    return
}

if ($PSCmdlet.ShouldProcess("ce PC", "copier $($presentes -join ', ') dans le fichier protégé, puis retirer les variables machine")) {
    & $exe @argumentsMigration
    if ($LASTEXITCODE -ne 0) { throw "Migration refusée (code $LASTEXITCODE) : les variables machine n'ont pas été touchées." }
    & $exe --verifier-secrets
    if ($LASTEXITCODE -ne 0) { throw "Le fichier des secrets ne passe pas le contrôle : les variables machine n'ont pas été retirées." }

    foreach ($v in $presentes) {
        [Environment]::SetEnvironmentVariable($v, $null, "Machine")
        Write-Host "   [OK] variable machine $v retirée"
    }
    Write-Host ""
    Write-Host "Terminé. Les processus déjà lancés gardent leur environnement d'avant jusqu'à leur redémarrage." -ForegroundColor Green

    if ($Redemarrer) {
        if (-not (Get-Service $ServiceApi -ErrorAction SilentlyContinue)) { throw "Service « $ServiceApi » introuvable." }
        Restart-Service $ServiceApi
        $reponse = $null
        for ($i = 0; $i -lt 30 -and -not $reponse; $i++) {
            Start-Sleep -Seconds 2
            foreach ($url in "https://localhost:5443/api/healthcheck", "http://localhost:5080/api/healthcheck") {
                try { $reponse = Invoke-WebRequest $url -UseBasicParsing -TimeoutSec 3; break } catch { }
            }
        }
        if ($reponse) { Write-Host "API redémarrée : /api/healthcheck répond ($($reponse.StatusCode))." -ForegroundColor Green }
        else { Write-Warning "L'API ne répond pas après le redémarrage : voir son journal (C:\Logs\PharmaOfficine\Api). Retour arrière : remettre les variables machine." }
    }
    else {
        Write-Host "Redémarrer le service « $ServiceApi » quand l'officine est fermée pour que l'API lise le fichier protégé." -ForegroundColor Yellow
    }
}
