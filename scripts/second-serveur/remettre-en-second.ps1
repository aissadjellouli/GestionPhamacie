<#
.SYNOPSIS
    Retour après une bascule : l'ANCIEN principal (réparé) redevient 2e serveur et rattrape le nouveau principal.

.DESCRIPTION
    À lancer sur l'ancien principal, en administrateur Windows, AVANT de redémarrer son API (docs/mise-en-production.md,
    « 2e serveur », « Retour »). Au préalable, sur le NOUVEAU principal : preparer-principal.ps1 -AdresseSecond <ce PC>.
    Étapes :
      1. API de ce PC arrêtée (elle est écartée ou refusée face à un principal plus récent) ; démarrage automatique avec relance sur erreur
         conservé pour la veille : elle ne sera redémarrée qu'à la fin, base en lecture seule (vague 2) ;
      2. contrôle : le nouveau principal répond et sa base est en écriture ;
      3. PostgreSQL de ce PC arrêté ; son dossier de données GARDÉ (renommé « <dossier>_ancien_principal_<date> ») : il peut contenir
         les dernières saisies d'avant la panne, non reçues par l'autre serveur (à examiner avant de le supprimer, jamais automatiquement) ;
      4. copie complète depuis le nouveau principal (pg_basebackup, slot « second_serveur », -R), droits, démarrage, contrôle.
    Ensuite, pour revenir à la répartition d'origine à un moment calme : basculer-second-serveur.ps1 sur ce PC (après arrêt de l'API
    et de PostgreSQL de l'autre), puis remettre-en-second.ps1 sur l'autre.
    -Essai : n'arrête rien, n'écrit rien ; contrôle et affiche ce qui serait fait.

.EXAMPLE
    .\remettre-en-second.ps1 -NouveauPrincipal 192.168.1.21 -Essai
#>
param(
    [Parameter(Mandatory)] [string]$NouveauPrincipal,   # IPv4 du serveur devenu principal à la bascule
    [string]$RoleReplication = "pharma_replication",
    [string]$Slot            = "second_serveur",
    [int]   $Port            = 5432,
    [string]$PgBin           = "",
    [string]$ServicePg       = "",
    [string]$DossierDonnees  = "",
    [string]$ServiceApi      = "Tracodex API",
    [switch]$Essai
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'remettre-en-second' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
