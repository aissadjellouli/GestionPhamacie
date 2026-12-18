<#
.SYNOPSIS
    Fabrique le paquet d'essai de Tracodex Officine, à copier sur le PC d'un pharmacien qui veut l'essayer.

.DESCRIPTION
    Le paquet contient :
      api\          le serveur (Pharma.Api), publié avec .NET inclus : rien à installer à part PostgreSQL ;
      poste\        le poste de travail (Pharma.Desktop), publié de même ;
      database\     les scripts de la base et les données de démonstration (fictives) ;
      scripts\      les scripts d'administration du 2e serveur (second-serveur\) et de la bascule sur le PC de secours ;
      installer.ps1 crée la base de démonstration et la configuration du serveur, propre à ce PC ;
      demarrer.cmd  lance le serveur puis le poste ;
      LISEZMOI.txt  le mode d'emploi.
    Aucune clé ni aucun mot de passe n'est mis dans le paquet : installer.ps1 les tire au sort sur le PC du pharmacien.
    Nos assemblys y sont obfusqués (scripts\mep\obfusquer_livraison.ps1, .NET Reactor en version complète) ; les fichiers de correspondance
    restent hors du paquet (« <Sortie>-correspondances »).
    Le paquet est fabriqué en local ; il n'est publié nulle part.

.EXAMPLE
    .\scripts\creer_paquet_essai.ps1
    Paquet dans ..\Tracodex-essai (à côté du dépôt).

.EXAMPLE
    .\scripts\creer_paquet_essai.ps1 -Sortie D:\Paquets\Tracodex-essai -Zip
    Paquet dans le dossier indiqué, plus une archive .zip à envoyer.
#>
param(
    [string]$Sortie = "",
    [switch]$Zip,
    [string]$Obfuscateur = "",          # dotNET_Reactor.Console.exe ; vide : cherché par scripts\mep\obfusquer_livraison.ps1
    [string]$Correspondances = "",      # archive des fichiers de correspondance ; vide : « <Sortie>-correspondances », hors du paquet
    [switch]$SansObfuscation,           # paquet en clair : essai interne seulement, jamais remis à un pharmacien
    [string]$ClePrivee = "",            # clé privée de LIVRAISON de l'éditeur (hors dépôt) : signe le manifeste du paquet (lot S2) ; voir creer_livraison.ps1
    [switch]$CleEssai,                  # la clé donnée est une clé de test : paquet marqué « essai », jamais remis
    [switch]$SansManifeste,             # paquet sans manifeste signé ni garde des scripts : essai interne seulement
    [string]$Certificat = "",           # empreinte du certificat de signature de code (lot S3) ; vide : non signé
    [switch]$CertificatEssai,           # signature Authenticode avec un certificat auto-signé de test
    [string]$Horodatage = ""
)

$ErrorActionPreference = "Stop"
$racine = Split-Path $PSScriptRoot -Parent

# Manifeste signé (lot S2) : le paquet remis à un pharmacien est protégé comme une livraison d'officine (voir scripts\mep\creer_livraison.ps1)
. (Join-Path $PSScriptRoot "mep\proteger_livraison.ps1")
$editeur = $null; $clePublique = ""
if ($SansManifeste) { Write-Warning "Paquet SANS manifeste signé ni garde des scripts (-SansManifeste) : essai interne seulement, ne pas le remettre à un pharmacien." }
else {
    if (-not $ClePrivee) { throw "Précisez -ClePrivee <cle privée de livraison de l'éditeur> (ou -SansManifeste pour un essai interne)." }
    $editeur = Initialize-OutilEditeur $racine
    $clePublique = Get-ClePubliqueLivraison $editeur $ClePrivee
    if ($CleEssai) { Write-Warning "Clé de TEST : le paquet est marqué « essai » et ne se remet pas." } else { Assert-ClePubliqueReelle $racine $clePublique }
}
if (-not $Sortie) { $Sortie = Join-Path (Split-Path $racine -Parent) "Tracodex-essai" }

# Lot P2 de la protection du code (2026-11-28) : le paquet remis à un pharmacien est obfusqué comme une livraison. L'outil est cherché avant
# toute publication ; sans lui (ou s'il n'est pas activé), le paquet est refusé.
$obfusquer = Join-Path $PSScriptRoot "mep\obfusquer_livraison.ps1"
if (-not $SansObfuscation) { $Obfuscateur = & $obfusquer -ChercherOutil -Obfuscateur $Obfuscateur }

# Le dossier de sortie n'est jamais dans le dépôt des sources, et un dossier existant n'est vidé que s'il est un paquet déjà fabriqué
. (Join-Path $PSScriptRoot "mep\garde_livraison.ps1")
$Sortie = Assert-DossierHorsDepot $Sortie $racine
Assert-DossierLivraison $Sortie

if (Test-Path $Sortie) {
    Write-Host "Le dossier $Sortie existe : il est vidé."
    Remove-Item $Sortie -Recurse -Force
}
New-Item -ItemType Directory -Force $Sortie | Out-Null

