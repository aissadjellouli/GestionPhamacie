<#
.SYNOPSIS
    Crée une base NEUVE d'officine : rôle pharma_app, base, structure, référentiel de départ, séparation des rôles.

.DESCRIPTION
    À utiliser pour une installation neuve (manuel de mise en production, parcours A, étapes 2.2 et 3).
    Ne sert JAMAIS à une base existante : si la base existe déjà, le script refuse et ne supprime rien.

    Contrôles avant de commencer (rien n'est créé si l'un échoue) :
      - psql, pg_dump, pg_restore trouvés ;
      - les fichiers database\init\officine\01_schema.sql et 03_seed_referentiel.sql citent « 001 à NNN », NNN étant le dernier
        script numéroté de database\migration\officine (sinon l'init est en retard : refus) ;
      - PostgreSQL répond ; la base n'existe pas ; le compte d'administration peut créer la base (et, sans
        -SansSeparationRoles, est superutilisateur).

    Étapes :
      1. rôle pharma_app (créé avec LOGIN et CREATEDB s'il manque ; CREATEDB ajouté s'il manque) ;
      2. CREATE DATABASE <Base> OWNER pharma_app ENCODING UTF8 ;
      3. database\init\officine\01_schema.sql (compte pharma_app) ;
      4. fuseau horaire de la base : database\init\officine\02_fuseau_horaire.sql (copie du script 083, non repris dans 01_schema.sql) ;
      5. database\init\officine\03_seed_referentiel.sql (référentiel de départ, compte « titulaire ») ;
      6. séparation des rôles : database\init\officine\04_111b_roles_integrite.sql, compte superutilisateur
      6 bis. droit de lire l'identifiant de la base : database\init\officine\05_163b_droit_identifiant_base.sql, compte superutilisateur
      6 ter. droit de promouvoir la base (promotion automatique du 2e serveur) : database\init\officine\06_166b_droit_promotion_base.sql,
         compte superutilisateur
      6 quater. visibilité des connexions pour la sonde de sécurité de la base : database\init\officine\07_245b_connexions_visibles_sonde.sql,
         compte superutilisateur
         (sauf -SansSeparationRoles : les journaux ne sont alors PAS protégés) ;
      7. vérifications finales : objets_encore_a_pharma_app = 0 (si séparé), comptages de référence
         (69 wilayas rattachées à une région, 548 daïras, 1 541 communes, rôles, utilisateurs, ventes = 0), lecture et écriture par pharma_app, droits sur les journaux.

    Le script 101b (suppression de num_facture_chifa) n'est JAMAIS lancé par ce script.

    Mots de passe : jamais en paramètre. Ils sont saisis (Read-Host -AsSecureString), gardés en mémoire du
    processus et transmis à PostgreSQL par la variable PGPASSWORD du processus enfant. Si PGPASSWORD est déjà défini
    ou si un fichier pgpass.conf existe, rien n'est demandé. Si pharma_app n'existe pas, le script demande le
    mot de passe à lui donner (12 caractères au moins, propre à cette pharmacie, à noter au coffre).

    Code de sortie : 0 si tout est bon (ou en simulation), 1 en cas d'échec.

.PARAMETER Base
    Nom de la base à créer (minuscules, chiffres, _), par exemple « tracodex ».

.PARAMETER Hote
    Serveur PostgreSQL (défaut : localhost).

.PARAMETER Port
    Port PostgreSQL (défaut : 5432).

.PARAMETER CompteAdmin
    Compte qui crée le rôle et la base (défaut : postgres). Doit être superutilisateur pour la séparation des rôles.
    Sur un poste de développement, pharma_app (droit CREATEDB) suffit avec -SansSeparationRoles.

.PARAMETER SansSeparationRoles
    Ne lance pas 111b. Avertissement : pharma_app reste propriétaire de la base et peut désactiver les déclencheurs
    qui protègent les journaux ; la vérification nocturne détecte la falsification mais ne l'empêche pas.

.PARAMETER PgBin
    Dossier bin de PostgreSQL (défaut : version la plus récente de C:\Program Files\PostgreSQL).

.PARAMETER OfficineId
    Facultatif. Code de l'officine imposé (uuid du serveur central), seulement pour une officine de la version légère qui passe au
    logiciel complet. Sans lui, la base tire son code au hasard (installation ordinaire).

.PARAMETER DossierDepot
    Racine du dépôt ou de la livraison, là où se trouvent database\init\officine et database\migration\officine (défaut : le dépôt de ce script).

.EXAMPLE
    .\database\init\officine\00_creer_base_officine.ps1 -Base tracodex
    Base neuve complète, séparation des rôles comprise (demande les mots de passe de postgres et de pharma_app).

.EXAMPLE
    .\database\init\officine\00_creer_base_officine.ps1 -Base tracodex -OfficineId 3f2b…-…
    Officine qui passe de la version légère au logiciel complet (lot MN2) : son code d'officine est celui du serveur central, affiché
    à l'éditeur dans « Passage au logiciel complet ». Posé avant le référentiel, vérifié ensuite ; il ne se modifie plus.

.EXAMPLE
    .\database\init\officine\00_creer_base_officine.ps1 -Base tracodex -WhatIf
    Montre ce qui serait fait, sans rien créer.

.EXAMPLE
    .\database\init\officine\00_creer_base_officine.ps1 -Base pharmacie_essai -CompteAdmin pharma_app -SansSeparationRoles
    Base d'essai sans superutilisateur.

.NOTES
    Si PowerShell refuse le script : powershell -ExecutionPolicy Bypass -File .\database\init\officine\00_creer_base_officine.ps1 -Base <base>
    Documentation : docs\scripts-base-de-donnees.md
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param(
    [Parameter(Mandatory = $true)][string]$Base,
    [string]$Hote = "localhost",
    [int]$Port = 5432,
    [string]$CompteAdmin = "postgres",
    [switch]$SansSeparationRoles,
    [string]$PgBin = "",
    [string]$DossierDepot = "",
    [string]$OfficineId = ""
)

. (Join-Path $PSScriptRoot '..\..\..\scripts\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'creer_base_officine' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
