<#
.SYNOPSIS
    OUTIL DE DEVELOPPEMENT ET DE TEST, JAMAIS DE PRODUCTION. Prépare la vraie publication du serveur central vers le site public
    (Tracodex Qarib) : étapes 11.3 à 11.6 de mise-en-production.md, détail dans docs/vitrine-dev-reelle.md et vitrine-exploitation.md § 10.2.
    « go script publication dev » du titulaire, 2026-12-10.

.DESCRIPTION
    Idempotent : le relancer réutilise ce qui existe (clé, certificats) et ne remplace jamais rien.
    N'écrit dans AUCUNE configuration réelle (appsettings, launchSettings, variables d'utilisateur, service) : il produit un fichier de
    réglages SANS SECRET (adresses, chemins, clé publique, empreintes) que le titulaire recopie lui-même là où il le décide.
    N'ouvre JAMAIS l'interrupteur de l'éditeur (cases R1, R4, R7) : décision du titulaire, à l'écran Tracodex Qarib du central.

    Étapes :
      1. garde-fous : base centrale de développement ou de test seulement (pharmacie_cloud_dev, pharmacie_cloud_test, ou un nom
         contenant « essai ») ; ASPNETCORE_ENVIRONMENT jamais « Production » ; variables présentes (contrôle sans afficher de valeur) ;
      2. clé de signature du central : réutilisée si le fichier existe (--vitrine-cle afficher), sinon créée (--vitrine-cle generer) ;
      3. certificat client du central (--vitrine-cle certificat) s'il manque ; empreinte SHA-256 recalculée depuis le PFX ;
      4. certificat TLS du port d'ingestion du site (auto-signé, localhost) s'il manque ; empreinte SHA-256 ;
      5. fichier de réglages <DossierSite>\reglages-publication-<base>.txt ;
      -Verifier : contrôle du site (scripts\mep\verifier_vitrine.ps1), une fois les réglages posés et les programmes relancés.

    Secrets lus dans les variables (jamais en paramètre, jamais affichés, jamais écrits) :
      PHARMA_CLOUD_MOT_DE_PASSE        mot de passe du dossier du central (clé de signature, PFX client)
      TRACODEX_VITRINE_CERTIFICAT_MDP  mot de passe du PFX TLS du port d'ingestion (posé par le titulaire, docs/vitrine-dev-reelle.md § 1)
      PHARMA_CLOUD_ADMIN_CONNEXION     connexion du propriétaire de la base centrale, posée pour la FENÊTRE seulement (sinon demandée)

.PARAMETER Base
    Base centrale visée (défaut : pharmacie_cloud_dev).
.PARAMETER DossierSite
    Dossier hors dépôt du site public de dev ou de test (défaut : C:\MesAtlassian\demo-tracodex\outils\qarib-dev).
