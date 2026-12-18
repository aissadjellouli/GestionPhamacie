<#
.SYNOPSIS
    Installe le proxy inverse Caddy de Tracodex Qarib comme service Windows (Windows Server).
.DESCRIPTION
    Copie le Caddyfile du dépôt, crée les dossiers (données et certificats, journaux), règle les droits du compte du service,
    fixe les variables d'environnement DU SERVICE (registre du service, pas de variable machine), ouvre les ports 80 et 443 au
    pare-feu et crée le service « Tracodex Qarib Proxy ». Le service n'est PAS démarré : le contrôle est fait à la main (README).
    Aucun secret : le proxy n'en porte aucun (les certificats sont obtenus par Caddy). Rien n'est téléchargé : le binaire officiel
    caddy.exe (GitHub caddyserver/caddy, version publiée stable) est fourni par l'administrateur, qui contrôle sa somme
    SHA-512 avec le fichier *_checksums.txt de la même publication.
    Ne touche ni à la vitrine ni au service patient. Le port d'ingestion de la vitrine (5097) et le relais du service patient
    (5099) ne sont JAMAIS ouverts ni routés par ce script.
.PARAMETER CaddyExe        Chemin du caddy.exe officiel (obligatoire).
.PARAMETER Domaine         Domaine public (défaut : qarib.dz).
.PARAMETER Dossier         Dossier d'installation (défaut : C:\Qarib\proxy).
.PARAMETER Vitrine         Adresse:port PUBLIC de la vitrine (défaut : 127.0.0.1:5096).
.PARAMETER Patient         Adresse:port PUBLIC du service patient (défaut : 127.0.0.1:5098).
.PARAMETER Desinstaller    Arrête et supprime le service et les règles de pare-feu (les dossiers et certificats sont conservés).
.EXAMPLE
    .\installer_proxy_qarib.ps1 -CaddyExe C:\Outils\caddy.exe -WhatIf
    .\installer_proxy_qarib.ps1 -CaddyExe C:\Outils\caddy.exe -Domaine qarib.dz
#>
[CmdletBinding(SupportsShouldProcess = $true)]
param(
    [string]$CaddyExe,
    [string]$Domaine = 'qarib.dz',
    [string]$Dossier = 'C:\Qarib\proxy',
    [string]$Vitrine = '127.0.0.1:5096',
    [string]$Patient = '127.0.0.1:5098',
    [switch]$Desinstaller
)
$ErrorActionPreference = 'Stop'
$nomService = 'TracodexQaribProxy'
$nomAffiche = 'Tracodex Qarib Proxy'
$regles = 'Tracodex Qarib Proxy 80 et 443'

$admin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $admin -and -not $WhatIfPreference) { throw 'Exécuter dans une console PowerShell ouverte en administrateur.' }

if ($Desinstaller) {
    if ($PSCmdlet.ShouldProcess($nomService, 'Arrêter et supprimer le service')) {
        if (Get-Service $nomService -ErrorAction SilentlyContinue) { Stop-Service $nomService -Force -ErrorAction SilentlyContinue; & sc.exe delete $nomService | Out-Null }
    }
    if ($PSCmdlet.ShouldProcess($regles, 'Supprimer les règles de pare-feu')) {
        Get-NetFirewallRule -DisplayName $regles -ErrorAction SilentlyContinue | Remove-NetFirewallRule
    }
    return
}

if (-not $CaddyExe -or -not (Test-Path -LiteralPath $CaddyExe)) { throw "-CaddyExe : fichier caddy.exe introuvable." }
if ($Domaine -notmatch '^[a-z0-9]([a-z0-9.-]*[a-z0-9])?$') { throw '-Domaine : nom de domaine invalide.' }
foreach ($a in $Vitrine, $Patient) { if ($a -notmatch '^(127\.0\.0\.1|\[::1\]|localhost):\d{2,5}$') { throw "Adresse '$a' : le proxy ne s'adresse qu'à la machine locale (127.0.0.1:port)." } }
if ($Vitrine -match ':(5097|5099)$' -or $Patient -match ':(5097|5099)$') { throw 'Les ports 5097 (ingestion) et 5099 (relais) sont privés : jamais derrière ce proxy.' }

$caddyfileSource = Join-Path $PSScriptRoot 'Caddyfile'
if (-not (Test-Path -LiteralPath $caddyfileSource)) { throw "Caddyfile introuvable à côté du script ($caddyfileSource)." }

$exe = Join-Path $Dossier 'caddy.exe'
$caddyfile = Join-Path $Dossier 'Caddyfile'
$donnees = Join-Path $Dossier 'donnees'
$journaux = Join-Path $Dossier 'journaux'
$sidLocalService = '*S-1-5-19'   # NT AUTHORITY\LocalService : compte sans privilège, peut écouter sur 80 et 443

