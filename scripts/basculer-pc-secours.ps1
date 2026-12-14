<#
.SYNOPSIS
    PC serveur en panne : remet la pharmacie en service sur le PC de secours à partir de la dernière copie de secours.

.DESCRIPTION
    À lancer sur le PC de secours, où PostgreSQL et l'API Tracodex Officine sont déjà installés (docs/mise-en-production.md,
    « PC serveur en panne »). Étapes :
      1. dernière copie pharmacie_*.dump du dossier -Copies ;
      2. intégrité : empreinte SHA-256 comparée à celle notée lors de la copie (<copie>.sha256), puis pg_restore --list ;
      3. restauration dans la base -Base (une base existante n'est jamais supprimée : gardée sous « <base>_avant_bascule_<date> ») ;
      4. version du schéma : tous les scripts database\migration\officine du dossier de l'API rejoués dans l'ordre, depuis le 001 (ils sont
         idempotents), comme les outils de mise en production (docs/scripts-base-de-donnees.md, règle 10) : avec le superutilisateur
         mais sous « SET ROLE » (pharma_app, ou pharma_proprietaire si la séparation des rôles est en place sur ce PC), avec le marqueur
         de session pharma.reglage_central=on. Séparation en place (rôle pharma_proprietaire présent sur ce PC, ou -SeparerRoles) :
         111b est rétabli juste après le script 111, comme mettre_a_jour_base_officine.ps1 ;
         le dernier script rejoué est affiché : il doit être le dernier livré avec l'API ;
      5. démarrage du service de l'API et adresse à donner aux postes.
    -Essai : simulation, ne touche à rien (ni base, ni service) ; affiche ce qui serait fait.
    Les copies ne sont pas chiffrées et restent dans l'officine.

.EXAMPLE
    .\basculer-pc-secours.ps1 -Copies "D:\CopieSecours" -Essai
.EXAMPLE
    .\basculer-pc-secours.ps1 -Copies "D:\CopieSecours"
#>
param(
    [Parameter(Mandatory)] [string]$Copies,          # second emplacement (Administration › Sauvegardes › Copie de secours)
    [string]$Fichier     = "",                       # copie précise ; vide : la plus récente
    [string]$Base        = "tracodex",
    [string]$DossierApi  = "C:\Program Files\Tracodex\Api",
    [string]$Service     = "Tracodex API",
    [string]$PgBin       = "",
    [string]$HostPg      = "localhost",
    [int]   $Port        = 5432,
    [int]   $PortApi     = 5443,                    # port HTTPS de l'API : celui des postes (5080 n'écoute que sur le PC lui-même)
    [string]$SuperUser   = "postgres",
    [string]$AppUser     = "pharma_app",
    [string]$RoleProprietaire = "pharma_proprietaire",
    [string]$Script111b  = "",                      # 04_111b_roles_integrite.sql (database\init\officine de la livraison) ; vide : cherché près de l'API puis dans le dépôt
    [string]$Script163b  = "",                      # 05_163b_droit_identifiant_base.sql (database\init\officine de la livraison) ; vide : cherché près de l'API puis dans le dépôt
    [string]$Script166b  = "",                      # 06_166b_droit_promotion_base.sql (database\init\officine de la livraison) ; vide : cherché près de l'API puis dans le dépôt
    [string]$Script245b  = "",                      # 07_245b_connexions_visibles_sonde.sql (database\init\officine de la livraison) ; vide : cherché près de l'API puis dans le dépôt
    [switch]$SeparerRoles,                         # impose la séparation des rôles même si le rôle pharma_proprietaire n'existe pas encore sur ce PC
    [switch]$Essai
)

. (Join-Path $PSScriptRoot 'garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'basculer-pc-secours' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
