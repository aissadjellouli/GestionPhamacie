<#
.SYNOPSIS
    Installe ou met à jour un service Windows du serveur central : « Tracodex Central » (Pharma.Cloud.Api) ou « Tracodex Central Ecrans »
    (Pharma.Cloud.Web), avec un compte virtuel sans droit d'administrateur.

.DESCRIPTION
    Lot « central en service Windows » (2026-12-14). Pharma.Cloud.Api et Pharma.Cloud.Web appellent UseWindowsService : ils se lancent comme
    service Windows et restent lançables en console (les commandes d'administration de Pharma.Cloud.Api ne démarrent jamais de service).
    Ce script, à lancer en administrateur sur le serveur central, installe UNE partie à la fois (-Partie Api, puis -Partie Ecrans) :
      1. contrôle le dossier de publication (« dotnet publish src\Pharma.Cloud.Api » ou « src\Pharma.Cloud.Web », pas « dotnet build ») ;
      2. refuse toute variable MACHINE qui porte un secret du central (lisible par tout compte du serveur) ;
      3. première installation : copie l'application dans -DossierInstallation, crée le dossier des journaux, crée le service (démarrage
         automatique différé, redémarrage après une panne), compte virtuel « NT SERVICE\<nom du service> » ;
         mise à jour (le service existe) : arrête le service, garde une copie de la version précédente (-DossierInstallation + « .precedent »),
         remplace les fichiers de l'application sans toucher à appsettings.Production.json ni au dossier du central, puis redémarre ;
      4. pose les droits minimaux (détail ci-dessous) et réserve la clé du service dans le registre aux administrateurs et au système ;
      5. crée appsettings.Production.json SEULEMENT s'il n'existe pas (Journaux:Dossier ; aucun secret ; jamais écrasé) ;
      6. contrôle la présence des NOMS des variables du service dans sa valeur « Environment » du registre (jamais les valeurs : ni lues pour
         elles-mêmes, ni affichées, ni écrites) ; refuse un nom interdit à cette partie ; ne démarre pas s'il manque un nom obligatoire ;
      7. démarre le service et contrôle que son port répond.
    Droits (héritage coupé : administrateurs et compte système, plus le compte du service ; aucun autre compte) :
      - application : lecture et exécution (jamais d'écriture) ; journaux : modification ;
      - Api : dossier du central (autorite.crt, autorite.cle, serveur.pfx, jetons.cle, cles-vitrine, cles-patient) en LECTURE seulement ;
        si jetons.cle n'existe pas encore, droit d'AJOUTER un fichier au seul dossier du central (pas de modification ni de suppression),
        retiré en relançant ce script une fois le fichier créé par le premier démarrage ;
      - Ecrans : autorite.crt seul en lecture (jamais autorite.cle ni serveur.pfx) ; dossier des clés (cles-protection, mot de passe SMTP et
        clés de l'éditeur) en modification, retiré au compte de l'API ; chaque fichier demande-*.cle en lecture ; fichier du certificat HTTPS
        (Kestrel:Certificates:Default:Path) en lecture.
    AUCUN SECRET dans ce script, dans ses paramètres ni dans les fichiers qu'il écrit. Les secrets (TRACODEX_CENTRAL_CONNEXION,
    TRACODEX_CENTRAL_MOT_DE_PASSE, TRACODEX_CENTRAL_ECRANS_CONNEXION, TRACODEX_CENTRAL_SMTP_*, mots de passe des certificats clients et HTTPS)
    sont posés À LA MAIN par l'administrateur dans la valeur « Environment » de la clé du service
    (HKLM\SYSTEM\CurrentControlSet\Services\<nom du service>), jamais en variable machine : procédure dans docs\mise-en-production.md,
    parcours E, étape 12.
    -Retirer arrête et supprime le service (et donc sa valeur « Environment ») ; l'application, le dossier du central et les journaux ne
    sont PAS effacés.
    -WhatIf montre toutes les actions sans rien faire. Un échec arrête le script (code 1) ; pour une mise à jour, la version précédente reste
    dans le dossier « .precedent » (retour arrière : arrêter le service, recopier ce dossier sur l'installation, démarrer).
    Linux : pas de script ; unités systemd d'exemple dans docs\mise-en-production.md, parcours E, étape 12.5 (À VÉRIFIER selon l'hébergeur).

.PARAMETER Partie
    Api (Pharma.Cloud.Api, service « Tracodex Central ») ou Ecrans (Pharma.Cloud.Web, service « Tracodex Central Ecrans »).

.PARAMETER DossierPublication
    Dossier produit par « dotnet publish » (obligatoire sauf avec -Retirer). Doit contenir Pharma.Cloud.Api.exe (Api) ou Pharma.Cloud.Web.exe
    et wwwroot\css\app.css (Ecrans).

.PARAMETER DossierCentral
    Dossier du central, hors de tout dépôt de sources (valeur de TRACODEX_CENTRAL_DOSSIER : autorité, certificat HTTPS, clés). Obligatoire
    sauf avec -Retirer. Il doit exister : il est créé par les commandes d'administration (parcours E, étapes 3 et 4), jamais par ce script.

.PARAMETER DossierInstallation
    Dossier de l'application (défaut : C:\Program Files\Tracodex\Central\Api ou C:\Program Files\Tracodex\Central\Ecrans).

.PARAMETER DossierJournaux
    Dossier des journaux (Journaux:Dossier ; défaut : <lecteur du système>\Logs\Tracodex\Central, commun aux deux parties).

.PARAMETER DossierCles
    Ecrans seulement : dossier des clés des écrans (Ecrans:DossierCles ; défaut : <DossierCentral>\cles-protection).

.PARAMETER NomService
    Nom du service Windows (défaut : « Tracodex Central » ou « Tracodex Central Ecrans », ceux du code). Le compte virtuel est
    « NT SERVICE\<ce nom> ».

.PARAMETER Port
    Port contrôlé après le démarrage sur 127.0.0.1 (défaut : 5090 pour Api, Cloud:Port ; 5094 pour Ecrans, Ecrans:Port).

.PARAMETER Retirer
    Arrête et supprime le service ; ne touche ni à l'application, ni au dossier du central, ni aux journaux.

.PARAMETER SansDemarrage
    Ne démarre pas le service après l'installation (variables du service à poser d'abord).

