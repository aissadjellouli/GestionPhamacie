<#
.SYNOPSIS
    Déplace la clé des jetons (Jwt__Cle), la clé entre serveurs (InterServeurs__Cle, si elle existe en variable) et la chaîne de connexion
    (ConnectionStrings__Pharmacie) des variables d'environnement « machine » vers le fichier protégé des secrets du serveur, puis retire ces variables.

.DESCRIPTION
    Revue de sécurité du 2026-11-29 (E1). Une variable d'environnement « machine » est lisible par tout compte du PC (une simple commande suffit) :
    le mot de passe de la base et la clé qui signe les connexions n'ont rien à y faire. Elles vont dans C:\ProgramData\Tracodex\secrets-serveur.dat :
    fichier protégé par DPAPI (portée machine), droits limités au système, aux administrateurs et, si on le donne, au compte du service de l'API.
    L'API le lit au démarrage ; une variable d'environnement encore présente reste lue (avec un avertissement au journal) : rien ne casse si ce
    script n'a pas encore été lancé sur un PC.

    Étapes (à lancer en administrateur, sur le PC serveur, idéalement hors des heures d'ouverture : l'API est redémarrée avec -Redemarrer) :
      1. contrôle : l'API est présente ; les variables machine à déplacer sont listées (leurs NOMS seulement, jamais leurs valeurs) ;
      2. « Tracodex.Api.exe --migrer-secrets » copie les valeurs dans le fichier protégé ;
      3. « Tracodex.Api.exe --verifier-secrets » relit le fichier (présence, longueur de la clé, base visée ; jamais une valeur) ;
      4. SEULEMENT si le contrôle réussit : les variables machine sont retirées ;
      5. avec -Redemarrer : le service de l'API est redémarré et /api/healthcheck contrôlé.
    Sans -Redemarrer, le service garde en mémoire les valeurs d'avant jusqu'à son prochain redémarrage (rien ne change pour les postes).

    Retour arrière : remettre les variables machine (valeurs du coffre) suffit, l'API les relit et elles l'emportent sur le fichier.
    Le fichier n'est jamais supprimé par ce script.

    Clé entre serveurs (InterServeurs__Cle, décision du 2026-11-29) : secret distinct de la clé des jetons, qui signe les échanges entre les deux
    serveurs ; elle n'est jamais obligatoire ici. Absente (cas normal d'un poste installé avant cette décision), elle se pose avec
    « Tracodex.Api.exe --definir-secret InterServeurs:Cle » sur les DEUX serveurs (même valeur, scripts\second-serveur\initialiser-second-serveur.ps1) ;
    jusque-là la signature reste dérivée de la clé des jetons, avec un avertissement au journal.

    Même opération sur le 2e serveur : lancer ce script sur chaque PC serveur. Ce PC ne doit avoir AUCUNE session Windows d'employé (DPAPI en
    portée machine ne distingue pas les comptes Windows locaux : voir docs/mise-en-production.md, « Secrets du serveur »).

.PARAMETER DossierApi
    Dossier de l'API (défaut : C:\Program Files\Tracodex\Api).

.PARAMETER ServiceApi
    Nom du service Windows de l'API (défaut : « Tracodex API »).

.PARAMETER CompteService
    Compte Windows du service s'il n'est pas LocalSystem (ex. « NT SERVICE\Tracodex API », voir passer-api-compte-service.ps1) : il reçoit la
    lecture du fichier.

.PARAMETER Redemarrer
    Redémarre le service de l'API à la fin et contrôle /api/healthcheck.

.EXAMPLE
    .\scripts\mep\migrer-secrets-serveur.ps1 -WhatIf
    .\scripts\mep\migrer-secrets-serveur.ps1 -Redemarrer
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [string]$DossierApi = "C:\Program Files\Tracodex\Api",
    [string]$ServiceApi = "Tracodex API",
    [string]$CompteService = "",
    [switch]$Redemarrer
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'migrer-secrets-serveur' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
