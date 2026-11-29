<#
.SYNOPSIS
    2e serveur : contrôle de CE serveur (principal ou 2e serveur) et relevé pour l'écran « 2e serveur ».

.DESCRIPTION
    Lit, sans rien modifier sur ce PC :
      - le rôle de la base (principal, ou 2e serveur en lecture seule) ;
      - la réplication : pg_stat_replication (principal) ou pg_stat_wal_receiver et retard de rejeu (2e serveur) ;
      - l'API : version de Tracodex.Api.exe, service (sur le 2e serveur : en démarrage automatique, l'API tourne en veille : role = veille) ;
      - la clé de scellement : empreinte (Tracodex.Api.exe --empreinte-cle), jamais la clé ;
      - les imprimantes Windows déclarées, les dossiers CHIFA-Officine et MDN (-DossierChifa, -DossierMdn) joignables.
    Sans -Essai et avec -Principal : le relevé est inscrit dans la table serveur_officine du PRINCIPAL (compte de l'API, mot de passe
    demandé), pour que le titulaire le voie à l'écran ; la ligne de ce serveur est créée au premier relevé (rôle « second »).
    -Essai : n'écrit rien (affiche le relevé et la requête qui serait faite).

.EXAMPLE
    .\verifier-second-serveur.ps1 -Principal 192.168.1.20 -DossierChifa "D:\CHIFA_OFFICINE\CNAS_SIGNED" -Essai
#>
param(
    [string]$Principal      = "",                    # IPv4 du principal ; vide : pas de relevé inscrit
    [string]$Base           = "tracodex",
    [string]$AppUser        = "pharma_app",
    [int]   $Port           = 5432,
    [string]$PgBin          = "",
    [string]$SuperUser      = "postgres",
    [string]$DossierApi     = "C:\Program Files\Tracodex\Api",
    [string]$ServiceApi     = "Tracodex API",
    [string]$DossierChifa   = "",
    [string]$DossierMdn     = "",
    [string]$EmpreinteJetonPrincipal = "",           # facultatif : empreinte du principal (Tracodex.Api.exe --empreinte-jeton), pour contrôler la clé des jetons
    [string]$EmpreinteCleInterServeursPrincipal = "", # facultatif : seconde ligne de « Tracodex.Api.exe --empreinte-jeton » sur le principal, pour contrôler la clé entre serveurs
    [switch]$Essai
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'verifier-second-serveur' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
