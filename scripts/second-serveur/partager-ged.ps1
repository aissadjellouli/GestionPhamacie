<#
.SYNOPSIS
    2e serveur : partage la GED du serveur PRINCIPAL en LECTURE SEULE, au seul compte de copie et à la seule adresse du 2e serveur.

.DESCRIPTION
    À lancer sur le serveur qui est principal (ou qui doit être lu : voir F4), en administrateur Windows, AVANT copier-ged.ps1
    (docs/mise-en-production.md, parcours C). Script dédié (et non une option de copier-ged.ps1) : il tourne sur une autre machine,
    avec d'autres droits, et sa simulation (-Essai ou -WhatIf) doit pouvoir être relue seule.
    Crée, chacun sans doublon (relancé, le script REMPLACE) :
      1. le compte local dédié -Compte (« PharmaGedCopie ») : aucun groupe, pas d'administrateur, mot de passe demandé (14 caractères
         au moins, deux saisies, jamais écrit) à saisir à l'identique sur le 2e serveur (copier-ged.ps1 -Installer) ;
      2. un droit NTFS « lecture et exécution » (ajout) de ce compte sur le dossier de la GED : rien n'est retiré ;
      3. le partage SMB masqué (-NomPartage, « PharmaGED$ »), LECTURE SEULE pour ce compte et lui seul : jamais « Tout le monde »,
         pas de contrôle total ni de modification ; accès filtré selon les droits, chiffrement SMB exigé ;
      4. une règle de pare-feu entrante : TCP 445 (SMB), profil Privé, adresse distante = l'IP du 2e serveur, et elle seule.
    Contrôles : avertissement si le partage donne un droit à un autre compte (surtout « Tout le monde ») ; avertissement si une AUTRE
    règle entrante active ouvre le port 445 (le script ne la modifie pas, il la nomme ; elle ne doit pas ouvrir 445 au réseau).
    -DossierOrdonnances : seulement si Ordonnances__Dossier sort de la GED (deuxième partage, -NomPartageOrdonnances).
    -Retirer : supprime les partages et la règle (le compte est gardé : Remove-LocalUser PharmaGedCopie pour le supprimer).
    -Essai (ou -WhatIf) : n'écrit rien, annonce ce qui serait fait. -Confirm : confirmation avant chaque action.

    Changement d'IP du 2e serveur, bascule (F3) ou retour (F4) : relancer ce script avec la nouvelle adresse, sur le serveur qui
    est principal à ce moment-là ; sur l'autre, -Retirer.

.EXAMPLE
    .\partager-ged.ps1 -AdresseSecond 192.168.1.21 -Essai
.EXAMPLE
    .\partager-ged.ps1 -AdresseSecond 192.168.1.21
.EXAMPLE
    .\partager-ged.ps1 -AdresseSecond 192.168.1.21 -Retirer
#>
[CmdletBinding(SupportsShouldProcess, ConfirmImpact = "Medium")]
param(
    [Parameter(Mandatory)] [string]$AdresseSecond,   # IPv4 du serveur qui copie : seule adresse autorisée à joindre le port 445
    [string]$DossierGed                = "",         # vide : Ged__Dossier de la machine, sinon C:\ProgramData\Tracodex\GED
    [string]$DossierOrdonnances        = "",         # seulement si Ordonnances__Dossier sort de la GED
    [string]$NomPartage                = 'PharmaGED$',
    [string]$NomPartageOrdonnances     = 'PharmaOrdonnances$',
    [string]$Compte                    = "PharmaGedCopie",
    [int]   $Port = 445,
    [switch]$Retirer,
    [switch]$Essai
)

. (Join-Path $PSScriptRoot '..\garde_script.ps1'); & (Get-OutilTracodex) @(ConvertTo-ArgumentsOutil 'partager-ged' $PSBoundParameters $PSScriptRoot); exit $LASTEXITCODE
