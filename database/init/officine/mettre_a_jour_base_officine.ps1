<#
.SYNOPSIS
    Met à jour la base d'une officine EN SERVICE : sauvegarde obligatoire, puis tous les scripts numérotés rejoués dans l'ordre.

.DESCRIPTION
    À utiliser pour une mise à jour (manuel de mise en production, parcours B, étapes 3 à 10). Ne lance jamais
    01_schema.sql ni clean.sql. Les scripts de database\migration\officine sont idempotents : ils sont rejoués dans l'ordre
    des numéros, sans table de suivi des migrations, TOUJOURS depuis le script 001 (rejouables sur une base à jour : voir
    docs\scripts-base-de-donnees.md ; -ScriptDepart reste réservé à la reprise après incident). Rejouer un ancien script seul ramènerait une ancienne version d'une
    fonction : ne jamais lancer un script isolé à la main, toujours toute la suite.

    Étapes :
      1. contrôles sans connexion : outils, scripts trouvés, service de l'API arrêté ;
      2. détection de l'état des rôles (111b fait ou non : rôle pharma_proprietaire, propriétaire de la base et des tables) ;
      3. sauvegarde pg_dump -Fc dans -DossierSauvegarde, vérifiée par pg_restore --list (obligatoire : sans elle, rien n'est modifié) ;
      4. avant le script 101 : contrôle en lecture seule des n° de facture Chifa (3 requêtes du manuel). S'il y a des lignes,
         ARRÊT avec la liste : voir le titulaire. -ContinuerMalgreConflitsChifa pour reprendre après sa décision ;
      5. rejeu des scripts NNN_*.sql (001 à 999) dans l'ordre, depuis le script 001 (sauf -ScriptDepart, reprise après
         incident), un par un, chacun hors transaction
         (le script 033 contient CREATE INDEX CONCURRENTLY, qui est interdit dans une transaction) ;
      6. avec -SeparerRoles : le script 111b est lancé juste après le script 111 (donc avant le premier script suivant) s'il
         n'est pas déjà fait ;
      7. résumé : scripts joués, durée, état des rôles.

    Comptes utilisés :
      - rôles non séparés : pharma_app (propriétaire des objets) ;
      - rôles séparés (après 111b) : le superutilisateur avec SET ROLE pharma_proprietaire, dans la même session psql.
        [À VÉRIFIER] La méthode SET ROLE (psql -c "SET ROLE pharma_proprietaire" -f script) n'a pas encore été validée par
        un essai sur une copie avec le compte postgres. À essayer sur une copie avant la production.
      - 111b : toujours le superutilisateur.

    Le script 101b (suppression de num_facture_chifa, irréversible) n'est JAMAIS lancé par ce script : décision du titulaire.

    Mots de passe : jamais en paramètre. Saisie par Read-Host -AsSecureString, gardés en mémoire, transmis par PGPASSWORD au
    processus enfant seulement ; ou fichier pgpass.conf existant ; ou PGPASSWORD déjà défini. Rien n'est écrit sur disque.

    Code de sortie : 0 si tout est bon (ou en simulation), 1 en cas d'échec. Après un échec, corriger la cause et relancer
    (scripts idempotents) ; en dernier recours, restaurer la sauvegarde (docs\scripts-base-de-donnees.md).

.PARAMETER Base
    Nom de la base de l'officine.