function Publier([string]$projet, [string]$dossier, [string[]]$proprietes = @()) {
    Write-Host "Publication de $projet..."
    # Autonome (runtime .NET inclus, rien à installer chez le pharmacien) ; le manifeste signé couvre aussi les fichiers du runtime
    & dotnet publish (Join-Path $racine "src\$projet\$projet.csproj") -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=false -p:DebugType=none -p:DebugSymbols=false @proprietes -o (Join-Path $Sortie $dossier) -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Échec de la publication de $projet" }
}
$proprietesApi = @()
if (-not $SansManifeste) {
    $proprietesApi += "-p:ControleLivraison=true"
    if ($CleEssai) { $proprietesApi += "-p:ClePubliqueEssai=$clePublique" }
}
Publier "Pharma.Api" "api" $proprietesApi
Publier "Pharma.Desktop" "poste"

# La configuration de développement (base pharmacie_dev, clé d'exemple) ne part pas dans le paquet :
# installer.ps1 écrit appsettings.Production.json sur le PC du pharmacien
Remove-Item (Join-Path $Sortie "api\appsettings.Development.json") -ErrorAction SilentlyContinue
# Contrôle : aucun mot de passe dans la configuration livrée (il est tiré au sort par installer.ps1)
$livree = Get-Content (Join-Path $Sortie "api\appsettings.json") -Raw
if ($livree -match "Password=[^;`"]+") { throw "Mot de passe présent dans api\appsettings.json : paquet refusé" }

if ($SansObfuscation) { Write-Warning "Paquet NON obfusqué (-SansObfuscation) : essai interne seulement, ne pas le remettre à un pharmacien." }
else { & $obfusquer -Dossier $Sortie -Obfuscateur $Obfuscateur -Correspondances $Correspondances }

# Base : scripts numérotés (structure et référentiel), puis données fictives de démonstration
$db = New-Item -ItemType Directory -Force (Join-Path $Sortie "database\data")
# Tous les scripts numérotés ; les scripts d'administrateur (<3 chiffres>b_*.sql, superutilisateur) restent hors paquet
# (« *b_*.sql » écartait aussi les scripts dont le nom contient « b_ », comme 215_qarib_…)
Copy-Item (Join-Path $racine "database\migration\officine\*.sql") (Join-Path $Sortie "database") -Exclude "???b_*.sql"
Copy-Item (Join-Path $racine "database\data\9*.sql") $db

Copy-Item (Join-Path $PSScriptRoot "paquet\*") $Sortie

# Scripts d'administration du 2e serveur et de la bascule (lancés par l'administrateur, voir docs/mise-en-production.md)
$adm = New-Item -ItemType Directory -Force (Join-Path $Sortie "scripts\second-serveur")
Copy-Item (Join-Path $PSScriptRoot "second-serveur\*.ps1") $adm
Copy-Item (Join-Path $PSScriptRoot "basculer-pc-secours.ps1") (Join-Path $Sortie "scripts")
Copy-Item (Join-Path $PSScriptRoot "garde_script.ps1") (Join-Path $Sortie "scripts")
Copy-Item (Join-Path $PSScriptRoot "verifier_livraison.ps1") (Join-Path $Sortie "scripts")

# Lot P1 de la protection du code (décision du titulaire du 2026-11-27) : la copie livrée est nettoyée (plus de .pdb ni de configuration
# de développement, scripts SQL sans commentaires) ; le dépôt garde tout
& (Join-Path $PSScriptRoot "mep\nettoyer_livraison.ps1") -Dossier $Sortie

if (-not $SansManifeste) {
    # Lot S2 : garde des scripts (installer.ps1 contrôle aussi le programme et la base avant d'installer), puis lot S3 (Authenticode), puis manifeste signé
    $garde = Join-Path $Sortie "scripts\garde_script.ps1"
    $cles = $clePublique
    if (-not $CleEssai) { $cles = (@([regex]::Matches((Get-Content -LiteralPath (Join-Path $racine "src\Pharma.Application\Livraison\ManifesteLivraison.cs") -Raw -Encoding UTF8), 'Base64 = "(?<c>[^"]+)";') | ForEach-Object { $_.Groups["c"].Value }) -join ";") }
    Add-GardeScripts $garde @(Get-ChildItem -LiteralPath $Sortie -Recurse -File -Filter "*.ps1" | ForEach-Object { $_.FullName }) $cles @{ "installer.ps1" = @("api", "database") }
    if ($Certificat -or $CertificatEssai) {
        $signer = @{ Dossier = $Sortie; Horodatage = $Horodatage }
        if ($CertificatEssai) { $signer.CertificatEssai = $true } else { $signer.Empreinte = $Certificat }
        & (Join-Path $PSScriptRoot "mep\signer_livraison.ps1") @signer
    }
    else { Write-Warning "Programmes et scripts NON signés en Authenticode (aucun certificat) : seul le manifeste signé les protège." }
    Write-ManifesteLivraison $editeur $ClePrivee $clePublique $Sortie ([bool]$CleEssai -or [bool]$CertificatEssai) $garde @("api", "poste", "database", "scripts")
}
Write-Host "Paquet prêt : $Sortie"

if ($Zip) {
    $archive = "$Sortie.zip"
    if (Test-Path $archive) { Remove-Item $archive -Force }
    Compress-Archive -Path (Join-Path $Sortie "*") -DestinationPath $archive
    Write-Host "Archive : $archive"
}
