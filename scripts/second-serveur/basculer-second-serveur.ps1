<#
.SYNOPSIS
    Bascule sur le 2e serveur : CE PC (2e serveur) devient le serveur principal. Bascule MANUELLE (ce script) : décidée par une personne, jamais lancée automatiquement.
    La promotion AUTOMATIQUE du 2e serveur existe par ailleurs (API de veille, docs/promotion-serveurs.md) ; ce script reste la voie
    manuelle (procédure F3 de docs/mise-en-production.md), par exemple si la promotion automatique est désactivée ou impossible.

.DESCRIPTION
    À lancer sur le 2e serveur, en administrateur Windows, à la demande du titulaire (docs/mise-en-production.md, « 2e serveur »,
    « Bascule »). Pourquoi un script lancé devant le 2e serveur plutôt qu'un bouton à distance : la bascule promeut la base et
    démarre un service Windows (droits administrateur) ; aucun service réseau n'a donc à porter ces droits, et la personne qui
    bascule vérifie sur place que l'ancien principal est vraiment arrêté (deux serveurs qui écrivent = données incohérentes).
    Étapes :
      1. contrôles : base de CE PC en lecture seule (2e serveur) ; l'ancien principal NE RÉPOND PLUS (ni PostgreSQL ni l'API) —
         sinon refus : arrêtez son API et PostgreSQL, ou débranchez-le du réseau ;
      2. dernière transaction reçue (les ventes postérieures, non reçues, seraient à ressaisir) ; confirmation tapée ;
      3. promotion de la base : pg_promote() ;
      4. API de ce PC : depuis la vague 2, elle tourne déjà en « veille » (healthcheck role = veille) ; le service est mis en démarrage
         automatique avec relance sur erreur, puis REDÉMARRÉ (la veille s'arrêterait d'elle-même en quelques secondes avec le code 10) ;
         contrôle de /api/healthcheck : role = principal exigé (un simple « 200 » ne prouve plus rien : la veille répond aussi) ;
      5. consignes : chaque poste bascule par le bouton « Basculer sur le 2e serveur » du bandeau « Serveur injoignable »
         (adresse AdresseApiSecours) ; l'ancien principal ne doit PAS redémarrer son API : à son retour, remettre-en-second.ps1.
    -Essai : ne promeut rien, ne démarre rien ; fait les contrôles et affiche ce qui serait fait.

.EXAMPLE
    .\basculer-second-serveur.ps1 -AncienPrincipal 192.168.1.20 -Essai
#>
param(
    [Parameter(Mandatory)] [string]$AncienPrincipal,    # IPv4 du serveur principal en panne
    [int]   $Port        = 5432,
    [int]   $PortApi     = 5443,
    [string]$PgBin       = "",
    [string]$SuperUser   = "postgres",
    [string]$ServiceApi  = "Tracodex API",
    [string]$Schema      = "https",                     # https (5443) : seul port de l'API ouvert au réseau ; http (5080) n'écoute que sur le PC lui-même
    [switch]$Essai
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'basculer-second-serveur' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
