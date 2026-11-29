<#
.SYNOPSIS
    2e serveur : ouvre le port PostgreSQL (5432) du serveur PRINCIPAL à l'adresse du 2e serveur, et à elle seule.

.DESCRIPTION
    À lancer sur le serveur principal, en administrateur Windows, AVANT initialiser-second-serveur.ps1 (docs/mise-en-production.md,
    parcours C). Crée une règle de pare-feu Windows entrante : TCP, port 5432, profil Privé, adresse distante = l'IP donnée.
    Rien n'est deviné : l'adresse est obligatoire, une seule IPv4 (pas de plage, pas de « Any », pas de 0.0.0.0).

    Règle à nom fixe : relancé (même adresse ou nouvelle adresse), le script REMPLACE la règle, sans doublon.
      - Retour d'un serveur réparé (F4) ou changement d'IP du 2e serveur : relancer ce script avec la nouvelle adresse,
        sur le serveur qui est principal à ce moment-là.
      - Plus de 2e serveur : -Retirer supprime la règle.

    Contrôles de sécurité (le port 5432 ne doit JAMAIS être ouvert au reste du réseau) :
      - avertissement si une AUTRE règle entrante active ouvre le port 5432 (le script ne la modifie pas, il la nomme) ;
      - avertissement si le port est ouvert à toutes les adresses distantes par une règle d'un autre nom.

    Ce script ne touche NI postgresql.conf NI pg_hba.conf : voir preparer-principal.ps1, qui règle listen_addresses (adresse du
    principal ajoutée) et écrit les lignes pg_hba.conf limitées à /32 (2e serveur ET principal).
    -WhatIf : n'écrit rien, annonce ce qui serait fait. -Confirm : demande confirmation avant chaque action.

.EXAMPLE
    .\ouvrir-port-base.ps1 -AdresseSecond 192.168.1.21 -WhatIf
.EXAMPLE
    .\ouvrir-port-base.ps1 -AdresseSecond 192.168.1.21
.EXAMPLE
    .\ouvrir-port-base.ps1 -AdresseSecond 192.168.1.21 -Retirer
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = "Medium")]
param(
    [Parameter(Mandatory)] [string]$AdresseSecond,   # IPv4 du 2e serveur : seule adresse autorisée à joindre le port
    [int]   $Port = 5432,
    [switch]$Retirer                                  # supprime la règle (plus de 2e serveur)
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'ouvrir-port-base' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
