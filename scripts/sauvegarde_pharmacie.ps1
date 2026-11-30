# =====================================================================
# Sauvegarde automatique de la base PostgreSQL de l'officine
# A planifier chaque soir via le Planificateur de taches Windows.
# DEPANNAGE SEULEMENT (decision du titulaire du 2026-11-26) : la sauvegarde
# de l'officine est celle de l'application (Administration, Sauvegardes).
# Ce script ne sert que si l'API ne peut plus demarrer ; jamais les deux
# a la fois : le retirer du planificateur des que l'API repart.
#
# Mot de passe : jamais dans ce script. Creer une fois le fichier
#   C:\ProgramData\Tracodex\pgpass.conf
# avec une seule ligne (hote:port:base:compte:mot de passe) :
#   localhost:5432:tracodex:pharma_app:<mot de passe de pharma_app>
# puis en limiter l'acces au compte Windows qui lance la tache :
#   icacls C:\ProgramData\Tracodex\pgpass.conf /inheritance:r /grant:r "<compte>:R"
#
# Chaque passage est inscrit au journal des sauvegardes de l'application
# (table journal_sauvegarde, ecran Administration, Sauvegardes, rubrique
# Journal) : reussie (copie faite sur le disque externe), disque_absent ou
# echouee. L'alerte "aucune sauvegarde sur le disque externe depuis N jours"
# lit ce journal. Un echec d'inscription n'arrete pas la sauvegarde.
# =====================================================================

# Parametres (revue 44) : base et dossiers adaptables sans modifier ce script
# (un PC sans lecteur D: ou E:, une base nommee autrement) ; valeurs par defaut d'origine.
param(
    [string]$Base = "tracodex",
    [string]$DossierLocal = "D:\Sauvegardes\Pharmacie",
    [string]$DossierExterne = "E:\Sauvegardes\Pharmacie",
    [int]$RetentionJours = 30
)

. (Join-Path $PSScriptRoot 'garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'sauvegarde_pharmacie' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
