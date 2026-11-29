<#
.SYNOPSIS
    Prépare le dossier commun des journaux du logiciel (C:\Logs\Tracodex) et règle ses droits.

.DESCRIPTION
    Décision du titulaire du 2026-11-28 : tous les journaux en fichiers du logiciel vont sous <lecteur du système>\Logs\Tracodex :
      - Api\            journal du serveur de l'officine (pharma-api-AAAAMMJJ.log) ;
      - Poste\<nom PC>\ journaux du poste (erreurs.log, liaison.log) ;
      - Central\        journaux du serveur central (central-api-…, central-ecrans-…), sur le serveur central seulement.
    Le logiciel crée lui-même ces dossiers s'il le peut, et se replie sur l'ancien emplacement sinon (C:\ProgramData\Tracodex\Journaux
    pour l'API, %LOCALAPPDATA%\PharmaOfficine pour le poste). Ce script les crée à l'avance et règle les droits, car un dossier créé à la
    racine du disque est lisible par tous les comptes du PC :
      - Api et Central : administrateurs et compte système seulement (plus le compte de -CompteService s'il est donné) ;
      - Poste : en plus, les utilisateurs du PC peuvent y écrire (chaque poste écrit son journal sous son compte Windows).
    Les fichiers déjà écrits ailleurs ne sont ni déplacés ni supprimés. À lancer en administrateur ; -WhatIf montre sans rien faire.
    Voir docs\manuel-mep.md (« Journaux »).

.PARAMETER Roles
    Dossiers à préparer sur ce PC : Api, Poste, Central (défaut : Api et Poste ; un PC de caisse seul : Poste).

.PARAMETER Racine
    Dossier commun (défaut : <lecteur du système>\Logs\Tracodex, celui que le logiciel utilise sans réglage).

.PARAMETER CompteService
    Compte Windows du service de l'API ou du central s'il n'est pas le compte système (ex. « NT SERVICE\Tracodex API »).

.EXAMPLE
    .\scripts\mep\creer_dossier_journaux.ps1 -WhatIf
    .\scripts\mep\creer_dossier_journaux.ps1
    .\scripts\mep\creer_dossier_journaux.ps1 -Roles Poste
#>
[CmdletBinding(SupportsShouldProcess = $true, ConfirmImpact = 'Medium')]
param(
    [ValidateSet("Api", "Poste", "Central")][string[]]$Roles = @("Api", "Poste"),
    [string]$Racine = "",
    [string]$CompteService = ""
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'creer_dossier_journaux' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
