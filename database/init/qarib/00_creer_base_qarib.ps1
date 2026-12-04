<#
.SYNOPSIS
    Crée la base du service patient « qarib_patient » (Tracodex Qarib) NEUVE : init database\init\qarib\01_schema_patient.sql, contrôles.

.DESCRIPTION
    Ne sert jamais sur la base d'une officine ni sur celle du serveur central. Le service patient tourne sur sa propre machine, avec sa propre base.

    Contrôles avant de commencer :
      - psql trouvé ; 01_schema_patient.sql trouvé ;
      - PostgreSQL joignable ; le compte propriétaire existe et n'est pas qarib_patient_app ;
      - la base n'existe pas, ou existe VIDE de tables du service patient (refus si elle contient déjà « compte » : jamais de suppression).

    Étapes :
      1. création de la base (propriétaire = -Proprietaire, UTF8) par -CompteAdmin si elle n'existe pas ;
      2. 01_schema_patient.sql avec le compte propriétaire : il crée le rôle applicatif qarib_patient_app SANS connexion, NON propriétaire des
         tables, sans droit de définition (SELECT, INSERT, UPDATE, DELETE seulement) ;
      3. contrôles : tables présentes, rôle qarib_patient_app sans connexion, non superutilisateur, sans BYPASSRLS, propriétaire d'aucune table,
         sans droit de création dans le schéma public.

    Le mot de passe et la connexion (LOGIN) de qarib_patient_app ne sont PAS posés par ce script : le superutilisateur le fait ensuite
    (ALTER ROLE qarib_patient_app LOGIN PASSWORD '<mot de passe de 20 caractères au moins, noté au coffre>'), hors dépôt. Les clés du service
    (chiffrement du téléphone, empreinte HMAC) ne sont pas dans la base : variables d'environnement du service (database\migration\qarib\README.md).

    Mots de passe : jamais en paramètre. Saisie par Read-Host -AsSecureString, transmis par PGPASSWORD au processus enfant
    seulement ; ou pgpass.conf existant ; ou PGPASSWORD déjà défini. Rien n'est écrit sur disque.

    Code de sortie : 0 si tout est bon (ou en simulation), 1 en cas d'échec.

.PARAMETER Base
    Nom de la base à créer (défaut : qarib_patient).

.PARAMETER Proprietaire
    Compte propriétaire de la base (existant ; jamais le rôle applicatif).

.PARAMETER CompteAdmin
    Compte qui crée la base (défaut : postgres).

.PARAMETER PgBin
    Dossier bin de PostgreSQL (défaut : la version la plus récente de C:\Program Files\PostgreSQL).

.PARAMETER DossierDepot
    Racine du dépôt ou de la livraison, là où se trouve database\init\qarib (défaut : le dépôt de ce script).

.EXAMPLE
    .\database\init\qarib\00_creer_base_qarib.ps1 -Proprietaire qarib_proprietaire -WhatIf

.EXAMPLE
    .\database\init\qarib\00_creer_base_qarib.ps1 -Base qarib_patient -Proprietaire qarib_proprietaire

.NOTES
    Si PowerShell refuse le script : powershell -ExecutionPolicy Bypass -File .\database\init\qarib\00_creer_base_qarib.ps1 ...
    Script du PC des sources et du serveur patient : non livré en officine.
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param(
    [string]$Base = "qarib_patient",
    [Parameter(Mandatory = $true)][string]$Proprietaire,
    [string]$CompteAdmin = "postgres",
    [string]$Hote = "localhost",
    [int]$Port = 5432,
    [string]$PgBin = "",
    [string]$DossierDepot = ""
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "..\..\..\scripts\mep\outils_mep.ps1")
if (-not $DossierDepot) { $DossierDepot = Split-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) -Parent }
$RoleApp = "qarib_patient_app"

