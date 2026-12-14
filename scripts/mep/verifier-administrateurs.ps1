<#
.SYNOPSIS
    Liste les membres du groupe Administrateurs du PC serveur et avertit si le compte Windows du titulaire en fait partie.

.DESCRIPTION
    Le compte Windows du titulaire ne doit JAMAIS être administrateur du PC serveur (décision du titulaire du 2026-12-13) : un administrateur du PC peut lire
    la base, les journaux et les sauvegardes, et effacer les traces. À lancer dans une invite PowerShell ouverte en administrateur (ou non : la lecture du
    groupe est permise à tout compte). Code de retour : 0 conforme, 2 le compte du titulaire est administrateur.
    Qui garde le compte administrateur du PC serveur n'est pas décidé par le logiciel : voir docs\mise-en-production.md.

.PARAMETER CompteTitulaire
    Compte Windows du titulaire (« NOMPC\nom » ou « nom »).

.EXAMPLE
    .\scripts\mep\verifier-administrateurs.ps1 -CompteTitulaire "PCSERVEUR\titulaire"
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)] [string]$CompteTitulaire
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'verifier-administrateurs' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