.PARAMETER DossierSauvegarde
    Dossier où écrire la sauvegarde (créé s'il manque), de préférence sur un disque externe. Fichier :
    <base>_avant_maj_<date>_<heure>.dump (jamais écrasé).

.PARAMETER Hote
    Serveur PostgreSQL (défaut : localhost).

.PARAMETER Port
    Port PostgreSQL (défaut : 5432).

.PARAMETER CompteSuperUtilisateur
    Superutilisateur PostgreSQL (défaut : postgres), demandé seulement si les rôles sont (ou vont être) séparés.

.PARAMETER NomService
    Service Windows de l'API à contrôler (défaut : « Tracodex API »).

.PARAMETER SansControleService
    Ne contrôle pas le service. Réservé aux essais sur une COPIE de base, jamais en production.

.PARAMETER SeparerRoles
    Si la séparation des rôles (111b) n'est pas faite, la fait juste après le script 111.

.PARAMETER ContinuerMalgreConflitsChifa
    Reprend après un arrêt sur conflit de n° de facture Chifa, une fois la décision du titulaire prise.

.PARAMETER ScriptDepart
    Numéro du premier script à rejouer (défaut 0 = depuis le script 001, toujours). À n'utiliser qu'en cas d'incident : reprise après un
    échec, en donnant le numéro du script en échec (les scripts sont rejouables, mais le reste de la suite doit ensuite être rejoué :
    relancer sans ce paramètre une fois la cause corrigée). Aucun départ automatique : depuis la correction des scripts 007, 018, 024, 097,
    098, 126 et 129, toute la suite se rejoue sur une base à jour.

.PARAMETER DossierMigration
    Dossier des scripts (défaut : database\migration\officine du dépôt). Pour une livraison : <livraison>\Api\database (scripts numérotés à plat).

.PARAMETER Script163b
    Chemin du script 163b (défaut : 05_163b_droit_identifiant_base.sql du dossier init de la livraison (database\init\officine), sinon celui du dépôt). Lancé en fin de rejeu avec le superutilisateur (droit de lire l'identifiant de la base, bascule du 2e serveur).
.PARAMETER SansDroitIdentifiantBase
    Ne lance pas 163b : sans ce droit, la détection de lignée de l'API rend « inconnu » et n'écarte jamais un serveur.
.PARAMETER Script166b
    Chemin du script 166b (défaut : 06_166b_droit_promotion_base.sql du dossier init de la livraison (database\init\officine), sinon celui du dépôt). Lancé en fin de rejeu avec le superutilisateur (droit de promouvoir la base : promotion automatique du 2e serveur).
.PARAMETER SansDroitPromotion
    Ne lance pas 166b : sans ce droit, aucune promotion automatique du 2e serveur (alerte « promotion manuelle nécessaire »).
.PARAMETER Script245b
    Chemin du script 245b (défaut : 07_245b_connexions_visibles_sonde.sql du dossier init de la livraison (database\init\officine), sinon celui du dépôt). Lancé en fin de rejeu avec le superutilisateur, jamais avec pharma_app (fonction de visibilité des connexions pour la sonde de sécurité de la base).
.PARAMETER SansVisibiliteConnexions
    Ne lance pas 245b : sans lui, le relevé de sécurité de la base ne voit que les sessions du compte de l'API et l'écran Sécurité de la base en avertit le titulaire.
.PARAMETER Script111b
    Chemin du script 111b (défaut : 04_111b_roles_integrite.sql du dossier init de la livraison (database\init\officine), sinon celui du dépôt).

.PARAMETER PgBin
    Dossier bin de PostgreSQL (défaut : version la plus récente de C:\Program Files\PostgreSQL).

.EXAMPLE
    .\database\init\officine\mettre_a_jour_base_officine.ps1 -Base tracodex -DossierSauvegarde E:\Sauvegardes\Pharmacie
    Mise à jour complète : sauvegarde, contrôle Chifa, tous les scripts.

.EXAMPLE
    .\database\init\officine\mettre_a_jour_base_officine.ps1 -Base tracodex -DossierSauvegarde E:\Sauvegardes\Pharmacie -SeparerRoles
    Idem, et sépare les rôles (111b) juste après le script 111 s'ils ne le sont pas.

.EXAMPLE
    .\database\init\officine\mettre_a_jour_base_officine.ps1 -Base tracodex -DossierSauvegarde E:\Sauvegardes\Pharmacie -WhatIf
    Montre le plan sans rien modifier.

.NOTES
    Si PowerShell refuse le script : powershell -ExecutionPolicy Bypass -File .\database\init\officine\mettre_a_jour_base_officine.ps1 ...
    Documentation : docs\scripts-base-de-donnees.md
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param(
    [Parameter(Mandatory = $true)][string]$Base,
    [Parameter(Mandatory = $true)][string]$DossierSauvegarde,
    [string]$Hote = "localhost",
    [int]$Port = 5432,
    [string]$CompteSuperUtilisateur = "postgres",
    [string]$NomService = "Tracodex API",
    [switch]$SansControleService,
    [switch]$SeparerRoles,
    [switch]$ContinuerMalgreConflitsChifa,
    [int]$ScriptDepart = 0,
    [string]$DossierMigration = "",
    [string]$Script111b = "",
    [string]$Script163b = "",
    [switch]$SansDroitIdentifiantBase,
    [string]$Script166b = "",
    [switch]$SansDroitPromotion,
    [string]$Script245b = "",
    [switch]$SansVisibiliteConnexions,
    [string]$PgBin = "",
    [string]$DossierDepot = ""
)

. (Join-Path $PSScriptRoot '..\..\..\scripts\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'mettre_a_jour_base_officine' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
