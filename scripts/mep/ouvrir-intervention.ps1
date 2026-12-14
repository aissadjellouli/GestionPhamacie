<#
.SYNOPSIS
    Ouvre un compte Windows « intervention » temporaire pour un réparateur ou un tiers sur le PC serveur (traces activées, rapport remis au titulaire).

.DESCRIPTION
    À lancer dans une invite PowerShell OUVERTE EN ADMINISTRATEUR sur le PC serveur, par l'administrateur du PC (jamais par le titulaire ni un employé).
    L'API tourne sous un compte de service sans droit d'administrateur : elle ne crée aucun compte Windows ; c'est ce script qui le fait.

    Le script :
      1. refuse s'il n'est pas lancé en administrateur ou si une intervention est déjà ouverte (compte, état local ou ligne de la base) ;
      2. note l'état de l'audit Windows, puis active les traces utiles : ouvertures et fermetures de session, accès au dossier des données PostgreSQL
         (liste de contrôle d'accès système sur ce dossier, lecture, pour ce compte seulement) ;
      3. crée le compte local « TracodexIntervention » (nom fixe), membre du groupe Utilisateurs ou Administrateurs selon -Niveau, qui EXPIRE à la fin prévue ;
      4. crée une tâche planifiée SYSTEM de secours qui ferme l'intervention à l'échéance (fermer-intervention.ps1) ;
      5. inscrit l'intervention dans la base (table intervention_technique, jamais effacée) ;
      6. affiche UNE SEULE FOIS le mot de passe aléatoire : le remettre à l'intervenant. Il n'est écrit nulle part (ni disque, ni base, ni journal).
    Au moindre échec, tout ce qui a été fait est défait. Fermer avec fermer-intervention.ps1 : le rapport des traces est remis au titulaire.
    Procédure complète : docs\mise-en-production.md, « Intervention d'un tiers sur le PC serveur ».

.PARAMETER Intervenant
    Nom de la personne qui intervient (obligatoire).

.PARAMETER Societe
    Société de l'intervenant (facultatif).

.PARAMETER Motif
    Raison de l'intervention (obligatoire).

.PARAMETER ReferenceCentrale
    N° de l'intervention du serveur central (facultatif).

.PARAMETER DureeHeures
    Durée du compte, de 1 à 72 heures (défaut : 4). Au-delà, ouvrir une nouvelle intervention après la fermeture de la première.

.PARAMETER Niveau
    Droits du compte, OBLIGATOIRE et jamais supposé : « standard » (membre du groupe Utilisateurs) ou « administrateur » (membre du groupe Administrateurs
    du PC : accès complet). À décider avec l'intervenant avant d'ouvrir.

.PARAMETER Base
    Nom de la base (défaut : tracodex).

.PARAMETER CompteBase
    Compte PostgreSQL qui écrit l'intervention (défaut : pharma_app). Mot de passe : pgpass.conf du dossier des données du logiciel, ou demandé sans écho.

.PARAMETER Hote
    Hôte PostgreSQL (défaut : localhost).

.PARAMETER Port
    Port PostgreSQL (défaut : 5432).

.PARAMETER PgBin
    Dossier bin de PostgreSQL (défaut : version la plus récente de C:\Program Files\PostgreSQL).

.PARAMETER DossierDonneesPostgres
    Dossier des données de PostgreSQL à tracer (défaut : le dossier « data » à côté de « bin »).

.PARAMETER DossierEtat
    Dossier de l'état local de l'intervention (défaut : C:\ProgramData\Tracodex\Intervention, droits : SYSTEM et administrateurs).

.EXAMPLE
    .\scripts\mep\ouvrir-intervention.ps1 -Intervenant "Nom Prénom" -Societe "Société" -Motif "Disque en panne" -Niveau standard
    .\scripts\mep\ouvrir-intervention.ps1 -Intervenant "Nom Prénom" -Motif "Réinstallation de Windows" -Niveau administrateur -DureeHeures 8 -ReferenceCentrale 12
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$Intervenant,
    [string]$Societe = "",
    [Parameter(Mandatory)] [string]$Motif,
    [string]$ReferenceCentrale = "",
    [int]$DureeHeures = 4,
    [Parameter(Mandatory)] [ValidateSet("standard", "administrateur")] [string]$Niveau,
    [string]$Base = "tracodex",
    [string]$CompteBase = "pharma_app",
    [string]$Hote = "localhost",
    [int]$Port = 5432,
    [string]$PgBin = "",
    [string]$DossierDonneesPostgres = "",
    [string]$DossierEtat = ""
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'ouvrir-intervention' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
