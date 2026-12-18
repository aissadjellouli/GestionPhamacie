<#
.SYNOPSIS
    OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Tire au hasard les secrets d'un essai dans des machines virtuelles
    (docs\essai-machines-virtuelles.md § 2) et les range dans le dossier d'essai, hors dépôt. Rien n'est affiché.

.DESCRIPTION
    Crée, s'ils manquent (un secret existant n'est JAMAIS remplacé : les machines déjà installées s'en servent) :
      motdepasse.txt           compte Windows « tracodex » des machines (17 caractères) ;
      secrets\pg_postgres      superutilisateur PostgreSQL, même valeur sur les deux serveurs (20) ;
      secrets\pharma_app       compte de l'application (20) ;
      secrets\phrase_pfx       phrase de passe du PFX de l'autorité de la pharmacie (20) ;
      secrets\jwt              Jwt:Cle (72) ;
      secrets\interserveurs    InterServeurs:Cle, différente de Jwt:Cle (72) ;
      secrets\replication      compte de réplication du 2e serveur (20) ;
      central : secrets\central_proprietaire (propriétaire de la base centrale), cloud_api (pharma_cloud_api), central_ecrans
      (compte des écrans), central_cles (TRACODEX_CENTRAL_MOT_DE_PASSE, clés de l'autorité du central), phrase_ecrans (PFX des écrans) ;
      Qarib : secrets\qarib_proprietaire, qarib_app (qarib_patient_app), qarib_chiffrement et qarib_empreinte (32 octets en base64,
      différentes) ;
      officine : secrets\titulaire_officine (mot de passe choisi pour le compte « titulaire » à sa première connexion).
    Le dossier est fermé aux autres comptes (droits limités à l'utilisateur courant et au système).

.EXAMPLE
    .\scripts\dev\vm\generer_secrets.ps1
#>
[CmdletBinding()]
param()
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "vm_communs.ps1")

function New-Aleatoire([int]$Longueur, [string]$Alphabet) {
    $octets = New-Object byte[] $Longueur
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($octets)
    -join ($octets | ForEach-Object { $Alphabet[$_ % $Alphabet.Length] })
}

$alnum = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789"
$cle = "ABCDEFGHJKLMNPQRSTUVWXYZabcdefghijkmnpqrstuvwxyz23456789"
New-Item -ItemType Directory -Force $DossierSecrets, $DossierJournaux | Out-Null
icacls $DossierEssai /inheritance:r /grant:r "${env:USERNAME}:(OI)(CI)F" "*S-1-5-18:(OI)(CI)F" | Out-Null

$voulus = [ordered]@{
    $FichierMotDePasse                         = @(14, $alnum, "#7a")   # suffixe : les règles de mot de passe de Windows (3 classes)
    (Join-Path $DossierSecrets "pg_postgres")   = @(20, $alnum, "")
    (Join-Path $DossierSecrets "pharma_app")    = @(20, $alnum, "")
    (Join-Path $DossierSecrets "phrase_pfx")    = @(20, $alnum, "")
    (Join-Path $DossierSecrets "jwt")           = @(72, $cle, "")
    (Join-Path $DossierSecrets "interserveurs") = @(72, $cle, "")
    (Join-Path $DossierSecrets "replication")   = @(20, $alnum, "")
    (Join-Path $DossierSecrets "central_proprietaire") = @(20, $alnum, "")
    (Join-Path $DossierSecrets "cloud_api")     = @(20, $alnum, "")
    (Join-Path $DossierSecrets "central_ecrans") = @(20, $alnum, "")
    (Join-Path $DossierSecrets "central_cles")  = @(24, $alnum, "")
    (Join-Path $DossierSecrets "phrase_ecrans") = @(20, $alnum, "")
    (Join-Path $DossierSecrets "qarib_proprietaire") = @(20, $alnum, "")
    (Join-Path $DossierSecrets "qarib_app")     = @(20, $alnum, "")
    (Join-Path $DossierSecrets "qarib_chiffrement") = @(0, "", "")
    (Join-Path $DossierSecrets "qarib_empreinte") = @(0, "", "")
    (Join-Path $DossierSecrets "titulaire_officine") = @(16, $alnum, "#7a")   # compte « titulaire » de l'officine d'essai
    # Comptes des « anciens logiciels » fictifs de l'essai de reprise (scripts\dev\vm\reprise) ; suffixe : règles de SQL Server (3 classes)
    (Join-Path $DossierSecrets "ancien_postgres")  = @(16, $alnum, "")
    (Join-Path $DossierSecrets "ancien_sqlserver") = @(16, $alnum, "#7a")
    (Join-Path $DossierSecrets "ancien_mariadb")   = @(16, $alnum, "")
    (Join-Path $DossierSecrets "ancien_firebird")  = @(16, $alnum, "")
}
foreach ($f in $voulus.Keys) {
    if (Test-Path $f) { "Existe déjà, gardé : $f"; continue }
    $v = $voulus[$f]
    if ($v[0] -eq 0) {   # clé de 32 octets en base64
        $o = New-Object byte[] 32; [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($o)
        [IO.File]::WriteAllText($f, [Convert]::ToBase64String($o))
    }
    else { [IO.File]::WriteAllText($f, (New-Aleatoire $v[0] $v[1]) + $v[2]) }
    "Créé : $f"
}