.EXAMPLE
    .\scripts\mep\installer_central_services.ps1 -Partie Api -DossierPublication D:\livraison\Cloud -DossierCentral D:\PharmaCentral\Autorite -WhatIf
    .\scripts\mep\installer_central_services.ps1 -Partie Api -DossierPublication D:\livraison\Cloud -DossierCentral D:\PharmaCentral\Autorite -SansDemarrage
    .\scripts\mep\installer_central_services.ps1 -Partie Ecrans -DossierPublication D:\livraison\Ecrans -DossierCentral D:\PharmaCentral\Autorite
    .\scripts\mep\installer_central_services.ps1 -Partie Ecrans -Retirer -WhatIf
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [Parameter(Mandatory = $true)][ValidateSet("Api", "Ecrans")][string]$Partie,
    [string]$DossierPublication = "",
    [string]$DossierCentral = "",
    [string]$DossierInstallation = "",
    [string]$DossierJournaux = "",
    [string]$DossierCles = "",
    [string]$NomService = "",
    [int]$Port = 0,
    [switch]$Retirer,
    [switch]$SansDemarrage
)

$ErrorActionPreference = "Stop"
$api = $Partie -eq "Api"
if (-not $NomService) { $NomService = if ($api) { "Tracodex Central" } else { "Tracodex Central Ecrans" } }
if (-not $DossierInstallation) { $DossierInstallation = "C:\Program Files\Tracodex\Central\$Partie" }
if (-not $DossierJournaux) { $DossierJournaux = Join-Path $env:SystemDrive "Logs\Tracodex\Central" }
if (-not $Port) { $Port = if ($api) { 5090 } else { 5094 } }
$compte = "NT SERVICE\$NomService"
$nomExe = if ($api) { "Pharma.Cloud.Api.exe" } else { "Pharma.Cloud.Web.exe" }
$exe = Join-Path $DossierInstallation $nomExe
$cleService = "HKLM:\SYSTEM\CurrentControlSet\Services\$NomService"

