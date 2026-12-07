<#
.SYNOPSIS
    Crée la base d'un serveur central de synchronisation NEUF : init database\init\cloud (défaut) ou scripts database\migration\cloud 001 au dernier
    (-ParScripts), contrôles, tests facultatifs.

.DESCRIPTION
    À utiliser pour le parcours E, étape 2 (serveur central). Ne sert jamais sur la base d'une officine.
    Init du central (2026-12-04) : database\init\cloud contient 01_roles_central.sql (rôles sans connexion), 02_schema_central.sql (base complète
    produite par scripts\dev\generer_init_central.ps1, équivalente aux scripts 001 au dernier : test InitCentralEquivalentScriptsTests) et
    03_complements_central.sql (clé secrète des identifiants publics de Qarib tirée au sort, partitions du mois de lot_recu et des 8 jours du journal du réseau). Par défaut, une base neuve est
    créée par ces trois fichiers ; -ParScripts rejoue à la place les scripts numérotés un par un (même résultat, plus long). Refus si
    l'init n'annonce pas le dernier script présent (init en retard). Mise à jour d'un central existant : scripts numérotés, jamais l'init.

    Contrôles avant de commencer :
      - psql trouvé ; scripts cloud trouvés (suite numérotée sans trou à partir de 001) ;
      - PostgreSQL joignable ; le compte propriétaire existe et n'est pas pharma_cloud_api ;
      - la base n'existe pas, ou existe VIDE de tables centrales (refus si elle contient déjà « officine » : jamais de suppression).

    Étapes :
      1. création de la base (propriétaire = -Proprietaire, UTF8) par -CompteAdmin si elle n'existe pas ;
      2. init (01_roles_central.sql, 02_schema_central.sql, 03_complements_central.sql), ou avec -ParScripts les scripts 001 au dernier (103 à ce
         jour) de database\migration\cloud un par un, avec le compte propriétaire. Le script 001 crée le rôle
         applicatif pharma_cloud_api SANS connexion (non propriétaire des tables : la sécurité au niveau des lignes s'applique) ;
         le script 029 crée le rôle de lecture technique pharma_cloud_etat SANS connexion (aucune connexion créée ici) ; le script 030
         crée le rôle des écrans pharma_cloud_ecrans SANS connexion ni droit sur les tables (fonctions cloud_ecran_* seulement) ; le script 037
         crée le réglage (vide) de l'envoi des codes de second facteur, rempli ensuite dans l'écran « Envoi des codes » ;
      3. contrôles : tables centrales et miroir présentes, sécurité au niveau des lignes activée sur les tables de données,
         rôle pharma_cloud_api sans connexion et non propriétaire, rôles pharma_cloud_etat et pharma_cloud_ecrans sans connexion et non propriétaires,
         partitions de lot_recu ;
      4. avec -AvecTests : tests de database\migration\cloud\tests (transaction annulée, rien n'est conservé) ; chacun doit finir par « tous réussis ».
         À lancer sur une base neuve ou une copie, pas sur la production (docs\mise-en-production.md, parcours E, étape 2.2).

    Le mot de passe de pharma_cloud_api n'est PAS fixé par ce script : étape 2.4 du parcours E, par le superutilisateur
    (ALTER ROLE pharma_cloud_api LOGIN ; \password pharma_cloud_api), mot de passe tiré au sort et noté au coffre.

    Mots de passe : jamais en paramètre. Saisie par Read-Host -AsSecureString, transmis par PGPASSWORD au processus enfant
    seulement ; ou pgpass.conf existant ; ou PGPASSWORD déjà défini. Rien n'est écrit sur disque.

    Code de sortie : 0 si tout est bon (ou en simulation), 1 en cas d'échec.

.PARAMETER Base
    Nom de la base centrale (minuscules, chiffres, _).

.PARAMETER Proprietaire
    Compte propriétaire de la base, distinct du rôle applicatif (À CONFIRMER : nom du compte, manuel parcours E étape 1.3).
    Il doit exister. C'est lui qui passe les scripts.

.PARAMETER CompteAdmin
    Compte qui crée la base si elle n'existe pas (défaut : postgres). Inutile si la base existe déjà (vide).
    Peut être le propriétaire lui-même s'il a le droit CREATEDB.

.PARAMETER Hote
    Serveur PostgreSQL (défaut : localhost).

.PARAMETER Port
    Port PostgreSQL (défaut : 5432).

.PARAMETER AvecTests
    Lance aussi les tests de database\migration\cloud\tests (transaction annulée).

.PARAMETER ParScripts
    Rejoue les scripts database\migration\cloud 001 au dernier au lieu de l'init (même base, plus long ; utile si l'init est en retard).

.PARAMETER PgBin
    Dossier bin de PostgreSQL (défaut : version la plus récente de C:\Program Files\PostgreSQL).

.EXAMPLE
    .\database\init\cloud\00_creer_base_centrale.ps1 -Base tracodex_central -Proprietaire central_proprietaire
    Crée la base par l'init du central (équivalent aux scripts 001 au dernier, 090 à ce jour).

.EXAMPLE
    .\database\init\cloud\00_creer_base_centrale.ps1 -Base tracodex_central -Proprietaire central_proprietaire -AvecTests -WhatIf
    Montre le plan (avec les tests) sans rien créer.

.NOTES
    Si PowerShell refuse le script : powershell -ExecutionPolicy Bypass -File .\database\init\cloud\00_creer_base_centrale.ps1 ...
    Documentation : docs\scripts-base-de-donnees.md
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param(
    [Parameter(Mandatory = $true)][string]$Base,
    [Parameter(Mandatory = $true)][string]$Proprietaire,
    [string]$CompteAdmin = "postgres",
    [string]$Hote = "localhost",
    [int]$Port = 5432,
    [switch]$AvecTests,
    [switch]$ParScripts,
    [string]$PgBin = "",
    [string]$DossierDepot = ""
)

$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "..\..\..\scripts\mep\outils_mep.ps1")
if (-not $DossierDepot) { $DossierDepot = Split-Path (Split-Path (Split-Path $PSScriptRoot -Parent) -Parent) -Parent }
$RoleCloud = "pharma_cloud_api"
$RoleEtat = "pharma_cloud_etat"     # script 029 : lecture technique seule, sans connexion (connexion décidée au déploiement)
$RoleEcrans = "pharma_cloud_ecrans" # script 030 : écrans du central, sans connexion ni droit sur les tables (connexion décidée au déploiement)

