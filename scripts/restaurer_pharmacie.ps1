<#
.SYNOPSIS
    Restaure la base de la pharmacie et/ou les documents de la GED à partir des sauvegardes du disque externe.

.DESCRIPTION
    Base : le fichier .dump choisi (par défaut la sauvegarde pharmacie_*.dump la plus récente du dossier -Sauvegardes)
    est vérifié, puis restauré dans une base neuve créée par le compte postgres (propriétaire pharma_app).
    Une base existante du même nom n'est jamais supprimée : sans -Remplacer, rien n'est fait ; avec -Remplacer, elle est
    renommée « <base>_avant_restauration_AAAAMMJJ_HHMM » et reste disponible.
    GED : le dossier GED du disque externe est recopié dans la GED du serveur. Rien n'est supprimé, et un document déjà
    présent et plus récent sur le serveur est gardé.

    Avant : arrêter le service de l'API (sc.exe stop "Tracodex API"). Après : rejouer TOUTE la suite database/migration/officine depuis le script 001
    (scripts\mep\mettre_a_jour_base_officine.ps1 ; jamais un script isolé ni seulement les plus récents : docs/scripts-base-de-donnees.md, § 3.4),
    puis redémarrer le service.

.EXAMPLE
    .\scripts\restaurer_pharmacie.ps1 -Sauvegardes "E:\Sauvegardes\Pharmacie"
    Restaure la base « tracodex » depuis la dernière sauvegarde, puis la GED depuis E:\Sauvegardes\Pharmacie\GED.

.EXAMPLE
    .\scripts\restaurer_pharmacie.ps1 -Fichier "E:\Sauvegardes\Pharmacie\pharmacie_20261110_220000.dump" -Remplacer -SansGed
    Restaure une sauvegarde précise ; la base actuelle est gardée sous un autre nom.

.EXAMPLE
    .\scripts\restaurer_pharmacie.ps1 -Sauvegardes "E:\Sauvegardes\Pharmacie" -SansBase
    Recopie seulement les documents de la GED.

.EXAMPLE
    .\scripts\restaurer_pharmacie.ps1 -Sauvegardes "E:\Sauvegardes\Pharmacie" -Base pharmacie_essai -SansGed
    Test mensuel de restauration (docs/mise-en-production.md, parcours A, étape 11.4) dans une base d'essai, sans toucher à la base en service.
#>
param(
    [string]$Sauvegardes = "",           # dossier des sauvegardes sur le disque externe (réglé dans Administration › Sauvegardes)
    [string]$Fichier     = "",           # sauvegarde précise (.dump) ; vide : la plus récente de -Sauvegardes
    [string]$Base        = "tracodex",
    [string]$SourceGed   = "",           # vide : <Sauvegardes>\GED
    [string]$DossierGed  = "",           # vide : C:\ProgramData\Tracodex\GED (ou l'ancien C:\ProgramData\PharmaOfficine\GED s'il existe seul)
    [string]$PgBin       = "",           # vide : dernière version de PostgreSQL installée
    [string]$HostPg      = "localhost",
    [int]   $Port        = 5432,
    [string]$SuperUser   = "postgres",
    [string]$AppUser     = "pharma_app",
    [switch]$Remplacer,
    [switch]$SansBase,
    [switch]$SansGed
)

. (Join-Path $PSScriptRoot 'garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'restaurer_pharmacie' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