# Noms des variables (jamais leurs valeurs). Obligatoires : le service ne démarre pas sans elles. Interdites : un secret dont cette partie
# n'a pas besoin (moindre droit). Secrets connus : jamais en variable machine.
$obligatoires = if ($api) { @("TRACODEX_CENTRAL_DOSSIER", "TRACODEX_CENTRAL_MOT_DE_PASSE", "TRACODEX_CENTRAL_CONNEXION") }
                else { @("TRACODEX_CENTRAL_DOSSIER", "TRACODEX_CENTRAL_ECRANS_CONNEXION") }
$interdites = if ($api) { @("TRACODEX_CENTRAL_ADMIN_CONNEXION", "TRACODEX_CENTRAL_ECRANS_CONNEXION") }
              else { @("TRACODEX_CENTRAL_ADMIN_CONNEXION", "TRACODEX_CENTRAL_MOT_DE_PASSE", "TRACODEX_CENTRAL_CONNEXION") }
$secrets = @("TRACODEX_CENTRAL_CONNEXION", "TRACODEX_CENTRAL_MOT_DE_PASSE", "TRACODEX_CENTRAL_ECRANS_CONNEXION", "TRACODEX_CENTRAL_ADMIN_CONNEXION",
             "TRACODEX_CENTRAL_SMTP_MOT_DE_PASSE", "TRACODEX_VITRINE_CLIENT_MDP", "TRACODEX_PATIENT_CLIENT_MDP", "Kestrel__Certificates__Default__Password")

function Etape([string]$t) { Write-Host ""; Write-Host "== $t" -ForegroundColor Cyan }
function Ok([string]$t) { Write-Host "   [OK] $t" -ForegroundColor Green }
function Avert([string]$t) { Write-Host "   [ATTENTION] $t" -ForegroundColor Yellow }
function Echec([string]$t) { throw $t }

# Ancien nom d'une variable (TRACODEX_CENTRAL_X devient PHARMA_CLOUD_X, TRACODEX_X devient PHARMA_X), lu en secours par le code
function Nom-Ancien([string]$n) {
    if ($n.StartsWith("TRACODEX_CENTRAL_")) { return "PHARMA_CLOUD_" + $n.Substring(17) }
    if ($n.StartsWith("TRACODEX_")) { return "PHARMA_" + $n.Substring(9) }
    return $n
}

function Executer-Sc([string[]]$Arguments) {
    $sortie = & sc.exe @Arguments 2>&1
    if ($LASTEXITCODE -ne 0) { Echec ("sc.exe " + ($Arguments -join ' ') + " a échoué (code $LASTEXITCODE) : " + ($sortie -join ' ')) }
}

function Poser-Droits([string]$Dossier, [string]$Droit) {
    # Héritage coupé : administrateurs et système en contrôle total, compte du service avec le droit demandé (remplace ses droits explicites)
    & icacls.exe $Dossier /inheritance:r /grant:r "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-18:(OI)(CI)F" "${compte}:(OI)(CI)$Droit" | Out-Null
    if ($LASTEXITCODE -ne 0) { Echec "icacls a échoué sur $Dossier (code $LASTEXITCODE)." }
}

function Lire-Fichier([string]$Fichier) {
    # Lecture seule d'un fichier précis pour le compte du service (droit explicite, sans toucher aux autres droits du fichier)
    & icacls.exe $Fichier /grant "${compte}:(R)" | Out-Null
    return ($LASTEXITCODE -eq 0)
}

