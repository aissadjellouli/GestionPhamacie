<#
.SYNOPSIS
    2e serveur, étape 2 : fait de CE PC le 2e serveur (copie en continu de la base du principal, en lecture seule).

.DESCRIPTION
    À lancer sur le 2e serveur, en administrateur Windows, après preparer-principal.ps1 sur le principal (docs/mise-en-production.md,
    « 2e serveur »). PostgreSQL (même version majeure que le principal) et l'API Tracodex Officine (même version, même installateur)
    sont déjà installés sur ce PC. Étapes :
      1. contrôles : principal joignable (port PostgreSQL), version de PostgreSQL ;
      2. API de secours : service arrêté, mis en démarrage AUTOMATIQUE avec relance sur erreur (vague 2 : l'API démarre en « veille »
         sur la base en lecture seule dès que « SecondServeur:AutreServeur » est réglé ; sans ce réglage elle refuse de démarrer) ;
      3. PostgreSQL de ce PC arrêté ; son dossier de données gardé à côté (renommé « <dossier>_avant_second_<date> », jamais supprimé) ;
      4. pg_basebackup depuis le principal avec le slot « second_serveur » et -R (standby.signal et primary_conninfo écrits, puis application_name=second_serveur ajouté : réplication synchrone) :
         la base arrive complète, puis se met à jour en continu ; au démarrage de l'un ou l'autre PC, le retard se rattrape seul ;
      5. droits du compte du service PostgreSQL sur le nouveau dossier, démarrage, contrôle « en lecture seule » et « réception » ;
      6. clé de scellement : import du fichier exporté par le titulaire (-FichierCle ; le titulaire tape son mot de passe).
    Clé des jetons (Jwt__Cle, même valeur que le principal : sans elle, bascule sans reconnexion, retrait et relais impossibles) : saisie
    MASQUÉE avant toute modification, contrôlée par son empreinte (-EmpreinteJetonPrincipal) ; différente : l'installation s'arrête sans rien
    toucher. Identique : enregistrée dans le fichier protégé des secrets du serveur (secrets-serveur.dat, DPAPI machine, droits limités au système,
    aux administrateurs et au compte du service) par « Tracodex.Api.exe --definir-secret Jwt:Cle » (valeur transmise par l'entrée standard) :
    jamais en variable d'environnement, jamais en argument, jamais dans un fichier lisible. Ce PC ne doit avoir AUCUNE session Windows d'employé
    (docs/mise-en-production.md, « Secrets du serveur »).
    Clé entre serveurs (InterServeurs__Cle, décision du 2026-11-29 : secret DISTINCT de la clé des jetons, qui signe les échanges entre les deux
    serveurs ; identique sur les deux) : même traitement, juste après la clé des jetons, contrôlée par son empreinte
    (-EmpreinteCleInterServeursPrincipal, seconde ligne de « Tracodex.Api.exe --empreinte-jeton » sur le principal) puis enregistrée par
    « Tracodex.Api.exe --definir-secret InterServeurs:Cle ». Sans ce paramètre (principal qui n'a pas encore la clé : transition), rien n'est
    posé et la signature reste dérivée de la clé des jetons avec un avertissement au journal ; si le principal a la clé et pas ce PC, les deux
    serveurs ne se reconnaissent plus : poser la clé sur les deux avant de démarrer.
    -Essai : n'arrête rien, n'écrit rien ; contrôle et affiche ce qui serait fait.

.EXAMPLE
    .\initialiser-second-serveur.ps1 -Principal 192.168.1.20 -EmpreinteJetonPrincipal 0123456789abcdef -FichierCle E:\cle-scellement-20261116-0123456789abcdef.pocle -Essai
#>
param(
    [Parameter(Mandatory)] [string]$Principal,          # IPv4 du serveur principal
    [string]$RoleReplication = "pharma_replication",
    [string]$Slot            = "second_serveur",
    [int]   $Port            = 5432,
    [string]$PgBin           = "",
    [string]$ServicePg       = "",                     # vide : le service postgresql* de ce PC
    [string]$DossierDonnees  = "",                     # vide : data_directory du PostgreSQL de ce PC (lu dans le registre du service)
    [string]$DossierApi      = "C:\Program Files\Tracodex\Api",
    [string]$ServiceApi      = "Tracodex API",
    [string]$FichierCle      = "",                     # export .pocle de la clé de scellement (clé USB du coffre)
    [Parameter(Mandatory)] [string]$EmpreinteJetonPrincipal,   # 16 caractères, affichés sur le principal par « Tracodex.Api.exe --empreinte-jeton »
    [string]$EmpreinteCleInterServeursPrincipal = "",  # 16 caractères, seconde ligne de « Tracodex.Api.exe --empreinte-jeton » sur le principal ; vide : transition (pas de clé entre serveurs)
    [string]$CompteService   = "",                     # compte Windows du service de l'API s'il n'est pas LocalSystem (ex. « NT SERVICE\Tracodex API »)
    [switch]$Essai
)
. (Join-Path $PSScriptRoot "commun.ps1")

if (-not [Net.IPAddress]::TryParse($Principal, [ref]$null)) { throw "Adresse IPv4 invalide : $Principal" }
if ($RoleReplication -notmatch '^[a-z_][a-z0-9_]*$' -or $Slot -notmatch '^[a-z_][a-z0-9_]*$') { throw "Nom de rôle ou de slot invalide." }
$mode = if ($Essai) { "[ESSAI : rien n'est modifié] " } else { "" }
$PgBin = Get-PgBin $PgBin

# 1. Contrôles
if (-not (Test-Port $Principal $Port)) { throw "Principal $Principal injoignable sur le port $Port (pare-feu, listen_addresses, PC éteint ?)." }
Write-Host "Principal $Principal joignable (port $Port)."
if (-not $ServicePg) { $ServicePg = (Get-Service "postgresql*" -ErrorAction SilentlyContinue | Select-Object -First 1).Name }
if (-not $ServicePg) { throw "Service PostgreSQL introuvable sur ce PC : installer PostgreSQL (même version majeure que le principal)." }
if (-not $DossierDonnees) {
    $chemin = (Get-CimInstance Win32_Service -Filter "Name='$ServicePg'").PathName
    if ($chemin -match '-D\s+"([^"]+)"') { $DossierDonnees = $Matches[1] } elseif ($chemin -match '-D\s+(\S+)') { $DossierDonnees = $Matches[1] }
}
if (-not $DossierDonnees) { throw "Dossier de données introuvable (préciser -DossierDonnees)." }
$versionLocale = (& (Join-Path $PgBin "pg_basebackup.exe") --version) -replace '\D+(\d+).*', '$1'
Write-Host "PostgreSQL local : service $ServicePg, données $DossierDonnees, pg_basebackup $versionLocale (pg_basebackup refuse une version majeure différente)."
$exeApi = Join-Path $DossierApi "Tracodex.Api.exe"
if (-not (Test-Path $exeApi)) { Write-Warning "API introuvable ($exeApi) : installer l'API sur ce PC avec le même installateur que le principal." }
else { Write-Host ("API de secours : version {0}" -f (Get-Item $exeApi).VersionInfo.FileVersion) }
if ($FichierCle -and -not (Test-Path $FichierCle)) { throw "Fichier de clé introuvable : $FichierCle" }

# Clé des jetons : contrôle bloquant AVANT toute modification (aussi en -Essai : lecture seule, la clé reste en mémoire)
$cleJetons = Read-CleJetonsControlee $EmpreinteJetonPrincipal
# Clé entre serveurs : même contrôle bloquant, avant toute modification
$cleInterServeurs = $null
if ($EmpreinteCleInterServeursPrincipal) { $cleInterServeurs = Read-CleInterServeursControlee $EmpreinteCleInterServeursPrincipal $cleJetons }
else { Write-Warning "Aucune clé entre serveurs (InterServeurs__Cle) posée : la signature entre les deux serveurs reste dérivée de la clé des jetons (transition). Si le principal a déjà cette clé, relancer avec -EmpreinteCleInterServeursPrincipal : sinon les deux serveurs ne se reconnaîtront pas." }

$horodatage = "{0:yyyyMMdd_HHmmss}" -f (Get-Date)
$ancien = "{0}_avant_second_{1}" -f $DossierDonnees.TrimEnd('\'), $horodatage
if ($Essai) {
    Write-Etape $mode "Clé des jetons contrôlée (empreinte identique) puis enregistrée dans le fichier protégé des secrets (Tracodex.Api.exe --definir-secret Jwt:Cle)."
    if ($cleInterServeurs) { Write-Etape $mode "Clé entre serveurs contrôlée (empreinte identique) puis enregistrée dans le même fichier (Tracodex.Api.exe --definir-secret InterServeurs:Cle)." }
    Write-Etape $mode "Service « $ServiceApi » arrêté, démarrage automatique et relance sur erreur (démarré à la fin si SecondServeur:AutreServeur est déjà réglé : voir le message final)."
    Write-Etape $mode "Service $ServicePg arrêté ; $DossierDonnees renommé en $ancien (gardé)."
    Write-Etape $mode "pg_basebackup -h $Principal -U $RoleReplication -S $Slot -X stream -R -D $DossierDonnees (mot de passe de $RoleReplication demandé) ; application_name=$Slot ajouté à primary_conninfo (réplication synchrone)."
    Write-Etape $mode "Droits du service PostgreSQL sur $DossierDonnees, démarrage de $ServicePg, contrôle pg_is_in_recovery() = vrai."
    if ($FichierCle) { Write-Etape $mode "Import de la clé : `"$exeApi`" --importer-cle `"$FichierCle`" (mot de passe tapé par le titulaire)." }
    Write-Host "$mode Simulation terminée : rien n'a été modifié."
    return
}

$confirmation = Read-Host "La base PostgreSQL de CE PC va être remplacée par la copie du principal (l'ancienne est gardée sous $ancien). Taper OUI pour continuer"
if ($confirmation -ne "OUI") { Write-Host "Abandon : rien n'a été modifié."; return }

# Clé des jetons : fichier protégé des secrets (comme sur le principal), lu par le service au prochain démarrage de l'API.
# La valeur passe par l'entrée standard de l'API : ni variable d'environnement, ni argument visible dans la liste des processus.
if (-not (Test-Path $exeApi)) { throw "API introuvable ($exeApi) : installer l'API sur ce PC avant d'enregistrer la clé des jetons." }
$argumentsSecret = @("--definir-secret", "Jwt:Cle")
if ($CompteService) { $argumentsSecret += @("--compte-service", $CompteService) }
$cleJetons | & $exeApi @argumentsSecret
if ($LASTEXITCODE -ne 0) { throw "Clé des jetons non enregistrée (Tracodex.Api.exe --definir-secret, code $LASTEXITCODE) : rien d'autre n'a été modifié." }
$cleJetons = $null
Write-Host "Clé des jetons enregistrée dans le fichier protégé des secrets (empreinte contrôlée)."
if ($cleInterServeurs) {
    $argumentsInter = @("--definir-secret", "InterServeurs:Cle")
    if ($CompteService) { $argumentsInter += @("--compte-service", $CompteService) }
    $cleInterServeurs | & $exeApi @argumentsInter
    if ($LASTEXITCODE -ne 0) { throw "Clé entre serveurs non enregistrée (Tracodex.Api.exe --definir-secret, code $LASTEXITCODE) : rien d'autre n'a été modifié, sauf la clé des jetons déjà enregistrée." }
    $cleInterServeurs = $null
    Write-Host "Clé entre serveurs enregistrée dans le fichier protégé des secrets (empreinte contrôlée)."
}

# 2. API de secours en veille
if (Get-Service $ServiceApi -ErrorAction SilentlyContinue) {
    Stop-Service $ServiceApi -ErrorAction SilentlyContinue
    Set-ServiceApiRelance $ServiceApi
    Write-Host "Service « $ServiceApi » arrêté, démarrage automatique avec relance sur erreur (il sera démarré après le réglage de SecondServeur:AutreServeur)."
}

# 3. Ancien dossier de données gardé
Stop-Service $ServicePg
if (Test-Path $DossierDonnees) { Rename-Item $DossierDonnees $ancien; Write-Host "Ancien dossier gardé : $ancien" }

# 4. Copie de base et réplication continue
$mdpRepl = Read-MotDePasse "Mot de passe du rôle $RoleReplication (donné à preparer-principal.ps1)"
$env:PGPASSWORD = $mdpRepl
try {
    & (Join-Path $PgBin "pg_basebackup.exe") -h $Principal -p $Port -U $RoleReplication -D $DossierDonnees -S $Slot -X stream -R -P -w
    if ($LASTEXITCODE -ne 0) { throw "pg_basebackup a échoué : l'ancien dossier reste disponible sous $ancien (le renommer pour revenir en arrière)." }
} finally { Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue }
# Nom de la copie (réplication synchrone des ventes, factures et registre) : pg_basebackup -R ne l'écrit pas
Write-Host "Nom de la copie pour la réplication synchrone (application_name=$Slot) : $(Set-NomCopieSynchrone $DossierDonnees $Slot)."

# 5. Droits du compte du service, démarrage, contrôle
$compte = (Get-CimInstance Win32_Service -Filter "Name='$ServicePg'").StartName
if ($compte -and $compte -ne "LocalSystem") { & icacls $DossierDonnees /grant "${compte}:(OI)(CI)F" /T /Q | Out-Null }
Start-Service $ServicePg
Start-Sleep -Seconds 5
$mdpSuper = Read-MotDePasse "Mot de passe du superutilisateur PostgreSQL (postgres, le même que sur le principal : la copie est complète)"
$etat = Invoke-Psql -PgBin $PgBin -HostPg "localhost" -Port $Port -User "postgres" -Db "postgres" -MotDePasse $mdpSuper `
    -Sql "SELECT pg_is_in_recovery() || '|' || COALESCE((SELECT status FROM pg_stat_wal_receiver), 'aucune réception')"
Write-Host "Base en lecture seule | réception : $etat"
# Booléen concaténé à un texte : « true » (et non « t »)
if ($etat -notlike "t*|*") { Write-Warning "La base n'est pas en lecture seule : vérifiez standby.signal dans $DossierDonnees." }

# 6. Clé de scellement
if ($FichierCle -and (Test-Path $exeApi)) {
    Write-Host "Import de la clé de scellement : le titulaire tape le mot de passe du fichier."
    & $exeApi --importer-cle $FichierCle
    if ($LASTEXITCODE -ne 0) { Write-Warning "Clé non importée : relancer « `"$exeApi`" --importer-cle `"$FichierCle`" »." }
}
Write-Host "2e serveur prêt. Contrôle : verifier-second-serveur.ps1 -Principal $Principal (relève aussi la version et la clé pour l'écran « 2e serveur »)."
Write-Host "Dans l'appsettings de l'API de CE serveur : « SecondServeur:AutreServeur » = $Principal, puis démarrer le service « $ServiceApi » : l'API démarre en veille (healthcheck : role = veille)."
Write-Host "Sans ce réglage l'API refuse de démarrer sur une base en lecture seule (le service relancé en boucle : ne pas le démarrer avant)."
