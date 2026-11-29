<#
.SYNOPSIS
    2e serveur : permet à la tâche de copie de la GED de lire, sans mot de passe, la fréquence réglée dans l'application.

.DESCRIPTION
    La fréquence de la copie de la GED (« toutes les N minutes », Administration > 2e serveur > Copie de la GED) est stockée dans la base
    (surveillance_replication.ged_copie_minutes). La tâche de copie (copier-ged.ps1), qui tourne sur le 2e serveur sous un compte Windows
    sans droit, la lit dans la copie répliquée de la base de CE serveur. Aucun mot de passe de base n'est stocké pour cela :
      - un rôle PostgreSQL dédié « pharma_ged_lecture » : connexion seulement, ni superutilisateur, ni création de base ou de rôle,
        ni réplication, sessions en lecture seule, droit de lire CETTE SEULE COLONNE (un nombre de minutes, sans caractère sensible) ;
      - authentification Windows (SSPI, décision du titulaire du 2026-11-17) : PostgreSQL vérifie le compte Windows qui se connecte et
        n'accepte comme pharma_ged_lecture QUE le compte de la tâche de copie (-CompteWindows, « PharmaGedCopie » par défaut, celui
        que crée copier-ged.ps1 -Installer) sur CE PC :
          * pg_ident.conf : une ligne de correspondance « pharma_ged_copie  <compte>@<NOM DU PC>  pharma_ged_lecture » ;
          * pg_hba.conf : deux lignes « sspi map=pharma_ged_copie » pour ce rôle SEUL, depuis la boucle locale seulement (127.0.0.1, ::1).
        Un autre programme du PC, lancé sous un autre compte Windows, est refusé ; aucun autre rôle (pharma_app, postgres...) n'est
        touché ; aucune ouverture réseau.
      - les anciennes lignes « trust » de ce rôle (première version de ce script) sont retirées du pg_hba.conf.
    Alternatives écartées : « trust » (tout programme de ce PC pouvait se présenter comme ce rôle) ; un fichier de mot de passe
    (pgpass.conf) du compte de la tâche, qui serait un secret en clair sur le disque.
    À vérifier sur le premier vrai serveur : pour un compte local, Windows présente « compte@NOM DU PC » (réglages par défaut de
    PostgreSQL : include_realm=1, compat_realm=1) ; si la lecture est refusée, le journal de PostgreSQL donne le nom reçu.

    À lancer en administrateur Windows, avec le superutilisateur PostgreSQL de ce serveur (mot de passe demandé, jamais écrit) :
      1. sur le serveur PRINCIPAL : crée le rôle et lui donne la lecture de la colonne (le script SQL 143 doit être passé) ; le rôle et son
         droit sont ensuite répliqués vers le 2e serveur ;
      2. sur le 2e serveur : vérifie que le rôle est arrivé (sinon : le créer d'abord sur le principal, attendre la réplication), puis
         ajoute la correspondance au pg_ident.conf et les deux lignes au pg_hba.conf de ce serveur (le principal les a aussi, pour le
         retour de bascule F3/F4 : relancer ce script sur lui) ; copie datée de chaque fichier gardée avant modification ; les lignes
         du pg_hba.conf sont placées AVANT les autres règles (PostgreSQL applique la première règle qui correspond) ; rechargement
         de la configuration, sans redémarrage.
    Idempotent : relancé, il ne refait que ce qui manque. -Essai : n'écrit rien, affiche ce qui serait fait.
    Sans ce script, la copie fonctionne quand même : le réglage est illisible, la copie se fait toutes les 5 minutes (valeur par défaut)
    et le journal de la copie le dit.

.EXAMPLE
    .\autoriser-lecture-copie-ged.ps1 -Essai
.EXAMPLE
    .\autoriser-lecture-copie-ged.ps1
#>
param(
    [string]$Base      = "tracodex",
    [string]$Role      = "pharma_ged_lecture",
    [string]$SuperUser = "postgres",
    [string]$CompteWindows = "PharmaGedCopie",   # compte local de la tâche de copie (copier-ged.ps1 -Compte)
    [int]   $Port      = 5432,
    [string]$PgBin     = "",
    [switch]$Essai
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'autoriser-lecture-copie-ged' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