Invoke-Principal {
    Write-Etape "Contrôles préalables (sans connexion à la base)"
    Test-NomBase $Base
    Test-NomBase $Proprietaire
    if ($Proprietaire -eq $RoleCloud) { throw "Le propriétaire de la base ne peut pas être $RoleCloud (rôle applicatif, non propriétaire)." }
    Initialize-OutilsMep -PgBin $PgBin -Hote $Hote -Port $Port -Simulation $WhatIfPreference

    $dossierCloud = Join-Path $DossierDepot "database\migration\cloud"
    $scripts = Get-ScriptsNumerotes $dossierCloud
    for ($i = 0; $i -lt $scripts.Count; $i++) {
        if ([int]$scripts[$i].Name.Substring(0, 3) -ne ($i + 1)) { throw "Suite des scripts cloud interrompue : « $($scripts[$i].Name) » trouvé à la place du numéro $('{0:000}' -f ($i + 1))." }
    }
    Write-Ok "$($scripts.Count) scripts cloud (001 à $($scripts[-1].Name.Substring(0,3))) dans $dossierCloud."
    $dernierScript = $scripts[-1].Name.Substring(0, 3)
    $fichiersInit = @()
    if (-not $ParScripts) {
        $dossierInit = Join-Path $DossierDepot "database\init\cloud"
        $fichiersInit = @("01_roles_central.sql", "02_schema_central.sql", "03_complements_central.sql") | ForEach-Object { Join-Path $dossierInit $_ }
        foreach ($f in $fichiersInit) { if (-not (Test-Path -LiteralPath $f)) { throw "Init du central incomplet : « $f » introuvable (ou relancer avec -ParScripts)." } }
        $entete = (Get-Content -LiteralPath $fichiersInit[1] -TotalCount 20 -Encoding UTF8) -join "`n"
        if ($entete -notmatch "001 \u00e0 $dernierScript\b") {
            throw "L'init du central n'annonce pas le dernier script ($dernierScript) : il est en retard (régénérer avec scripts\dev\generer_init_central.ps1, ou relancer avec -ParScripts). Rien n'a été créé."
        }
        Write-Ok "Init du central à jour (scripts 001 à $dernierScript) dans $dossierInit."
    }
    $tests = @()
    if ($AvecTests) {
        $dossierTests = Join-Path $dossierCloud "tests"
        $tests = @(Get-ScriptsNumerotes $dossierTests)
        Write-Ok "$($tests.Count) fichiers de test dans $dossierTests."
    }

    $connexionAdmin = Request-MotDePasse -Compte $CompteAdmin -Invite "Mot de passe PostgreSQL du compte $CompteAdmin"
    $baseExiste = $false
    if ($connexionAdmin) {
        Write-Etape "Contrôles du serveur"
        $version = Get-Scalaire -Compte $CompteAdmin -Base "postgres" -Sql "SHOW server_version"
        # Scripts 020 et suivants (jusqu'à 031) : PostgreSQL 18 exigé (RETURNING old/new) ; refus avant toute création
        $versionNum = Get-Scalaire -Compte $CompteAdmin -Base "postgres" -Sql "SHOW server_version_num"
        if ([int]$versionNum -lt 180000) {
            throw "PostgreSQL 18 ou plus récent exigé pour le serveur central (scripts 020 à 031 : RETURNING old/new) ; ce serveur est en version $version. Rien n'a été créé."
        }
        Write-Ok "PostgreSQL joignable ($Hote`:$Port), version $version."
        if ((Get-Scalaire -Compte $CompteAdmin -Base "postgres" -Sql "SELECT count(*) FROM pg_roles WHERE rolname = '$Proprietaire'") -eq "0") {
            throw "Le compte propriétaire « $Proprietaire » n'existe pas. Le créer d'abord (parcours E, étape 1.3), il n'est pas créé par ce script."
        }
        Write-Ok "Compte propriétaire $Proprietaire présent."
        $baseExiste = (Get-Scalaire -Compte $CompteAdmin -Base "postgres" -Sql "SELECT count(*) FROM pg_database WHERE datname = '$Base'") -ne "0"
    }
    else { Write-Simul "Pas de mot de passe disponible : contrôles du serveur non exécutés." }

    if ($Proprietaire -ne $CompteAdmin) { [void](Request-MotDePasse -Compte $Proprietaire -Invite "Mot de passe PostgreSQL du compte propriétaire $Proprietaire") }

    if ($baseExiste) {
        $deja = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tablename IN ('officine', 'cloud_table_miroir', 'lot_recu')"
        if ($deja -ne "0") { throw "La base « $Base » contient déjà des tables centrales : ce script ne crée qu'un serveur central NEUF et ne supprime rien. Mise à jour du central : parcours E, étape 9." }
        Write-Ok "La base « $Base » existe, sans table centrale : elle sera utilisée."
    }

    Write-Etape "Création"
    if ($PSCmdlet.ShouldProcess("serveur ${Hote}:$Port", "créer la base centrale « $Base » ($(if ($ParScripts) { 'scripts cloud' } else { 'init du central, scripts' }) 001 à $dernierScript$(if ($AvecTests) { ', tests' }))")) {
        if (-not $baseExiste) {
            [void](Invoke-Psql -Compte $CompteAdmin -Base "postgres" -Arguments @("-c", "CREATE DATABASE `"$Base`" OWNER `"$Proprietaire`" ENCODING 'UTF8' TEMPLATE template0"))
            Write-Ok "Base « $Base » créée (propriétaire $Proprietaire, UTF8)."
        }
        if ($ParScripts) {
            foreach ($s in $scripts) {
                [void](Invoke-Psql -Compte $Proprietaire -Base $Base -Arguments @("-f", $s.FullName))
                Write-Info $s.Name
            }
            Write-Ok "$($scripts.Count) scripts cloud passés sans erreur."
        }
        else {
            foreach ($f in $fichiersInit) {
                [void](Invoke-Psql -Compte $Proprietaire -Base $Base -Arguments @("-f", $f))
                Write-Info (Split-Path $f -Leaf)
            }
            Write-Ok "Init du central passé sans erreur (équivalent aux scripts 001 à $dernierScript)."
        }

        Write-Etape "Contrôles"
        $manque = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM (VALUES ('officine'), ('certificat'), ('code_activation'), ('journal_securite'), ('officine_epoque'), ('lot_recu'), ('cloud_table_miroir')) v(t) WHERE to_regclass('public.' || v.t) IS NULL"
        if ($manque -ne "0") { throw "$manque table(s) centrale(s) manquante(s) après les scripts." }
        $miroirs = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM cloud_table_miroir"
        if ([int]$miroirs -lt 1) { throw "Le catalogue des tables miroir est vide." }
        Write-Ok "Tables centrales présentes ; catalogue des tables miroir : $miroirs."
        $sansRls = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_class c WHERE c.relnamespace = 'public'::regnamespace AND c.relkind IN ('r', 'p') AND NOT c.relispartition AND c.relname IN (SELECT nom_table FROM cloud_table_miroir) AND NOT (c.relrowsecurity AND c.relforcerowsecurity)"
        if ($sansRls -ne "0") { throw "$sansRls table(s) miroir sans sécurité au niveau des lignes forcée." }
        Write-Ok "Sécurité au niveau des lignes forcée sur toutes les tables miroir."
        $role = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT rolcanlogin::text FROM pg_roles WHERE rolname = '$RoleCloud'"
        if ($role -eq "") { throw "Le rôle $RoleCloud n'a pas été créé par le script 001." }
        $proprio = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tableowner = '$RoleCloud'"
        if ($proprio -ne "0") { throw "$RoleCloud est propriétaire de $proprio table(s) : la sécurité au niveau des lignes ne s'appliquerait pas." }
        Write-Ok "Rôle $RoleCloud présent (connexion possible : $role), propriétaire d'aucune table. Le mot de passe se règle à l'étape 2.4 du parcours E."
        $etat = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_roles WHERE rolname = '$RoleEtat' AND NOT rolsuper AND NOT rolbypassrls"
        if ($etat -eq "0") { throw "Le rôle $RoleEtat n'a pas été créé par le script 029 (ou il est superutilisateur / BYPASSRLS)." }
        $proprio = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_tables WHERE schemaname = 'public' AND tableowner = '$RoleEtat'"
        if ($proprio -ne "0") { throw "$RoleEtat est propriétaire de $proprio table(s)." }
        $connexionEtat = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT rolcanlogin::text FROM pg_roles WHERE rolname = '$RoleEtat'"
        Write-Ok "Rôle $RoleEtat présent (connexion possible : $connexionEtat), propriétaire d'aucune table. Aucune connexion n'est créée par ce script."
        $ecrans = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_roles WHERE rolname = '$RoleEcrans' AND NOT rolcanlogin AND NOT rolsuper AND NOT rolbypassrls"
        if ($ecrans -eq "0") { throw "Le rôle $RoleEcrans n'a pas été créé par le script 030 (ou il a une connexion, ou il est superutilisateur / BYPASSRLS)." }
        $droits = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_class c WHERE c.relnamespace = 'public'::regnamespace AND c.relkind IN ('r', 'p', 'v') AND (has_table_privilege('$RoleEcrans', c.oid, 'SELECT, INSERT, UPDATE, DELETE') OR has_any_column_privilege('$RoleEcrans', c.oid, 'SELECT'))"
        if ($droits -ne "0") { throw "$RoleEcrans a un droit direct sur $droits table(s) : seules les fonctions cloud_ecran_* lui sont permises." }
        Write-Ok "Rôle $RoleEcrans présent, sans connexion, sans aucun droit sur les tables (fonctions cloud_ecran_* seulement). Aucune connexion ni compte distant n'est créé par ce script."
        # Script 037 (lot S7.6) : réglage unique de l'envoi des codes, vide (à remplir dans l'écran « Envoi des codes » ; jamais de mot de passe ici)
        $reglage = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM parametre_envoi_codes WHERE id = 1"
        if ($reglage -ne "1") { throw "Réglage de l'envoi des codes (parametre_envoi_codes, script 037) absent." }
        Write-Ok "Réglage de l'envoi des codes présent (canal, serveur d'e-mail et mot de passe à renseigner dans l'écran « Envoi des codes » des écrans du central)."
        # Script 038 (reste S7.2 et S7.3) : remise à zéro d'un mot de passe (éditeur), retrait d'un rattachement et message aux postes (titulaire)
        $s7reste = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname IN ('cloud_ecran_remise_mot_de_passe', 'cloud_ecran_titulaire_retirer_officine', 'cloud_ecran_titulaire_envoyer_message') AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE')"
        if ($s7reste -ne "3") { throw "Fonctions du script 038 (remise à zéro d'un mot de passe, retrait d'un rattachement, message aux postes) absentes ou non accordées à $RoleEcrans." }
        Write-Ok "Remise à zéro d'un mot de passe (éditeur), retrait d'un rattachement et message aux postes (titulaire) : fonctions présentes."
        # Script 039 : création d'un compte distant par l'éditeur depuis l'écran « Comptes »
        $creation = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_compte_creer' AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE')"
        if ($creation -ne "1") { throw "Fonction du script 039 (création d'un compte par l'éditeur) absente ou non accordée à $RoleEcrans." }
        Write-Ok "Création d'un compte par l'éditeur (écran « Comptes ») : fonction présente."
        # Script 040 : import de comptes, durée de vie du mot de passe provisoire, déconnexion après inactivité par rôle
        $s040 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname IN ('cloud_ecran_comptes_apercu', 'cloud_ecran_comptes_importer', 'cloud_ecran_comptes_liste', 'cloud_ecran_comptes_noter_envoi', 'cloud_ecran_comptes_destinataire_remise', 'cloud_ecran_provisoire_duree_lire', 'cloud_ecran_provisoire_duree_enregistrer', 'cloud_ecran_inactivite_lire', 'cloud_ecran_inactivite_enregistrer') AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE')"
        if ($s040 -ne "9") { throw "Fonctions du script 040 (import de comptes, durée du mot de passe provisoire, inactivité) absentes ou non accordées à $RoleEcrans." }
        $reglage040 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT duree_provisoire_jours || '/' || inactivite_editeur_minutes || '/' || inactivite_titulaire_minutes FROM parametre_envoi_codes WHERE id = 1"
        Write-Ok "Import de comptes, mot de passe provisoire (jours) et inactivité éditeur / titulaire (minutes) : $reglage040 (réglables dans « Envoi des codes »)."
        # Script 047 (réseau RS3a) : référentiel géographique de référence, charte version 1 (version 2 publiée par le 078), écrans des réseaux par défaut du titulaire
        $s047 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM ref_commune) || '/' || (SELECT count(*) FROM ref_wilaya WHERE region_code IS NOT NULL) || '/' || (SELECT count(*) FROM reseau_charte) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname IN ('cloud_ecran_titulaire_reseaux', 'cloud_ecran_titulaire_charte', 'cloud_ecran_titulaire_signer_charte', 'cloud_ecran_titulaire_adherer_reseau', 'cloud_ecran_titulaire_quitter_reseau') AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE'))"
        if ($s047 -ne "1541/69/2/5") { throw "Scripts 047 et 078 incomplets (communes / wilayas rattachées à une région / versions de la charte / fonctions des écrans) : $s047 au lieu de 1541/69/2/5." }
        Write-Ok "Réseaux par défaut : 1 541 communes et 69 wilayas de référence, charte versions 1 et 2, cinq fonctions des écrans du titulaire."
        # Script 078 : charte version 2 (engagement de réciprocité retiré) qui garde les signatures de la version 1 ; fonction du poste accordée à l'API des postes seulement
        $s078 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM reseau_charte WHERE version = 2 AND signatures_anterieures_valables) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_charte_valable' AND has_function_privilege('pharma_cloud_api', oid, 'EXECUTE') AND NOT has_function_privilege('$RoleEcrans', oid, 'EXECUTE'))"
        if ($s078 -ne "1/1") { throw "Script 078 incomplet (charte version 2 qui garde les signatures / fonction du poste pour l'API des postes seulement) : $s078 au lieu de 1/1." }
        Write-Ok "Charte des réseaux version 2 : engagement de réciprocité retiré, signatures de la version 1 toujours valables (aucune nouvelle signature)."
        # Script 049 (réseau RS3b) : réseaux d'entraide, neuf fonctions des écrans du titulaire, aucune table accessible directement
        $s049 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname LIKE 'cloud\_ecran\_titulaire\_entraide\_%' AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE')"
        if ($s049 -ne "9") { throw "Script 049 incomplet : $s049 fonction(s) des réseaux d'entraide accordée(s) à $RoleEcrans au lieu de 9." }
        Write-Ok "Réseaux d'entraide : neuf fonctions des écrans du titulaire."
        # Script 051 (RS3d) : version de la référence des référentiels, réception des empreintes (API) et écrans du titulaire ; publication
        # d'une nouvelle référence réservée au propriétaire (aucun droit accordé)
        $s051 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM referentiel_version) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname IN ('cloud_ecran_titulaire_referentiels', 'cloud_ecran_titulaire_proposer_referentiel') AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE')) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_referentiel_publier' AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE'))"
        if ($s051 -ne "1/2/0") { throw "Script 051 incomplet (version de la référence / fonctions des écrans / publication fermée aux écrans) : $s051 au lieu de 1/2/0." }
        Write-Ok "Référentiels proposés par le central : version de la référence, deux fonctions des écrans du titulaire, publication réservée au propriétaire."
        # Script 052 : écrans de l'éditeur (noms refusés des réseaux d'entraide, publication de la référence des référentiels)
        $s052 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM referentiel_version_historique) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname IN ('cloud_ecran_nomrefuse_liste', 'cloud_ecran_nomrefuse_ajouter', 'cloud_ecran_nomrefuse_retirer', 'cloud_ecran_reference_versions', 'cloud_ecran_reference_publier') AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE'))"
        if ($s052 -ne "1/5") { throw "Script 052 incomplet (historique des versions / fonctions des écrans de l'éditeur) : $s052 au lieu de 1/5." }
        Write-Ok "Écrans de l'éditeur : noms refusés et référence des référentiels (cinq fonctions), historique des versions amorcé."
        # Script 053 (RS3c) : votes, signalements, plaintes et sanctions ; huit fonctions des écrans du titulaire, deux de l'éditeur ; type d'ordre « reseau_message »
        $s053 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND (proname LIKE 'cloud\_ecran\_titulaire\_reseau\_%' OR proname LIKE 'cloud\_ecran\_editeur\_reseau\_%') AND proname NOT LIKE '%\_rs4\_%' AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE')) || '/' || (SELECT count(*) FROM pg_constraint WHERE conname = 'ck_ordre_central_type' AND pg_get_constraintdef(oid) LIKE '%''reseau_message''%')"
        # Fonctions RS4 (cloud_ecran_editeur_reseau_rs4_*, scripts 062 et suivants) exclues : contrôlées à part ($s062)
        if ($s053 -ne "14/1") { throw "Script 053 (et 060) incomplet (fonctions des écrans du réseau RS3c et des fautes graves / type d'ordre reseau_message) : $s053 au lieu de 14/1." }
        Write-Ok "Votes, signalements, plaintes et sanctions des réseaux : fonctions des écrans du titulaire et de l'éditeur, notifications aux postes."
        # Script 055 : droit « reseaux » permis, et plus aucun écran des réseaux n'ouvre l'officine avec « ordres »
        $s055 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM pg_constraint WHERE conname = 'ck_compte_officine_droits' AND pg_get_constraintdef(oid) LIKE '%''reseaux''%') || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND (proname LIKE 'cloud\_ecran\_titulaire\_reseau%' OR proname LIKE 'cloud\_ecran\_titulaire\_entraide%' OR proname IN ('cloud_ecran_titulaire_charte', 'cloud_ecran_titulaire_signer_charte', 'cloud_ecran_titulaire_adherer_reseau', 'cloud_ecran_titulaire_quitter_reseau')) AND prosrc ~ 'cloud_ecran_ouvrir_titulaire\([^;]*?''ordres''')"
        if ($s055 -ne "1/0") { throw "Script 055 incomplet (droit reseaux permis / écrans des réseaux encore ouverts avec « ordres ») : $s055 au lieu de 1/0." }
        Write-Ok "Droit « Réseaux d'officines » : permis, exigé par les écrans des réseaux (les référentiels gardent « ordres »)."
        # Script 056 : résumé des réseaux pour le menu « Réseaux » du titulaire
        $s056 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_reseaux_resume' AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE')"
        if ($s056 -ne "1") { throw "Fonction du script 056 (résumé des réseaux du titulaire) absente ou non accordée à $RoleEcrans." }
        Write-Ok "Menu « Réseaux » du titulaire : résumé des réseaux de ses officines."
        # Script 057 : lecture obligatoire de la charte (fonction de lecture accordée aux écrans, tables sans droit direct)
        $s057 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_charte_lire' AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE')) || '/' || (SELECT count(*) FROM reseau_charte_reglage) || '/' || (CASE WHEN has_table_privilege('$RoleEcrans', 'reseau_charte_lecture', 'INSERT') THEN 1 ELSE 0 END)"
        if ($s057 -ne "1/1/0") { throw "Script 057 incomplet (lecture de la charte : fonction accordée / réglage / droit direct sur les lectures) : $s057 au lieu de 1/1/0." }
        Write-Ok "Charte des réseaux : lecture par parties obligatoire avant la signature (temps minimal réglable, 120 s par défaut)."
        # Scripts 058 à 061 : corrections des revues des réseaux (membres actifs, votes secrets, groupe confirmé, faute grave)
        $s058 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_entraide_membres_actifs') || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_titulaire_entraide_quitter' AND prosrc LIKE '%cloud_entraide_dissoudre_si_seul%')"
        if ($s058 -ne "1/1") { throw "Script 058 incomplet (membres actifs / départ d'un réseau d'entraide) : $s058 au lieu de 1/1." }
        $s059 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relname IN ('reseau_vote_votant', 'reseau_vote_decompte', 'reseau_fait_retenu')) || '/' || (SELECT count(*) FROM reseau_vote_bulletin)"
        if ($s059 -ne "3/0") { throw "Script 059 incomplet (votants, compteurs, périodes retenues / ancienne table des bulletins vidée) : $s059 au lieu de 3/0." }
        $s060 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relname IN ('reseau_groupe_confirmation', 'reseau_faute_grave')) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname IN ('cloud_poste_reseau_groupe_confirmer', 'cloud_poste_reseau_groupe_etat') AND has_function_privilege('pharma_cloud_api', oid, 'EXECUTE'))"
        if ($s060 -ne "2/2") { throw "Script 060 incomplet (confirmation du groupe, fautes graves / fonctions des postes) : $s060 au lieu de 2/2." }
        # Script 061 : « Mes réseaux » du poste (fonction de lecture seule, accordée à l'API des postes seulement)
        $s061 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_mes_reseaux' AND has_function_privilege('pharma_cloud_api', oid, 'EXECUTE')) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_reseau_mes_reseaux' AND has_function_privilege('pharma_cloud_ecrans', oid, 'EXECUTE'))"
        if ($s061 -ne "1/0") { throw "Script 061 incomplet (« Mes réseaux » du poste : fonction accordée à l'API des postes seulement) : $s061 au lieu de 1/0." }
        # Script 062 : recherche dans les réseaux (RS4) : interrupteur FAUX par défaut, fonctions du poste accordées à l'API des postes seulement, de l'éditeur aux écrans seulement
        $s062 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM reseau_rs4_reglage WHERE active) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname IN ('cloud_poste_reseau_zone', 'cloud_poste_reseau_rs4_etat') AND has_function_privilege('pharma_cloud_api', oid, 'EXECUTE') AND NOT has_function_privilege('$RoleEcrans', oid, 'EXECUTE')) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname IN ('cloud_ecran_editeur_reseau_rs4_etat', 'cloud_ecran_editeur_reseau_rs4_regler') AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', oid, 'EXECUTE'))"
        if ($s062 -ne "0/2/2") { throw "Script 062 incomplet (recherche dans les réseaux : interrupteur faux par défaut / fonctions des postes / fonctions de l'éditeur) : $s062 au lieu de 0/2/2." }
        Write-Ok "Recherche dans les réseaux (RS4) installée DÉSACTIVÉE : l'éditeur l'active depuis ses écrans (Recherche réseaux), avec un code de confirmation."
        # Script 065 : codes de second facteur, action notée en clair (statut autre_action) ; fonction accordée aux écrans seulement
        $s065 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'code_second_facteur' AND column_name = 'action_code') || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_code_avec_action' AND has_function_privilege('pharma_cloud_ecrans', oid, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_api', oid, 'EXECUTE'))"
        if ($s065 -ne "1/1") { throw "Script 065 incomplet (action notée sur les codes de second facteur / fonction accordée aux écrans seulement) : $s065 au lieu de 1/1." }
        Write-Ok "Codes de second facteur : action de la demande notée, code d'une autre action refusé avec un statut distinct (autre_action)."
        Write-Ok "Corrections des réseaux : membres actifs, votes secrets séparés des compteurs, groupe confirmé par chaque officine, faute grave soumise à l'éditeur, « Mes réseaux » du poste."
        # Scripts 063 et 064 : pharmacies de garde (tableau par zone, responsables, import contrôlé ; lecture du poste accordée à l'API des postes seulement)
        $s063 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relname IN ('garde', 'garde_responsable', 'garde_import_lot', 'garde_import_ligne')) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_garde_etat' AND has_function_privilege('pharma_cloud_api', oid, 'EXECUTE')) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_poste_garde_etat' AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE')) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname = 'cloud_ecran_garde_import_publier' AND has_function_privilege('$RoleEcrans', oid, 'EXECUTE'))"
        if ($s063 -ne "4/1/0/1") { throw "Scripts 063 et 064 incomplets (pharmacies de garde : tables / lecture du poste pour l'API des postes / lecture du poste fermée aux écrans / publication pour les écrans) : $s063 au lieu de 4/1/0/1." }
        Write-Ok "Pharmacies de garde : tableau par zone (responsables de zone, import contrôlé par l'éditeur, confirmation par l'officine), lecture du poste."
        # Script 066 : exceptions de réglage par réseau (résumé sans droit direct), liste de tous les réseaux et départ depuis le poste (accordés à l'API des postes seulement), fonctions internes fermées
        $s066 = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT (SELECT count(*) FROM pg_class WHERE relnamespace = 'public'::regnamespace AND relname = 'reseau_exception_cercle' AND NOT has_table_privilege('pharma_cloud_api', oid, 'SELECT') AND NOT has_table_privilege('pharma_cloud_ecrans', oid, 'SELECT')) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname IN ('cloud_poste_reseau_liste', 'cloud_poste_reseau_quitter') AND has_function_privilege('pharma_cloud_api', oid, 'EXECUTE') AND NOT has_function_privilege('pharma_cloud_ecrans', oid, 'EXECUTE')) || '/' || (SELECT count(*) FROM pg_proc WHERE pronamespace = 'public'::regnamespace AND proname IN ('cloud_reseau_reglage', 'cloud_reseau_actif') AND (has_function_privilege('pharma_cloud_api', oid, 'EXECUTE') OR has_function_privilege('pharma_cloud_ecrans', oid, 'EXECUTE')))"
        if ($s066 -ne "1/2/0") { throw "Script 066 incomplet (résumé des exceptions sans droit direct / liste et départ accordés à l'API des postes seulement / fonctions internes fermées) : $s066 au lieu de 1/2/0." }
        Write-Ok "Réseaux par poste : exceptions de réglage par réseau, liste de tous les réseaux et départ d'un réseau depuis le poste (règles des écrans du titulaire)."
        $parts = Get-Scalaire -Compte $Proprietaire -Base $Base -Sql "SELECT count(*) FROM pg_inherits WHERE inhparent = 'public.lot_recu'::regclass"
        Write-Ok "Partitions de lot_recu : $parts."

        if ($AvecTests) {
            Write-Etape "Tests SQL (transaction annulée)"
            foreach ($t in $tests) {
                $r = Invoke-Psql -Compte $Proprietaire -Base $Base -Arguments @("-f", $t.FullName)
                # psql terminé sans erreur (Invoke-Psql, ON_ERROR_STOP) ET dernière ligne de la sortie « … tous réussis … » (format commun
                # des tests : « Tests NNN : tous réussis (transaction annulée) », test d'architecture ScriptsMepTests)
                $derniere = @($r.Lignes | Where-Object { $_.Trim() }) | Select-Object -Last 1
                if ("$derniere" -notmatch "tous r\u00e9ussis") { throw "Le test $($t.Name) ne s'est pas terminé par « tous réussis » :`n$($r.Texte)" }
                Write-Info "$($t.Name) : tous réussis"
            }
            Write-Ok "$($tests.Count) fichiers de test réussis."
        }

        Write-Etape "Résumé"
        Write-Info "Base centrale « $Base » créée et vérifiée ($(if ($ParScripts) { 'scripts' } else { 'init, équivalent aux scripts' }) 001 à $dernierScript)."
        Write-Info "Suite : parcours E, étape 2.4 (mot de passe de $RoleCloud par le superutilisateur), puis étape 3."
    }
    else {
        if (-not $baseExiste) { Write-Simul "CREATE DATABASE $Base OWNER $Proprietaire ENCODING 'UTF8' TEMPLATE template0 (compte $CompteAdmin)" }
        if ($ParScripts) { foreach ($s in $scripts) { Write-Simul "$($s.Name) (compte $Proprietaire)" } }
        else { foreach ($f in $fichiersInit) { Write-Simul "init\$(Split-Path $f -Leaf) (compte $Proprietaire)" } }
        Write-Simul "Contrôles : tables centrales, sécurité au niveau des lignes, rôles $RoleCloud, $RoleEtat et $RoleEcrans"
        foreach ($t in $tests) { Write-Simul "test $($t.Name) (compte $Proprietaire)" }
    }
}