.PARAMETER OutilCentral
    Pharma.Cloud.Api.dll déjà compilé. Défaut : le script compile Pharma.Cloud.Api HORS du dépôt
    (%LOCALAPPDATA%\PharmaOfficine\central-dev\outil-publication) ; un outil plus ancien que les commandes --vitrine-cle démarrerait
    le serveur au lieu de la commande (constaté le 2026-12-10 avec l'outil du 2026-11-21).
.PARAMETER AdresseIngestion
    Adresse du port d'ingestion du site (défaut : https://localhost:5097).
.PARAMETER Verifier
    Contrôle seulement le site (port public 5096 et port d'ingestion), sans rien créer.

.EXAMPLE
    $env:PHARMA_CLOUD_ADMIN_CONNEXION = '<connexion du propriétaire>'   # fenêtre seulement
    .\scripts\dev\preparer_publication_vitrine.ps1
    .\scripts\dev\preparer_publication_vitrine.ps1 -Verifier
#>
[CmdletBinding()]
param(
    [string]$Base = "pharmacie_cloud_dev",
    [string]$DossierSite = "C:\MesAtlassian\demo-tracodex\outils\qarib-dev",
    [string]$OutilCentral = "",
    [string]$AdresseIngestion = "https://localhost:5097",
    [switch]$Verifier
)
$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

function Write-Etape([string]$t) { Write-Host ""; Write-Host "== $t" -ForegroundColor Cyan }

# ---------------------------------------------------------------- garde-fous (fonctions testées par ScriptPublicationVitrineTests)
function Test-BaseAutorisee([string]$Nom) {
    return [bool]($Nom -cmatch '^pharmacie_cloud_(dev|test|[a-z0-9_]*essai[a-z0-9_]*)$')
}

function Get-Variable2([string]$Nom) {
    foreach ($portee in 'Process', 'User') { $v = [Environment]::GetEnvironmentVariable($Nom, $portee); if ($v) { return $v } }
    return $null
}

function Get-EmpreintePfx([string]$Chemin, [string]$MotDePasse) {
    $c = New-Object System.Security.Cryptography.X509Certificates.X509Certificate2($Chemin, $MotDePasse,
        [System.Security.Cryptography.X509Certificates.X509KeyStorageFlags]::EphemeralKeySet)
    try { return ([BitConverter]::ToString([System.Security.Cryptography.SHA256]::Create().ComputeHash($c.RawData))).Replace('-', '') }
    finally { $c.Dispose() }
}

function Set-ConnexionBase([string]$Connexion, [string]$Nom) {
    if ($Connexion -match '(?i)(^|;)\s*Database\s*=') { return ($Connexion -replace '(?i)((^|;)\s*Database\s*=)[^;]*', "`${1}$Nom") }
    return "$Connexion;Database=$Nom"
}

if ($MyInvocation.InvocationName -eq '.') { return }   # chargé par un test : fonctions seulement

if (-not (Test-BaseAutorisee $Base)) { throw "Refusé : base « $Base ». Seulement pharmacie_cloud_dev, pharmacie_cloud_test ou une copie d'essai." }
if ((Get-Variable2 'ASPNETCORE_ENVIRONMENT') -eq 'Production') { throw "Refusé : ASPNETCORE_ENVIRONMENT = Production." }

$sitePublic = "http://127.0.0.1:5096"
if ($Verifier) {
    Write-Etape "Contrôle du site public (état « fermee » normal tant que l'interrupteur de l'éditeur est coupé)"
    $pfx = if (Get-Variable2 'PHARMA_CLOUD_DOSSIER') { Join-Path (Get-Variable2 'PHARMA_CLOUD_DOSSIER') "cles-vitrine\client-dev.pfx" } else { "" }
    if ($pfx -and -not (Test-Path $pfx)) { $pfx = "" }
    & (Join-Path $PSScriptRoot "..\mep\verifier_vitrine.ps1") -AdressePublique $sitePublic -AdresseIngestion $AdresseIngestion -CertificatClient $pfx
    return
}

Write-Etape "1. Contrôles"
$dossierCentral = Get-Variable2 'PHARMA_CLOUD_DOSSIER'
$mdpCentral = Get-Variable2 'PHARMA_CLOUD_MOT_DE_PASSE'
$mdpTls = Get-Variable2 'TRACODEX_VITRINE_CERTIFICAT_MDP'
foreach ($p in @(@('PHARMA_CLOUD_DOSSIER', $dossierCentral), @('PHARMA_CLOUD_MOT_DE_PASSE', $mdpCentral), @('TRACODEX_VITRINE_CERTIFICAT_MDP', $mdpTls))) {
    Write-Host ("  {0} : {1}" -f $p[0], [bool]$p[1])
    if (-not $p[1]) { throw "Variable $($p[0]) absente : voir docs/vitrine-dev-reelle.md § 1 (posée par le titulaire)." }
}
if (-not $OutilCentral) {
    $sortieOutil = Join-Path $env:LOCALAPPDATA "PharmaOfficine\central-dev\outil-publication"
    Write-Host "  compilation de l'outil du central hors du dépôt : $sortieOutil"
    & dotnet build (Join-Path $PSScriptRoot "..\..\src\Pharma.Cloud.Api\Pharma.Cloud.Api.csproj") -o $sortieOutil -v q -nologo | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Compilation de Pharma.Cloud.Api en échec." }
    $OutilCentral = Join-Path $sortieOutil "Pharma.Cloud.Api.dll"
}
if (-not (Test-Path $OutilCentral)) { throw "Outil du central introuvable : $OutilCentral." }
$admin = $env:PHARMA_CLOUD_ADMIN_CONNEXION
if (-not $admin) {
    $s = Read-Host -AsSecureString "Connexion du propriétaire de $Base (chaîne Npgsql, jamais affichée)"
    $admin = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($s))
}
$admin = Set-ConnexionBase $admin $Base
New-Item -ItemType Directory -Force -Path $DossierSite | Out-Null

# Console du central : variables passées au PROCESSUS seulement, remises à leur état ensuite
function Invoke-Central([string[]]$Arguments) {
    $avant = @{}
    $vars = @{ TRACODEX_CENTRAL_DOSSIER = $dossierCentral; TRACODEX_CENTRAL_MOT_DE_PASSE = $mdpCentral; TRACODEX_CENTRAL_ADMIN_CONNEXION = $admin }
    foreach ($k in $vars.Keys) { $avant[$k] = [Environment]::GetEnvironmentVariable($k, 'Process'); [Environment]::SetEnvironmentVariable($k, $vars[$k], 'Process') }
    try {
        # Délai de 2 minutes : un outil qui ne connaît pas la commande démarrerait le serveur et ne rendrait jamais la main
        $fs = [IO.Path]::GetTempFileName(); $fe = [IO.Path]::GetTempFileName()
        try {
            $p = Start-Process dotnet -ArgumentList (@($OutilCentral) + $Arguments) -NoNewWindow -PassThru -RedirectStandardOutput $fs -RedirectStandardError $fe
            if (-not $p.WaitForExit(120000)) { $p.Kill($true); throw "Console du central sans réponse en 2 minutes ($($Arguments[0..1] -join ' ')) : outil trop ancien ?" }
            $sortie = @(Get-Content $fs -Encoding utf8) + @(Get-Content $fe -Encoding utf8)
            if ($p.ExitCode -ne 0) { throw "Console du central en échec ($($Arguments[0..1] -join ' ')) : $($sortie | Select-Object -Last 3)" }
            return @($sortie | ForEach-Object { "$_" })
        } finally { Remove-Item $fs, $fe -ErrorAction SilentlyContinue }
    } finally { foreach ($k in $vars.Keys) { [Environment]::SetEnvironmentVariable($k, $avant[$k], 'Process') } }
}

Write-Etape "2. Clé de signature du central"
$fichierCle = Join-Path $dossierCentral "cles-vitrine\signature-principale.pem"
if (Test-Path $fichierCle) { $lignes = Invoke-Central @('--vitrine-cle', 'afficher'); Write-Host "  réutilisée : $fichierCle" }
else { $null = Invoke-Central @('--vitrine-cle', 'generer'); $lignes = Invoke-Central @('--vitrine-cle', 'afficher'); Write-Host "  créée : $fichierCle (à sauvegarder hors ligne)" }
$clePublique = ($lignes | Where-Object { $_ -like 'Clé publique (SubjectPublicKeyInfo, base64) : *' } | Select-Object -First 1) -replace '^.*: ', ''
if (-not $clePublique) { throw "Clé publique non lue dans la sortie de la console." }

Write-Etape "3. Certificat client du central"
$pfxClient = Join-Path $dossierCentral "cles-vitrine\client-dev.pfx"
if (-not (Test-Path $pfxClient)) { $null = Invoke-Central @('--vitrine-cle', 'certificat', '--sortie', $pfxClient); Write-Host "  créé : $pfxClient" }
else { Write-Host "  réutilisé : $pfxClient" }
$empreinteClient = Get-EmpreintePfx $pfxClient $mdpCentral

Write-Etape "4. Certificat TLS du port d'ingestion du site (localhost)"
$pfxTls = Join-Path $DossierSite "ingestion-localhost.pfx"
if (-not (Test-Path $pfxTls)) {
    $c = New-SelfSignedCertificate -DnsName localhost -CertStoreLocation Cert:\CurrentUser\My -NotAfter (Get-Date).AddYears(2)
    try { Export-PfxCertificate -Cert $c -FilePath $pfxTls -Password (ConvertTo-SecureString $mdpTls -AsPlainText -Force) | Out-Null }
    finally { Remove-Item "Cert:\CurrentUser\My\$($c.Thumbprint)" -ErrorAction SilentlyContinue }
    Write-Host "  créé : $pfxTls"
} else { Write-Host "  réutilisé : $pfxTls" }
$empreinteTls = Get-EmpreintePfx $pfxTls $mdpTls

Write-Etape "5. Fichier de réglages (sans secret)"
$fichier = Join-Path $DossierSite "reglages-publication-$Base.txt"
@"
# Produit par scripts\dev\preparer_publication_vitrine.ps1 le $(Get-Date -Format 'yyyy-MM-dd HH:mm') pour la base $Base.
# AUCUN SECRET ici. À recopier par le titulaire (profils de Visual Studio, ou réglages du service de dev ou de test).
# Mots de passe : TRACODEX_VITRINE_CLIENT_MDP (= mot de passe du central) et TRACODEX_VITRINE_CERTIFICAT_MDP, variables d'utilisateur.

[Site public (Pharma.Vitrine)]
Vitrine__Ouverte = true            (dev et test seulement ; l'interrupteur de l'éditeur décide encore de ce qui est montré)
Vitrine__Dossier = $(Join-Path $DossierSite 'donnees')
Vitrine__ClesPubliques__0__Cle = $clePublique
Vitrine__ClesPubliques__0__Role = principale
Vitrine__Ingestion__EmpreintesClients__0 = $empreinteClient
Vitrine__Ingestion__CertificatServeur = $pfxTls
Vitrine__Public__Port = 5096
Vitrine__Ingestion__Port = 5097
Journaux__Dossier = $(Join-Path $DossierSite 'journaux')

[Serveur central (Pharma.Cloud.Api)]
Vitrine__Publication__Adresse = $AdresseIngestion
Vitrine__Publication__CertificatClient = $pfxClient
Vitrine__Publication__EmpreinteServeur = $empreinteTls

[Ensuite, par le titulaire]
1. Recopier ces réglages, relancer le site puis le central.
2. Envoi : Pharma.Cloud.Api --vitrine-envoyer, puis --vitrine-etat.
3. Contrôle : scripts\dev\preparer_publication_vitrine.ps1 -Verifier (« fermee » tant que l'interrupteur est coupé).
4. Interrupteur de l'éditeur (cases R1, R4, R7 et code) : SEULEMENT sur décision du titulaire ; le refermer après l'essai.
"@ | Set-Content -Encoding utf8 $fichier
Write-Host "  $fichier"
Write-Host ""
Write-Host "Terminé. Rien n'a été écrit dans une configuration réelle ; l'interrupteur de l'éditeur n'a pas été touché." -ForegroundColor Green