if ($PSCmdlet.ShouldProcess($Dossier, 'Créer les dossiers et copier caddy.exe et le Caddyfile')) {
    New-Item -ItemType Directory -Force -Path $Dossier, $donnees, $journaux | Out-Null
    Copy-Item -LiteralPath $CaddyExe -Destination $exe -Force
    Copy-Item -LiteralPath $caddyfileSource -Destination $caddyfile -Force
    # Lecture et exécution pour le service sur le dossier ; écriture seulement sur donnees (clés privées des certificats) et journaux
    # Administrateurs et Système par leur SID : les noms (« Administrators ») n'existent pas sur un Windows français (essai du 2026-12-18)
    & icacls.exe $Dossier /inheritance:r /grant:r '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-18:(OI)(CI)F' "${sidLocalService}:(OI)(CI)RX" | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Droits non posés sur $Dossier (icacls, code $LASTEXITCODE)." }
    & icacls.exe $donnees /grant:r "${sidLocalService}:(OI)(CI)M" | Out-Null
    & icacls.exe $journaux /grant:r "${sidLocalService}:(OI)(CI)M" | Out-Null
}

if ($PSCmdlet.ShouldProcess($caddyfile, 'Valider le Caddyfile (caddy validate)')) {
    $env:QARIB_DOMAINE = $Domaine; $env:QARIB_VITRINE = $Vitrine; $env:QARIB_PATIENT = $Patient
    $env:QARIB_JOURNAL = Join-Path $journaux 'qarib-acces.log'
    # Caddy écrit ses messages d'information sur la sortie d'erreur : sous PowerShell 5.1, « Stop » en ferait une erreur bloquante
    # (essai du 2026-12-18) ; seul le code de sortie juge
    $ea = $ErrorActionPreference; $ErrorActionPreference = 'Continue'
    try { & $exe validate --config $caddyfile --adapter caddyfile 2>&1 | ForEach-Object { "$_" } }
    finally { $ErrorActionPreference = $ea }
    if ($LASTEXITCODE -ne 0) { throw 'caddy validate a refusé le Caddyfile.' }
}

if ($PSCmdlet.ShouldProcess($nomService, 'Créer le service Windows (démarrage automatique, compte LocalService)')) {
    if (Get-Service $nomService -ErrorAction SilentlyContinue) { throw "Le service $nomService existe déjà : exécuter d'abord -Desinstaller (les certificats sont conservés)." }
    $bin = "`"$exe`" run --config `"$caddyfile`" --adapter caddyfile"
    & sc.exe create $nomService binPath= $bin start= delayed-auto obj= 'NT AUTHORITY\LocalService' DisplayName= $nomAffiche | Out-Null
    & sc.exe description $nomService 'Proxy inverse HTTPS (Caddy) devant la vitrine et le service patient Tracodex Qarib' | Out-Null
    & sc.exe failure $nomService reset= 86400 actions= restart/5000/restart/30000/restart/60000 | Out-Null
    # Variables d'environnement du service seulement (aucun secret) : REG_MULTI_SZ du service
    $vars = @(
        "QARIB_DOMAINE=$Domaine", "QARIB_VITRINE=$Vitrine", "QARIB_PATIENT=$Patient",
        "QARIB_JOURNAL=$(Join-Path $journaux 'qarib-acces.log')",
        "XDG_DATA_HOME=$donnees", "XDG_CONFIG_HOME=$(Join-Path $Dossier 'config')", "APPDATA=$donnees"
    )
    New-ItemProperty -Path "HKLM:\SYSTEM\CurrentControlSet\Services\$nomService" -Name Environment -PropertyType MultiString -Value $vars -Force | Out-Null
    New-Item -ItemType Directory -Force -Path (Join-Path $Dossier 'config') | Out-Null
    & icacls.exe (Join-Path $Dossier 'config') /grant:r "${sidLocalService}:(OI)(CI)M" | Out-Null
}

if ($PSCmdlet.ShouldProcess($regles, 'Ouvrir les ports TCP 80 et 443 (et UDP 443 : HTTP/3) en entrée')) {
    if (-not (Get-NetFirewallRule -DisplayName $regles -ErrorAction SilentlyContinue)) {
        New-NetFirewallRule -DisplayName $regles -Direction Inbound -Action Allow -Protocol TCP -LocalPort 80, 443 | Out-Null
        New-NetFirewallRule -DisplayName $regles -Direction Inbound -Action Allow -Protocol UDP -LocalPort 443 | Out-Null
    }
}

if ($WhatIfPreference) { return }
Write-Host "Installé (service non démarré). Contrôles : README.md, puis : Start-Service $nomService"
Write-Host "Vérifier que le service patient a Patient:ProxysDeConfiance = 127.0.0.1 et ::1, et la vitrine Vitrine:ProxysDeConfiance de même."
