<#
.SYNOPSIS
    2e serveur, étape 2 : fait de CE PC le 2e serveur (copie en continu de la base du principal, en lecture seule).

.DESCRIPTION
    À lancer sur le 2e serveur, en administrateur Windows, après preparer-principal.ps1 sur le principal (docs/mise-en-production.md,
    « 2e serveur »). PostgreSQL (même version majeure que le principal) et l'API Tracodex Officine (même version, même installateur)
    sont déjà installés sur ce PC. Étapes :
      1. contrôles : principal joignable (port PostgreSQL), version de PostgreSQL ;
      2. API de secours : service arrêté, mis en démarrage AUTOMATIQUE avec relance sur erreur (vague 2 : l'API démarre en « veille »
         sur la base en lecture seule dès que « SecondServeur:AutreServeur » est réglé ; sans ce réglage elle refuse de démarrer) ;
      3. PostgreSQL de ce PC arrêté ; son dossier de données gardé à côté (renommé « <dossier>_avant_second_<date> », jamais supprimé) ;
      4. pg_basebackup depuis le principal avec le slot « second_serveur » et -R (standby.signal et primary_conninfo écrits, puis application_name=second_serveur ajouté : réplication synchrone) :
         la base arrive complète, puis se met à jour en continu ; au démarrage de l'un ou l'autre PC, le retard se rattrape seul ;
      5. droits du compte du service PostgreSQL sur le nouveau dossier, démarrage, contrôle « en lecture seule » et « réception » ;
      6. clé de scellement : import du fichier exporté par le titulaire (-FichierCle ; le titulaire tape son mot de passe).
    Clé des jetons (Jwt__Cle, même valeur que le principal : sans elle, bascule sans reconnexion, retrait et relais impossibles) : saisie
    MASQUÉE avant toute modification, contrôlée par son empreinte (-EmpreinteJetonPrincipal) ; différente : l'installation s'arrête sans rien
    toucher. Identique : enregistrée dans le fichier protégé des secrets du serveur (secrets-serveur.dat, DPAPI machine, droits limités au système,
    aux administrateurs et au compte du service) par « Tracodex.Api.exe --definir-secret Jwt:Cle » (valeur transmise par l'entrée standard) :
    jamais en variable d'environnement, jamais en argument, jamais dans un fichier lisible. Ce PC ne doit avoir AUCUNE session Windows d'employé
    (docs/mise-en-production.md, « Secrets du serveur »).
    Clé entre serveurs (InterServeurs__Cle, décision du 2026-11-29 : secret DISTINCT de la clé des jetons, qui signe les échanges entre les deux
    serveurs ; identique sur les deux) : même traitement, juste après la clé des jetons, contrôlée par son empreinte
    (-EmpreinteCleInterServeursPrincipal, seconde ligne de « Tracodex.Api.exe --empreinte-jeton » sur le principal) puis enregistrée par
    « Tracodex.Api.exe --definir-secret InterServeurs:Cle ». Sans ce paramètre (principal qui n'a pas encore la clé : transition), rien n'est
    posé et la signature reste dérivée de la clé des jetons avec un avertissement au journal ; si le principal a la clé et pas ce PC, les deux
    serveurs ne se reconnaissent plus : poser la clé sur les deux avant de démarrer.
    -Essai : n'arrête rien, n'écrit rien ; contrôle et affiche ce qui serait fait.

.EXAMPLE
    .\initialiser-second-serveur.ps1 -Principal 192.168.1.20 -EmpreinteJetonPrincipal 0123456789abcdef -FichierCle E:\cle-scellement-20261116-0123456789abcdef.pocle -Essai
#>
param(
    [Parameter(Mandatory)] [string]$Principal,          # IPv4 du serveur principal
    [string]$RoleReplication = "pharma_replication",
    [string]$Slot            = "second_serveur",
    [int]   $Port            = 5432,
    [string]$PgBin           = "",
    [string]$ServicePg       = "",                     # vide : le service postgresql* de ce PC
    [string]$DossierDonnees  = "",                     # vide : data_directory du PostgreSQL de ce PC (lu dans le registre du service)
    [string]$DossierApi      = "C:\Program Files\Tracodex\Api",
    [string]$ServiceApi      = "Tracodex API",
    [string]$FichierCle      = "",                     # export .pocle de la clé de scellement (clé USB du coffre)
    [Parameter(Mandatory)] [string]$EmpreinteJetonPrincipal,   # 16 caractères, affichés sur le principal par « Tracodex.Api.exe --empreinte-jeton »
    [string]$EmpreinteCleInterServeursPrincipal = "",  # 16 caractères, seconde ligne de « Tracodex.Api.exe --empreinte-jeton » sur le principal ; vide : transition (pas de clé entre serveurs)
    [string]$CompteService   = "",                     # compte Windows du service de l'API s'il n'est pas LocalSystem (ex. « NT SERVICE\Tracodex API »)
    [switch]$Essai
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'initialiser-second-serveur' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
