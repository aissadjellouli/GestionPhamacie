<#
.SYNOPSIS
    Vérifie qu'une livraison est intacte avant son installation (ou après) : chaque fichier est comparé au manifeste signé par l'éditeur.

.DESCRIPTION
    Lot S2 de la protection du code (décision du titulaire du 2026-11-29). À lancer depuis la clé USB avant de copier la livraison, puis sur
    le PC serveur après la copie. Contrôle :
      - la signature du manifeste (manifeste-livraison.json, manifeste-livraison.sig) avec la clé publique de livraison de l'éditeur ;
      - l'empreinte SHA-256 et la taille de chaque fichier des dossiers Api, Poste et scripts présents (programmes, scripts, SQL) ;
      - qu'aucun programme ni script n'a été ajouté (.dll, .exe, .ps1, .cmd...) en plus de ceux du manifeste.
    Un seul écart : la livraison est REFUSÉE (code de sortie 1, message clair, trace dans C:\Logs\PharmaOfficine\Scripts). Aucune option ne
    contourne ce refus : l'éditeur fournit un nouveau manifeste signé si un fichier doit changer.
    -Proteger : après un contrôle réussi, pose les droits en lecture seule pour les utilisateurs sur les dossiers contrôlés (administrateurs
    et système : contrôle total ; PowerShell en administrateur).

.PARAMETER Racine
    Dossier qui contient manifeste-livraison.json (la livraison sur la clé USB, ou « C:\Program Files\PharmaOfficine » après installation).
    Vide : le dossier parent de scripts.

.PARAMETER Dossiers
    Dossiers à contrôler sous la racine. Vide : Api, Poste et scripts, ceux qui existent.

.EXAMPLE
    .\scripts\verifier_livraison.ps1 -Racine E:\Livraison

.EXAMPLE
    .\scripts\verifier_livraison.ps1 -Proteger
#>
param(
    [string]$Racine = "",
    [string[]]$Dossiers = @(),
    [switch]$Proteger
)

$ErrorActionPreference = "Stop"
if (-not $Racine) { $Racine = Get-RacineLivraison $PSScriptRoot }
if (-not $Racine -or -not (Test-Path -LiteralPath $Racine -PathType Container)) { throw "Racine de la livraison introuvable : précisez -Racine." }
$Racine = (Resolve-Path -LiteralPath $Racine).Path
if ($Dossiers.Count -eq 0) {
    $Dossiers = @("Api", "Poste", "scripts") | Where-Object { Test-Path -LiteralPath (Join-Path $Racine $_) -PathType Container }
}
if ($Dossiers.Count -eq 0) { throw "Aucun dossier à contrôler sous $Racine (Api, Poste, scripts)." }

$verifies = Assert-LivraisonIntacte -Racine $Racine -Dossiers $Dossiers
Write-Host "[OK] Livraison conforme au manifeste signé : $verifies fichier(s) contrôlés ($($Dossiers -join ', '))." -ForegroundColor Green
if ($Proteger) {
    foreach ($d in $Dossiers) { Set-LectureSeuleLivraison (Join-Path $Racine $d) }
    Write-Host "[OK] Droits en lecture seule posés pour les utilisateurs : $($Dossiers -join ', ')." -ForegroundColor Green
}