Invoke-Principal {
    Write-Etape "Contrôles préalables (sans connexion à la base)"
    Test-NomBase $Base
    Test-NomBase $Proprietaire
    if ($Proprietaire -eq $RoleApp) { throw "Le propriétaire de la base ne peut pas être $RoleApp (rôle applicatif, sans droit de définition)." }
    Initialize-OutilsMep -PgBin $PgBin -Hote $Hote -Port $Port -Simulation $WhatIfPreference

    $schema = Join-Path $DossierDepot "database\init\qarib\01_schema_patient.sql"
    if (-not (Test-Path -LiteralPath $schema)) { throw "Init du service patient introuvable : $schema" }
    Write-Ok "Init du service patient : $schema"

    $connexionAdmin = Request-MotDePasse -Compte $CompteAdmin -Invite "Mot de passe PostgreSQL du compte $CompteAdmin"
    $baseExiste = $false
    if ($connexionAdmin) {
        Write-Etape "Contrôles du serveur"
        $version = Get-Scalaire -Compte $CompteAdmin -Base "postgres" -Sql "SHOW server_version"
        Write-Ok "PostgreSQL joignable ($Hote`:$Port), version $version."
        if ((Get-Scalaire -Compte $CompteAdmin -Base "postgres" -Sql "SELECT count(*) FROM pg_roles WHERE rolname = '$Proprietaire'") -eq "0") {
            throw "Le compte propriétaire « $Proprietaire » n'existe pas. Le créer d'abord, il n'est pas créé par ce script."
        }
        Write-Ok "Compte propriétaire $Proprietaire présent."
        $baseExiste = (Get-Scalaire -Compte $CompteAdmin -Base "postgres" -Sql "SELECT count(*) FROM pg_database WHERE datname = '$Base'") -ne "0"
    }
    else { Write-Simul "Pas de mot de passe disponible : contrôles du serveur non exécutés." }

    if ($Proprietaire -ne $CompteAdmin) { [void](Request-MotDePasse -Compte $Proprietaire -Invite "Mot de passe PostgreSQL du compte propriétaire $Proprietaire") }

    if ($baseExiste) {
        $deja = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tablename IN ('compte', 'appareil', 'session', 'ordonnance')"
        if ($deja -ne "0") { throw "La base « $Base » contient déjà des tables du service patient : ce script ne crée qu'une base NEUVE et ne supprime rien." }
        Write-Ok "La base « $Base » existe, sans table du service patient : elle sera utilisée."
    }

    Write-Etape "Création"
    if ($PSCmdlet.ShouldProcess("serveur ${Hote}:$Port", "créer la base du service patient « $Base »")) {
        if (-not $baseExiste) {
            [void](Invoke-Psql -Compte $CompteAdmin -Base "postgres" -Arguments @("-c", "CREATE DATABASE `"$Base`" OWNER `"$Proprietaire`" ENCODING 'UTF8' TEMPLATE template0"))
            Write-Ok "Base « $Base » créée (propriétaire $Proprietaire, UTF8)."
        }
        [void](Invoke-Psql -Compte $Proprietaire -Base $Base -Arguments @("-f", $schema))
        Write-Ok "01_schema_patient.sql passé sans erreur."

        Write-Etape "Contrôles"
        $manque = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM (VALUES ('compte'), ('appareil'), ('session'), ('consentement'), ('activation'), ('ordonnance'), ('relais_sortant')) v(t) WHERE to_regclass('public.' || v.t) IS NULL"
        if ($manque -ne "0") { throw "$manque table(s) du service patient manquante(s) après l'init." }
        Write-Ok "Tables du service patient présentes."
        $role = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_roles WHERE rolname = '$RoleApp' AND NOT rolcanlogin AND NOT rolsuper AND NOT rolbypassrls AND NOT rolcreatedb AND NOT rolcreaterole"
        if ($role -ne "1") { throw "Le rôle $RoleApp est absent, ou il a une connexion, ou il est superutilisateur / BYPASSRLS / CREATEDB / CREATEROLE." }
        $proprio = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tableowner = '$RoleApp'"
        if ($proprio -ne "0") { throw "$RoleApp est propriétaire de $proprio table(s) : il aurait un droit de définition." }
        $ddl = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT has_schema_privilege('$RoleApp', 'public', 'CREATE')::text"
        if ($ddl -ne "false") { throw "$RoleApp peut créer des objets dans le schéma public : aucun droit de définition ne doit lui être accordé." }
        Write-Ok "Rôle $RoleApp présent, sans connexion, propriétaire d'aucune table, sans droit de création. Aucun mot de passe n'est posé par ce script."

        Write-Etape "Résumé"
        Write-Info "Base du service patient « $Base » créée et vérifiée."
        Write-Info "Suite : connexion du rôle $RoleApp posée par le superutilisateur, hors dépôt (ALTER ROLE $RoleApp LOGIN PASSWORD '...'), puis clés du service (database\migration\qarib\README.md)."
    }
    else {
        if (-not $baseExiste) { Write-Simul "CREATE DATABASE $Base OWNER $Proprietaire ENCODING 'UTF8' TEMPLATE template0 (compte $CompteAdmin)" }
        Write-Simul "init\qarib\01_schema_patient.sql (compte $Proprietaire)"
        Write-Simul "Contrôles : tables du service patient, rôle $RoleApp sans connexion ni droit de définition"
    }
}
