<#
.SYNOPSIS
    2e serveur : recopie la GED (documents) du serveur principal vers ce serveur, sans jamais rien supprimer, à la fréquence réglée dans l'application.

.DESCRIPTION
    La GED ne va JAMAIS au serveur central (décision du titulaire) : le 2e serveur la reçoit du principal pour pouvoir reprendre
    l'activité après une bascule (docs/mise-en-production.md, parcours C et procédures F3 et F4).

    À lancer SUR LE SERVEUR QUI REÇOIT (le 2e serveur, ou le serveur réparé en retour de bascule) : il TIRE les fichiers depuis le
    partage en lecture seule du serveur qui est principal à ce moment-là (partager-ged.ps1, lancé sur ce principal).
      - copie les fichiers NOUVEAUX et MODIFIÉS (robocopy /E /XO), même règle que la copie vers le disque externe ;
      - ne supprime JAMAIS rien : ni /MIR, ni /PURGE ; un fichier supprimé à la source reste à la destination ;
      - ne copie jamais un fichier plus ancien par-dessus un plus récent (/XO) ;
      - source injoignable : refus clair, rien n'est touché (code 1) ; nouvelles tentatives limitées (-Tentatives, -AttenteSecondes) ;
      - journal court : un fichier par mois dans -DossierJournaux (une ligne par copie, le détail seulement si quelque chose a été
        copié ou a échoué) ; jamais de mot de passe dans le journal.

    FRÉQUENCE (décision du titulaire, 2026-11-17) : « Copier la GED toutes les N minutes », N de 1 à 60, 5 par défaut, réglé dans
    l'application (Administration > 2e serveur > Copie de la GED). Ce serveur a une copie répliquée de la base : le script lit N
    dans SA base locale (table surveillance_replication, colonne ged_copie_minutes), EN LECTURE SEULE, avec le rôle « pharma_ged_lecture »
    (droit de lire cette seule colonne, sans mot de passe : voir autoriser-lecture-copie-ged.ps1 et docs/mise-en-production.md).
    La tâche planifiée se déclenche CHAQUE MINUTE ; le script ne copie que si N minutes se sont écoulées depuis le début de la dernière
    copie RÉUSSIE (repère : fichier derniere-copie-ged.txt dans -DossierJournaux ; tolérance de 20 secondes). Sinon il sort aussitôt
    (code 0, sans journal). Une copie refusée (principal éteint) ou en échec n'est retentée qu'après N minutes (journal court). Si la lecture du réglage échoue (base arrêtée, rôle absent...), il prend 5 minutes, le journalise (une fois,
    puis au retour à la normale) et ne bloque jamais la copie. Un réglage modifié est pris en compte au passage suivant (une minute).
    Priorité : -Maintenant (copie tout de suite, repère ignoré) > -ToutesLesMinutes (impose N, pour les essais) > réglage de
    l'application > 5 minutes par défaut. -Maintenant et -ToutesLesMinutes ne servent qu'en ligne de commande (copie immédiate, essais) :
    la tâche installée n'en porte aucun.

    Code de sortie : 0 = terminé (copie faite, rien à copier, ou pas encore l'heure) ; 1 = refus avant toute copie (source injoignable,
    paramètre invalide, mauvais usage) ; 2 = copie faite mais des fichiers n'ont pas pu être copiés (voir le journal).

    -Essai : simulation (robocopy /L), n'écrit rien (ni fichier, ni journal, ni repère, ni tâche) ; ignore le repère de dernière copie.
    -Installer : crée la tâche planifiée Windows « copie de la GED » (déclenchée chaque minute ; la fréquence réelle est le réglage de
      l'application, 5 minutes par défaut), exécutée par un COMPTE LOCAL DÉDIÉ (-Compte, « PharmaGedCopie » par défaut), sans droit
      d'administrateur : lecture seule sur le partage du principal (même nom et même mot de passe que sur le principal, créé par
      partager-ged.ps1), modification de la seule GED locale et du dossier de journaux de la copie. La tâche relance Tracodex.Api.exe
      (commande « outil copier-ged » : le dossier scripts n'est lisible que par les administrateurs et le service). Relancé, il REMPLACE la tâche
      (pas de doublon), y compris l'ancienne tâche de 5 minutes. Le mot de passe est demandé (jamais écrit dans un fichier ni dans
      le journal ; il n'est gardé que par le Planificateur de tâches de Windows).
    -Desinstaller : supprime la tâche (le compte et les fichiers copiés sont gardés).

    Une seule direction à la fois : la tâche n'existe que sur le serveur qui est SECOND. Après une bascule (F3) : -Desinstaller sur le
    2e serveur devenu principal ; après le retour (F4) : -Installer sur le serveur réparé, qui tire depuis le nouveau principal.

.EXAMPLE
    .\copier-ged.ps1 -Source \\192.168.1.20\PharmaGED$ -Essai
.EXAMPLE
    .\copier-ged.ps1 -Source \\192.168.1.20\PharmaGED$ -Maintenant
.EXAMPLE
    .\copier-ged.ps1 -Source \\192.168.1.20\PharmaGED$ -Installer -Essai
.EXAMPLE
    .\copier-ged.ps1 -Source \\192.168.1.20\PharmaGED$ -Installer
.EXAMPLE
    .\copier-ged.ps1 -Source \\192.168.1.20\PharmaGED$ -Desinstaller
#>
param(
    [Parameter(Mandatory)] [string]$Source,            # \\<principal>\<partage> de la GED (lecture seule) ; un chemin local sert aux essais
    [string]$Destination            = "",              # GED locale ; vide : Ged__Dossier de la machine, sinon C:\ProgramData\Tracodex\GED
    [string]$SourceOrdonnances      = "",              # seulement si Ordonnances__Dossier sort de la GED sur le principal
    [string]$DestinationOrdonnances = "",              # idem, dossier local correspondant
    [string]$DossierJournaux        = "",              # vide : C:\ProgramData\Tracodex\Journaux\Copie-GED
    [int]   $Tentatives             = 3,               # nouvelles tentatives par fichier (robocopy /R)
    [int]   $AttenteSecondes        = 10,              # attente entre deux tentatives (robocopy /W)
    [string]$Compte                 = "PharmaGedCopie",
    [string]$NomTache               = "Tracodex copie de la GED (2e serveur)",
    [int]   $ToutesLesMinutes       = 0,               # 0 : réglage de l'application ; 1 à 60 : impose N (essais seulement)
    [string]$HoteBase               = "localhost",     # base de CE serveur (copie répliquée du principal), lue en lecture seule
    [int]   $PortBase               = 5432,
    [string]$Base                   = "tracodex",
    [string]$CompteLecture          = "pharma_ged_lecture",
    [string]$PgBin                  = "",
    [switch]$Maintenant,                               # copie tout de suite, sans regarder la dernière copie ni le réglage
    [switch]$Installer,
    [switch]$Desinstaller,
    [switch]$Essai
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'copier-ged' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
