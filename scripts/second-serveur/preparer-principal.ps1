<#
.SYNOPSIS
    2e serveur, étape 1 : prépare le serveur PRINCIPAL à envoyer sa base en continu au 2e serveur (réplication physique native).

.DESCRIPTION
    À lancer sur le serveur principal, en administrateur Windows, avec le superutilisateur PostgreSQL (docs/mise-en-production.md,
    « 2e serveur »). Étapes :
      1. rôle de réplication (LOGIN REPLICATION, mot de passe demandé, jamais écrit dans un fichier) ;
      2. postgresql.conf par ALTER SYSTEM : wal_level = replica, max_wal_senders, max_replication_slots, hot_standby = on,
         max_slot_wal_keep_size (plafond des modifications gardées pour un 2e serveur éteint), listen_addresses ;
      3. pg_hba.conf : copie datée gardée, puis deux lignes pour l'adresse du 2e serveur seulement (réplication ; compte de l'API
         pour le contrôle « jamais deux serveurs principaux » et le relevé du script de vérification) ;
      4. slot de réplication « second_serveur » (le principal garde les modifications tant que le 2e serveur ne les a pas reçues) ;
      5. rôle pg_monitor donné au compte de l'API (écran « 2e serveur » : retard de la réplication) ;
      6. rechargement de la configuration ; wal_level demande un REDÉMARRAGE de PostgreSQL (option -Redemarrer, à un moment calme).
    -Essai : n'écrit rien (ni rôle, ni fichier, ni slot, ni service) ; lit l'état actuel et affiche ce qui serait fait.
    Idempotent : relancé, il ne refait que ce qui manque.
    Le même script sert après une bascule, sur le NOUVEAU principal, pour y raccrocher l'ancien (remettre-en-second.ps1).

.EXAMPLE
    .\preparer-principal.ps1 -AdresseSecond 192.168.1.21 -AdressePrincipal 192.168.1.20 -Essai
.EXAMPLE
    .\preparer-principal.ps1 -AdresseSecond 192.168.1.21 -AdressePrincipal 192.168.1.20 -Redemarrer
#>
param(
    [Parameter(Mandatory)] [string]$AdresseSecond,      # IPv4 du 2e serveur (réseau local de l'officine)
    [Parameter(Mandatory)] [string]$AdressePrincipal,   # IPv4 de ce serveur, ajoutée à listen_addresses si besoin
    [string]$Base            = "tracodex",
    [string]$RoleReplication = "pharma_replication",
    [string]$Slot            = "second_serveur",
    [string]$AppUser         = "pharma_app",
    [string]$SuperUser       = "postgres",
    [int]   $Port            = 5432,
    [string]$PgBin           = "",
    [string]$ServicePg       = "",                     # vide : le service postgresql-x64-<version> trouvé
    [string]$PlafondWal      = "20GB",                 # max_slot_wal_keep_size : au-delà, le 2e serveur est à réinitialiser
    [switch]$Redemarrer,
    [switch]$Essai
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'preparer-principal' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