# NOMS des variables de la valeur « Environment » du service (REG_MULTI_SZ « NOM=valeur ») : seule la partie avant « = » sort d'ici ;
# la valeur n'est ni gardée dans une variable, ni affichée, ni écrite
function Noms-Environnement {
    if (-not (Test-Path -LiteralPath $cleService)) { return @() }
    return @((Get-Item -LiteralPath $cleService).GetValue("Environment") | Where-Object { $_ } | ForEach-Object { ($_ -split '=', 2)[0].Trim() })
}

# Clé du service par l'API .NET du registre : sous Windows PowerShell 5.1, Get-Acl -LiteralPath ne trouve pas la clé d'un service
# (« n'existe pas »), alors qu'elle existe (constaté le 2026-12-18 sur Windows 11 français, essai en machines virtuelles)
function Ouvrir-CleService([switch]$Ecriture) {
    $chemin = "SYSTEM\CurrentControlSet\Services\$NomService"
    if (-not $Ecriture) { return [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($chemin) }
    return [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey($chemin, [Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree,
        [Security.AccessControl.RegistryRights]::ChangePermissions -bor [Security.AccessControl.RegistryRights]::ReadKey)
}

function Cle-Restreinte {
    # Restreinte : seuls les administrateurs (S-1-5-32-544) et le système (S-1-5-18) y ont un droit (par défaut, les utilisateurs la lisent)
    $k = Ouvrir-CleService
    if (-not $k) { Echec "Clé du service absente : HKLM\SYSTEM\CurrentControlSet\Services\$NomService." }
    try { $acl = $k.GetAccessControl() } finally { $k.Close() }
    $autres = @($acl.Access | Where-Object { $_.AccessControlType -eq 'Allow' } | ForEach-Object {
        try { $_.IdentityReference.Translate([Security.Principal.SecurityIdentifier]).Value } catch { $_.IdentityReference.Value }
    } | Where-Object { $_ -ne "S-1-5-32-544" -and $_ -ne "S-1-5-18" })
    return ($autres.Count -eq 0)
}

function Restreindre-Cle {
    $k = Ouvrir-CleService -Ecriture
    if (-not $k) { Echec "Clé du service absente : HKLM\SYSTEM\CurrentControlSet\Services\$NomService." }
    $acl = $k.GetAccessControl()
    $acl.SetAccessRuleProtection($true, $false)
    foreach ($r in @($acl.Access)) { [void]$acl.RemoveAccessRule($r) }
    foreach ($sid in "S-1-5-32-544", "S-1-5-18") {
        $acl.AddAccessRule((New-Object Security.AccessControl.RegistryAccessRule((New-Object Security.Principal.SecurityIdentifier($sid)),
            [Security.AccessControl.RegistryRights]::FullControl, [Security.AccessControl.InheritanceFlags]::ContainerInherit,
            [Security.AccessControl.PropagationFlags]::None, [Security.AccessControl.AccessControlType]::Allow)))
    }
    try { $k.SetAccessControl($acl) } finally { $k.Close() }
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
        if ($PSCmdlet.ShouldProcess($NomService, "arrêter et supprimer le service et ses variables (application, dossier du central et journaux conservés)")) {
            if ($service.Status -ne 'Stopped') { Stop-Service -Name $NomService -Force; $service.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60)) }
            Executer-Sc @("delete", $NomService)
            Ok "Service supprimé. $DossierInstallation, le dossier du central et $DossierJournaux sont conservés. Les variables du service sont effacées avec lui : leurs valeurs restent au coffre."
        }
        exit 0
    }

    Etape "Contrôle du dossier de publication et du dossier du central ($Partie)"
    if (-not $DossierPublication) { Echec "Préciser -DossierPublication (résultat de « dotnet publish src\$($nomExe -replace '\.exe$','') -c Release -o <dossier> »)." }
    if (-not (Test-Path -LiteralPath (Join-Path $DossierPublication $nomExe))) { Echec "$nomExe introuvable dans $DossierPublication (publier avec dotnet publish, pas dotnet build)." }
    if (-not $api -and -not (Test-Path -LiteralPath (Join-Path $DossierPublication "wwwroot\css\app.css"))) { Echec "wwwroot\css\app.css introuvable dans $DossierPublication : « dotnet build » ne copie pas wwwroot, utiliser « dotnet publish »." }
    Ok "Publication reconnue : $DossierPublication"
    if (-not $DossierCentral) { Echec "Préciser -DossierCentral (valeur de TRACODEX_CENTRAL_DOSSIER)." }
    if (-not (Test-Path -LiteralPath $DossierCentral -PathType Container)) { Echec "Dossier du central introuvable : $DossierCentral (créé par les commandes d'administration, parcours E, étapes 3 et 4 ; jamais par ce script)." }
    if ($DossierCentral.TrimEnd('\') -eq $DossierInstallation.TrimEnd('\') -or $DossierCentral.StartsWith($DossierInstallation.TrimEnd('\') + '\', [StringComparison]::OrdinalIgnoreCase)) {
        Echec "Le dossier du central ne doit pas être dans le dossier de l'application (une mise à jour remplace ce dernier)."
    }
    $requis = if ($api) { @("autorite.crt", "autorite.cle", "serveur.pfx") } else { @("autorite.crt") }
    foreach ($f in $requis) { if (-not (Test-Path -LiteralPath (Join-Path $DossierCentral $f))) { Echec "$f absent de $DossierCentral (--initialiser-autorite puis --certificat-serveur, parcours E, étape 4)." } }
    Ok "Dossier du central reconnu (fichiers $($requis -join ', '))."
    if (-not $DossierCles) { $DossierCles = Join-Path $DossierCentral "cles-protection" }

    Etape "Variables machine (jamais de secret du central)"
    $machine = @(foreach ($n in $secrets + @($secrets | ForEach-Object { Nom-Ancien $_ })) { if ([Environment]::GetEnvironmentVariable($n, "Machine")) { $n } })
    if ($machine.Count -gt 0) {
        Echec ("Variable(s) machine présente(s), lisible(s) par tout compte du serveur : " + (($machine | Select-Object -Unique) -join ', ') +
               ". La ou les retirer (Paramètres système avancés > Variables d'environnement) et les poser dans la valeur « Environment » du service (docs\mise-en-production.md, parcours E, étape 12).")
    }
    Ok "Aucun secret du central en variable machine."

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

    Etape "Dossier des journaux"
    if ($PSCmdlet.ShouldProcess($DossierJournaux, "créer s'il manque")) { New-Item -ItemType Directory -Force -Path $DossierJournaux | Out-Null }

    if (-not $miseAJour) {
        Etape "Création du service « $NomService »"
        if ($PSCmdlet.ShouldProcess($NomService, "créer le service sous le compte $compte (démarrage automatique différé, après PostgreSQL)")) {
            Executer-Sc @("create", $NomService, "binPath=", "`"$exe`"", "start=", "delayed-auto", "obj=", $compte, "DisplayName=", $NomService)
            $description = if ($api) { "Tracodex Central : serveur central de synchronisation des officines (HTTPS, certificat client)." }
                           else { "Tracodex Central Ecrans : portail de l'éditeur, des titulaires et des techniciens (HTTPS)." }
            Executer-Sc @("description", $NomService, $description)
            # Redémarrage après une panne ou un arrêt en erreur : trois fois, après 1 minute (compteur remis à zéro après un jour)
            Executer-Sc @("failure", $NomService, "reset=", "86400", "actions=", "restart/60000/restart/60000/restart/60000")
            Executer-Sc @("failureflag", $NomService, "1")
            Ok "Service créé (compte virtuel, sans mot de passe)."
        }
    }

    Etape "Clé du service dans le registre (valeur « Environment » des secrets)"
    if (Test-Path -LiteralPath $cleService) {
        if (Cle-Restreinte) { Ok "Clé réservée aux administrateurs et au système." }
        elseif ($PSCmdlet.ShouldProcess($cleService, "réserver la clé aux administrateurs et au système (les utilisateurs du serveur la lisent par défaut)")) {
            Restreindre-Cle
            if (-not (Cle-Restreinte)) { Echec "La clé $cleService reste lisible par d'autres comptes : ne pas y poser de secret ; vérifier ses droits (regedit, Autorisations)." }
            Ok "Clé réservée aux administrateurs et au système."
        }
    }
    else { Avert "Clé du service absente (simulation) : elle sera réservée aux administrateurs et au système à l'installation." }

    Etape "Droits des dossiers (compte $compte)"
    if ($PSCmdlet.ShouldProcess($DossierInstallation, "lecture et exécution pour le compte du service")) { Poser-Droits $DossierInstallation "RX" }
    if ($PSCmdlet.ShouldProcess($DossierJournaux, "modification pour le compte du service, administrateurs et système seulement")) { Poser-Droits $DossierJournaux "M" }
    if ($api) {
        if ($PSCmdlet.ShouldProcess($DossierCentral, "lecture seule du dossier du central pour le compte de l'API")) { Poser-Droits $DossierCentral "RX" }
        if (-not (Test-Path -LiteralPath (Join-Path $DossierCentral "jetons.cle")) -and
            $PSCmdlet.ShouldProcess($DossierCentral, "droit d'ajouter un fichier (jetons.cle, créé au premier démarrage), sans modification ni suppression")) {
            & icacls.exe $DossierCentral /grant "${compte}:(WD)" | Out-Null
            if ($LASTEXITCODE -ne 0) { Echec "icacls a échoué sur $DossierCentral (code $LASTEXITCODE)." }
            Avert "jetons.cle sera créé au premier démarrage ; relancer ensuite ce script (mise à jour) : le droit d'ajout est alors retiré."
        }
    }
    else {
        $autorite = Join-Path $DossierCentral "autorite.crt"
        if ($PSCmdlet.ShouldProcess($autorite, "lecture du seul certificat PUBLIC de l'autorité (jamais autorite.cle ni serveur.pfx)")) {
            if (-not (Lire-Fichier $autorite)) { Echec "icacls a échoué sur $autorite." }
        }
        if ($PSCmdlet.ShouldProcess($DossierCles, "créer s'il manque ; modification pour le compte des écrans seulement (retirée au compte de l'API)")) {
            New-Item -ItemType Directory -Force -Path $DossierCles | Out-Null
            Poser-Droits $DossierCles "M"
        }
        # Clés de l'éditeur (--demande-cle generer) : fichier réservé au compte qui l'a tiré ; lecture ajoutée au compte des écrans
        foreach ($f in @(Get-ChildItem -LiteralPath $DossierCles -Filter "demande-*.cle" -File -ErrorAction SilentlyContinue)) {
            if ($PSCmdlet.ShouldProcess($f.FullName, "lecture pour le compte des écrans")) {
                if (Lire-Fichier $f.FullName) { Ok "Lecture donnée : $($f.Name)" }
                else { Avert "Droits de $($f.Name) non modifiables sous ce compte : le relancer sous le compte qui a tiré la clé (docs\mise-en-production.md, parcours E, étape 12.3)." }
            }
        }
    }
    Ok "Droits posés (héritage coupé)."

    $reglages = Join-Path $DossierInstallation "appsettings.Production.json"
    if (-not (Test-Path -LiteralPath $reglages)) {
        if ($PSCmdlet.ShouldProcess($reglages, "créer le fichier de réglages de base (Journaux:Dossier)")) {
            $contenu = [ordered]@{ Journaux = [ordered]@{ Dossier = $DossierJournaux } } | ConvertTo-Json -Depth 4
            [System.IO.File]::WriteAllText($reglages, $contenu, (New-Object System.Text.UTF8Encoding($false)))
            Avert "Réglages à compléter dans $reglages (parcours E, étape 12). Aucun secret dans ce fichier."
        }
    }
    else { Ok "appsettings.Production.json conservé tel quel." }

    $manques = New-Object System.Collections.Generic.List[string]
    if (-not $api -and (Test-Path -LiteralPath $reglages)) {
        Etape "Certificat HTTPS des écrans (Kestrel:Certificates:Default)"
        $defaut = (Get-Content -LiteralPath $reglages -Raw -Encoding UTF8 | ConvertFrom-Json).Kestrel.Certificates.Default
        if ($defaut -and $defaut.PSObject.Properties.Name -contains "Password") { Echec "Mot de passe du certificat HTTPS écrit dans $reglages : le retirer du fichier et le poser dans la valeur « Environment » du service (Kestrel__Certificates__Default__Password)." }
        if ($defaut -and $defaut.Path) {
            $pfx = [Environment]::ExpandEnvironmentVariables($defaut.Path)
            if (-not (Test-Path -LiteralPath $pfx)) { $manques.Add("fichier du certificat HTTPS $pfx") }
            elseif ($PSCmdlet.ShouldProcess($pfx, "lecture du certificat HTTPS pour le compte des écrans")) {
                if (-not (Lire-Fichier $pfx)) { Echec "icacls a échoué sur $pfx." }
                Ok "Certificat HTTPS lisible par le compte des écrans."
            }
        }
        elseif ($defaut -and $defaut.Subject) { Avert "Certificat HTTPS pris dans un magasin : droit de lecture de sa clé privée pour $compte À VÉRIFIER (certlm.msc, Gérer les clés privées)." }
        else { $manques.Add("Kestrel:Certificates:Default:Path dans $reglages (sans certificat, les écrans ne démarrent pas)") }
    }

    Etape "Variables du service (noms seulement)"
    $noms = Noms-Environnement
    $refus = @($interdites | Where-Object { $noms -contains $_ -or $noms -contains (Nom-Ancien $_) })
    if ($refus.Count -gt 0) { Echec ("Variable(s) interdite(s) au service « $NomService » : " + ($refus -join ', ') + ". Les retirer de sa valeur « Environment » (moindre droit).") }
    foreach ($n in $obligatoires) { if (-not ($noms -contains $n -or $noms -contains (Nom-Ancien $n))) { $manques.Add("variable $n") } }
    if ($manques.Count -eq 0) { Ok "Variables obligatoires présentes ($($obligatoires -join ', '))." }
    else {
        foreach ($m in $manques) { Avert "Manque : $m" }
        Avert "Service non démarré : poser les variables dans la valeur « Environment » de $cleService (docs\mise-en-production.md, parcours E, étape 12), puis relancer ce script ou « Start-Service '$NomService' »."
        exit 0
    }

    if ($SansDemarrage) { Avert "Service non démarré (-SansDemarrage) : « Start-Service '$NomService' » quand tout est prêt."; exit 0 }

    Etape "Démarrage et contrôle"
    if ($PSCmdlet.ShouldProcess($NomService, "démarrer le service et contrôler le port 127.0.0.1:$Port")) {
        Start-Service -Name $NomService
        (Get-Service -Name $NomService).WaitForStatus('Running', [TimeSpan]::FromSeconds(60))
        $repond = $false
        for ($i = 0; $i -lt 15 -and -not $repond; $i++) {
            $tcp = New-Object System.Net.Sockets.TcpClient
            try { $tcp.Connect("127.0.0.1", $Port); $repond = $true } catch { Start-Sleep -Seconds 2 } finally { $tcp.Dispose() }
        }
        if ($repond) { Ok "Service démarré ; le port $Port répond." }
        else { Echec "Service démarré mais le port $Port ne répond pas : lire le journal du service ($DossierJournaux, et le journal Application de Windows) et vérifier le port réglé." }
    }
}
catch {
    Write-Host "ÉCHEC : $($_.Exception.Message)" -ForegroundColor Red
    exit 1
}
