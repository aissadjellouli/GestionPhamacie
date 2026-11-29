<#
.SYNOPSIS
    Fait tourner l'API sous un compte de service virtuel (« NT SERVICE\<nom du service> ») au lieu de LocalSystem, avec les droits qu'il lui faut.

.DESCRIPTION
    Revue de sécurité du 2026-11-29 (M1). LocalSystem peut tout faire sur le PC : une faille de l'API devient une prise de contrôle du serveur. Un
    compte de service virtuel n'a de droits que ceux qu'on lui donne, sans mot de passe à gérer. Ce script :
      1. donne au compte le droit de MODIFIER les dossiers de données (C:\ProgramData\Tracodex, dont GED, secrets, sauvegardes) et des journaux
         (C:\Logs\Tracodex\Api, via creer_dossier_journaux.ps1) ; les fichiers de secrets déjà là (droits protégés) reçoivent aussi ce droit ;
      2. donne le même droit aux dossiers supplémentaires demandés (-DossiersEnPlus : dossier GED ou de sauvegardes réglés ailleurs, export CHIFA…) ;
      3. donne au compte le droit de LECTURE seule (jamais d'écriture) sur le fichier de la clé de CE serveur pour l'offre (décision du titulaire
         du 2026-11-29) : clé CNG de machine « PharmaOfficine-Serveur » (CleServeurCng.Nom, src\Pharma.Infrastructure\Offre\CleServeur.cs), créée par
         « Tracodex.Api.exe --creer-cle-serveur » avec les droits système et administrateurs seulement. Windows range une clé de machine dans un
         fichier de C:\ProgramData\Microsoft\Crypto\Keys (fournisseur logiciel) ou PCPKSP (TPM), nommé par un condensé : le script le retrouve
         en cherchant le nom de la clé DANS ces fichiers (lecture seule, aucune valeur affichée) et ne pose le droit que sur ce(s) fichier(s) ;
      3 bis. donne aussi au compte le droit de lecture ET D'USAGE dans le descripteur de sécurité PROPRE de la clé (propriété CNG « Security Descr »,
         décision du titulaire du 2026-11-29), pour ce compte seulement : « Tracodex.Api.exe --autoriser-cle-serveur "<compte>" » (administrateur ;
         idempotent ; refuse un groupe ou un compte large). Le fichier de la clé et le descripteur de la clé sont deux contrôles distincts de
         Windows : sans le second, le compte virtuel est refusé même avec le droit de lecture du fichier ;
      4. règle le service sur ce compte (sc.exe config … obj=) ;
      5. avec -Redemarrer : redémarre le service et contrôle /api/healthcheck.
    -Annuler remet LocalSystem (retour arrière immédiat) et RETIRE le droit de lecture donné sur le fichier de la clé de l'offre ainsi que
    l'accès donné dans le descripteur de la clé (« Tracodex.Api.exe --retirer-cle-serveur "<compte>" ») ; les droits de modification des dossiers
    de données ne sont pas retirés.

    À vérifier AVANT de basculer un serveur en production, après le redémarrage :
      - Administration › Mon offre : la clé de CE serveur doit rester lisible (offre reconnue, empreinte affichée). Le droit dans le descripteur
        de la clé n'a pas pu être essayé sur une vraie clé de machine par le développeur : si l'écran ne la trouve plus, lancer -Annuler ;
      - une sauvegarde manuelle, l'écriture d'un document dans la GED, l'envoi de la synchronisation ;
      - le dossier d'export CHIFA et les dossiers partagés en réseau (le compte virtuel y est vu sous le nom du PC, « <PC>$ » : adapter les partages).
    Les secrets du serveur (fichier protégé) se lisent par DPAPI machine : aucun changement.
    À lancer en administrateur ; -WhatIf montre sans rien faire. Voir docs\mise-en-production.md (« Compte du service »).

.PARAMETER ServiceApi
    Nom du service de l'API (défaut : « Tracodex API »). Le compte virtuel est « NT SERVICE\<ce nom> ».

.PARAMETER DossierDonnees
    Racine des données (défaut : C:\ProgramData\Tracodex, ou l'ancien C:\ProgramData\PharmaOfficine s'il existe seul).

.PARAMETER DossiersEnPlus
    Autres dossiers où l'API écrit (Ged:Dossier, Sauvegardes, Chifa:DossierExport…), s'ils ne sont pas sous la racine des données.

.PARAMETER Redemarrer
    Redémarre le service après le changement de compte et contrôle /api/healthcheck.

.PARAMETER Annuler
    Remet le service sur LocalSystem et retire le droit de lecture donné sur le fichier de la clé de l'offre.

.PARAMETER NomCleOffre
    Nom de la clé CNG de ce serveur pour l'offre (défaut : « PharmaOfficine-Serveur », CleServeurCng.Nom).

.PARAMETER DossierApi
    Dossier de l'API (là où se trouve Tracodex.Api.exe, défaut : C:\Program Files\Tracodex\Api) : sert aux commandes --autoriser-cle-serveur
    et --retirer-cle-serveur (droits propres de la clé de l'offre).

.PARAMETER DossiersCles
    Dossiers où Windows range les clés de machine (défaut : Crypto\Keys et Crypto\PCPKSP de C:\ProgramData\Microsoft).

.EXAMPLE
    .\scripts\mep\passer-api-compte-service.ps1 -WhatIf
    .\scripts\mep\passer-api-compte-service.ps1 -DossiersEnPlus "D:\GED","D:\Sauvegardes" -Redemarrer
    .\scripts\mep\passer-api-compte-service.ps1 -Annuler -Redemarrer
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'High')]
param(
    [string]$ServiceApi = "Tracodex API",
    [string]$DossierDonnees = "",
    [string[]]$DossiersEnPlus = @(),
    [switch]$Redemarrer,
    [switch]$Annuler,
    [string]$NomCleOffre = "PharmaOfficine-Serveur",
    [string]$DossierApi = "C:\Program Files\Tracodex\Api",
    [string[]]$DossiersCles = @("$env:ProgramData\Microsoft\Crypto\Keys", "$env:ProgramData\Microsoft\Crypto\PCPKSP")
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'passer-api-compte-service' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
