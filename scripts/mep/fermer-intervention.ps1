<#
.SYNOPSIS
    Ferme l'intervention d'un tiers sur le PC serveur : supprime le compte, remet l'audit comme avant et remet le rapport des traces au titulaire.

.DESCRIPTION
    À lancer dans une invite PowerShell OUVERTE EN ADMINISTRATEUR, ou automatiquement à l'échéance par la tâche SYSTEM « Tracodex fermeture de l'intervention »
    créée par ouvrir-intervention.ps1 (-Automatique). Le script :
      1. ferme les sessions ouvertes du compte, le désactive, retire l'audit du dossier des données PostgreSQL, remet l'audit Windows comme avant, supprime
         le compte et son profil, supprime la tâche de secours ;
      2. rassemble les traces de la période : ouvertures et fermetures de session du compte et accès au dossier des données (journal Sécurité), arrêts et
         démarrages du service PostgreSQL (journal Système), connexions à la base par autre chose que l'API (relevées par l'API) ;
      3. écrit le rapport (texte lisible) dans intervention_technique et le met en file d'envoi pour le titulaire (e-mail, messages de contrôle interne).
    Codes de retour : 0 fermée et rapport écrit ; 2 compte fermé mais base inaccessible (relancer ce script à la main : l'état est gardé).
    Le compte est toujours fermé même si la base est inaccessible. La tâche automatique ne peut écrire dans la base que si le fichier pgpass.conf existe dans
    le dossier des données du logiciel ; sinon, relancer ce script à la main après l'échéance.

.PARAMETER Automatique
    Lancé par la tâche de secours (aucune question posée).

.PARAMETER Base
    Nom de la base (défaut : celui noté à l'ouverture, sinon tracodex).

.PARAMETER CompteBase
    Compte PostgreSQL (défaut : celui noté à l'ouverture, sinon pharma_app).

.PARAMETER Hote
    Hôte PostgreSQL (défaut : localhost).

.PARAMETER Port
    Port PostgreSQL (défaut : 5432).

.PARAMETER PgBin
    Dossier bin de PostgreSQL (défaut : celui noté à l'ouverture).

.PARAMETER DossierEtat
    Dossier de l'état local de l'intervention (défaut : C:\ProgramData\Tracodex\Intervention).

.EXAMPLE
    .\scripts\mep\fermer-intervention.ps1
#>
[CmdletBinding()]
param(
    [switch]$Automatique,
    [string]$Base = "",
    [string]$CompteBase = "",
    [string]$Hote = "",
    [int]$Port = 0,
    [string]$PgBin = "",
    [string]$DossierEtat = ""
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'fermer-intervention' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
