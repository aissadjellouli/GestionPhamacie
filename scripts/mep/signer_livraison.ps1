<#
.SYNOPSIS
    Signe en Authenticode les programmes et scripts d'une livraison (lot S3 de la protection du code, préparation 2026-11-29).

.DESCRIPTION
    À lancer APRÈS le nettoyage et l'obfuscation, AVANT le manifeste signé (le manifeste scelle les octets finaux, signature comprise) ;
    creer_livraison.ps1 l'appelle quand un certificat lui est donné. Signe, avec Set-AuthenticodeSignature et un horodatage :
      - les .exe et nos .dll (Pharma.*.dll et Tracodex*.dll) ;
      - tous les .ps1 (le bloc de signature est ajouté en fin de fichier).
    Contrôle ensuite chaque fichier avec Get-AuthenticodeSignature : signataire attendu, aucun fichier non signé ; sinon la livraison est refusée.
    Aucun certificat réel n'est encore acheté (décision ouverte du titulaire) : le script s'essaie avec -CertificatEssai, un certificat
    AUTO-SIGNÉ créé pour l'occasion dans le magasin de l'utilisateur du PC des sources et supprimé en fin de script. Une livraison signée par ce
    certificat ne se livre jamais (Windows ne le reconnaît pas ; le contrôle d'un signataire réel refuse son empreinte).
    Plus tard, avec le vrai certificat : -Empreinte <empreinte du certificat du magasin> (jeton USB ou signature en ligne si le fournisseur
    l'expose au magasin ; sinon signtool.exe du SDK Windows, à brancher ici). Politique d'exécution des PC clients : « AllSigned »
    (Set-ExecutionPolicy AllSigned -Scope LocalMachine) une fois le certificat réel de l'éditeur installé comme éditeur approuvé (docs\protection-du-code.md § 10.5).

.PARAMETER Dossier
    Dossier de livraison (Api\, Poste\, scripts\).

.PARAMETER Empreinte
    Empreinte (thumbprint) du certificat de signature de code, dans Cert:\CurrentUser\My ou Cert:\LocalMachine\My. Jamais de fichier de clé en paramètre.

.PARAMETER CertificatEssai
    Crée un certificat auto-signé de test, signe avec lui, puis le supprime.

.PARAMETER Horodatage
    Serveur d'horodatage RFC 3161. Vide : aucun horodatage (essai hors ligne seulement ; une livraison réelle en exige un).
#>
param(
    [Parameter(Mandatory)][string]$Dossier,
    [string]$Empreinte = "",
    [switch]$CertificatEssai,
    [string]$Horodatage = ""
)

$ErrorActionPreference = "Stop"
if (-not (Test-Path -LiteralPath $Dossier -PathType Container)) { throw "Dossier de livraison introuvable : $Dossier" }
if (-not $CertificatEssai -and -not $Empreinte) { throw "Précisez -Empreinte (certificat réel) ou -CertificatEssai (essai)." }
if ($CertificatEssai -and $Empreinte) { throw "-Empreinte et -CertificatEssai s'excluent." }
if (-not $CertificatEssai -and -not $Horodatage) { throw "Un certificat réel exige un serveur d'horodatage (-Horodatage), sinon la signature expire avec le certificat." }

$certificat = $null
$cree = $false
try {
    if ($CertificatEssai) {
        $certificat = New-SelfSignedCertificate -Type CodeSigningCert -Subject "CN=Essai signature livraison (ne se livre pas)" -CertStoreLocation "Cert:\CurrentUser\My" -NotAfter (Get-Date).AddDays(2)
        $cree = $true
        Write-Warning "Signature avec un certificat de TEST auto-signé : cette livraison ne se livre pas."
    }
    else {
        $certificat = @(Get-ChildItem "Cert:\CurrentUser\My", "Cert:\LocalMachine\My" -CodeSigningCert | Where-Object { $_.Thumbprint -eq $Empreinte.Replace(' ', '').ToUpperInvariant() }) | Select-Object -First 1
        if (-not $certificat) { throw "Certificat de signature de code introuvable dans les magasins (empreinte donnée en paramètre)." }
    }

    $fichiers = @(Get-ChildItem -LiteralPath $Dossier -Recurse -File | Where-Object {
            $_.Extension -ieq ".ps1" -or $_.Extension -ieq ".exe" -or ($_.Extension -ieq ".dll" -and ($_.Name -like "Pharma.*" -or $_.Name -like "Tracodex*"))
        })
    Write-Host "== Signature Authenticode : $($fichiers.Count) fichier(s)" -ForegroundColor Cyan
    foreach ($f in $fichiers) {
        $parametres = @{ FilePath = $f.FullName; Certificate = $certificat; HashAlgorithm = "SHA256" }
        if ($Horodatage) { $parametres.TimestampServer = $Horodatage }
        $r = Set-AuthenticodeSignature @parametres
        if (-not $r.SignerCertificate) { throw "Signature refusée pour $($f.Name) : $($r.StatusMessage)" }
    }

    # Contrôle : aucun fichier non signé, signataire attendu. Un certificat auto-signé n'est jamais « Valid » (racine non approuvée) : seul le signataire est exigé.
    foreach ($f in $fichiers) {
        $s = Get-AuthenticodeSignature -LiteralPath $f.FullName
        if (-not $s.SignerCertificate -or $s.SignerCertificate.Thumbprint -ne $certificat.Thumbprint) { throw "$($f.Name) n'est pas signé par le certificat attendu : livraison refusée." }
        if (-not $CertificatEssai -and $s.Status -ne "Valid") { throw "$($f.Name) : signature non valide ($($s.Status)) : livraison refusée." }
    }
    Write-Host "   [OK] $($fichiers.Count) fichier(s) signés par le certificat attendu." -ForegroundColor Green
}
finally {
    if ($cree -and $certificat) { Remove-Item -LiteralPath "Cert:\CurrentUser\My\$($certificat.Thumbprint)" -Force -ErrorAction SilentlyContinue }
}
