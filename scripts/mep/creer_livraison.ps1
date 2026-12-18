<#
.SYNOPSIS
    Prépare le dossier de livraison d'une officine : publie l'API et le poste, puis nettoie la copie livrée.

.DESCRIPTION
    Remplace les deux commandes « dotnet publish » du manuel de MEP (A18, et la publication du poste), avec le nettoyage du lot P1 de la
    protection du code (décision du titulaire du 2026-11-27 : « nettoyer à la livraison, pas dans git ») :
      - <Sortie>\Api   : Pharma.Api publié (Release, win-x64, autonome), scripts SQL dans database\ et database\init\officine\ ;
      - <Sortie>\Poste : Pharma.Desktop publié (Release, win-x64, autonome) ;
      - <Sortie>\scripts : les seuls scripts utiles en officine (lot P1 bis : installation et mise à jour de la base, certificat HTTPS,
        sauvegarde, restauration, PC de secours, 2e serveur), à copier sur le PC serveur à la place du dossier scripts\ du dépôt ;
      - publication sans symboles de débogage, puis scripts\mep\nettoyer_livraison.ps1 (plus de .pdb ni de configuration de
        développement, scripts SQL et PowerShell sans commentaires, contrôles) ;
      - contrôle qu'aucun mot de passe n'est écrit dans Api\appsettings.json ;
      - refus de fabriquer sans la clé publique de l'éditeur pour les codes d'offre (CleEditeur) : sans elle, aucun code d'activation ne serait
        exigé (décision du titulaire du 2026-12-12 : code obligatoire, même pour l'offre de base) ;
      - dossier technique de la version rangé hors de la livraison (-DossierTechnique, jamais effacé : conformité fiscale, 6 ans) ;
      - obfuscation de nos assemblys (lot P2 de la protection du code) par .NET Reactor en version complète (option -licensed : aucun
        fichier de la version d'essai ne peut partir), fichiers de correspondance rangés HORS de la livraison.
    À lancer sur le PC des sources (SDK .NET 10, .NET Reactor installé et activé), depuis le dossier du dépôt. Le dépôt n'est jamais modifié.
    Voir docs\manuel-mep.md (A18) et docs\protection-du-code.md (§ 9).

.PARAMETER Sortie
    Dossier de livraison à créer (ex. D:\Livraison). Refusé s'il existe et n'est pas vide, sauf avec -Remplacer.

.PARAMETER Remplacer
    Vide le dossier de livraison s'il existe déjà.

.PARAMETER Obfuscateur
    Chemin de dotNET_Reactor.Console.exe. Vide : cherché dans %LOCALAPPDATA%\Programs\dotNET_Reactor puis dans Program Files.

.PARAMETER Correspondances
    Dossier d'archive des fichiers de correspondance (.nrmap : nom brouillé vers nom réel, pour décoder une trace d'erreur). Vide : dossier
    « <Sortie>-correspondances » à côté de la livraison. Un sous-dossier daté est créé à chaque fabrication. Ces fichiers contiennent tous
    les noms réels : à archiver avec la version livrée, jamais en officine.

.PARAMETER SansObfuscation
    Fabrique une livraison NON obfusquée (essai interne, comparaison avec une livraison obfusquée). Ne se livre pas en officine.

.PARAMETER ClePrivee
    Chemin de la clé privée de LIVRAISON de l'éditeur (cle-editeur.pem de la paire dédiée aux livraisons, hors dépôt). Son mot de passe est
    demandé (ou variable PHARMA_EDITEUR_MDP). Elle signe le manifeste de livraison (lot S2) ; obligatoire, sauf -SansManifeste. Le chemin et le
    mot de passe ne sont écrits nulle part. Sa clé publique doit être celle écrite dans le programme (CleLivraison).

.PARAMETER CleEssai
    La clé donnée est une clé de TEST (jamais celle de l'éditeur) : la livraison fabriquée la reconnaît pour un essai, est marquée « essai » et ne se livre pas.

.PARAMETER SansManifeste
    Fabrique une livraison SANS manifeste signé ni garde des scripts (essai interne) : l'API démarre sans contrôle. Ne se livre pas en officine.

.PARAMETER DossierTechnique
    Dossier de l'éditeur où se range le dossier technique de chaque version (conformité fiscale, docs\conformite-fiscale.md § 6.1 et F4) : description des
    traitements fiscaux, extraits des règles métier, schéma de la base, scripts SQL livrés avec leur SHA-256, manifeste. Un sous-dossier par version, hors de
    la livraison, JAMAIS effacé ni écrasé par ce script ; à garder 6 ans après l'année de la version. Vide : dossier « <Sortie>-dossier-technique » à côté de
    la livraison (à déplacer dans l'archivage de l'éditeur). Produit par dossier_technique_livraison.ps1 une fois la livraison terminée.

.PARAMETER Certificat
    Empreinte du certificat de signature de code (lot S3) : signe en Authenticode les programmes et les scripts avant le manifeste. Vide : non signé
    (certificat de l'éditeur pas encore acheté).

.PARAMETER CertificatEssai
    Signe en Authenticode avec un certificat auto-signé de test (supprimé aussitôt) : essai de la chaîne, la livraison ne se livre pas.

.PARAMETER Horodatage
    Serveur d'horodatage pour -Certificat.

.EXAMPLE
    .\scripts\mep\creer_livraison.ps1 -Sortie D:\Livraison -ClePrivee E:\cles\livraison\cle-editeur.pem
#>
param(
    [Parameter(Mandatory)][string]$Sortie,
    [switch]$Remplacer,
    [string]$Obfuscateur = "",
    [string]$Correspondances = "",
    [string]$DossierTechnique = "",
    [switch]$SansObfuscation,
    [string]$ClePrivee = "",
    [switch]$CleEssai,
    [switch]$SansManifeste,
    [string]$Certificat = "",
    [switch]$CertificatEssai,
    [string]$Horodatage = ""
)

$ErrorActionPreference = "Stop"
$racine = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent

# Manifeste signé (lot S2) : la clé de livraison est contrôlée avant toute publication (pas de livraison fabriquée à moitié)
. (Join-Path $PSScriptRoot "proteger_livraison.ps1")
# Code d'activation obligatoire (2026-12-12) : la clé publique de l'éditeur pour les codes d'offre doit être compilée, sans exception
Assert-CleEditeurOffre $racine
$editeur = $null; $clePublique = ""
if ($SansManifeste) {
    Write-Warning "Livraison SANS manifeste signé ni garde des scripts (-SansManifeste) : essai interne seulement, ne pas la livrer en officine."
}
else {
    if (-not $ClePrivee) { throw "Précisez -ClePrivee <cle privée de livraison de l'éditeur> (ou -SansManifeste pour un essai interne)." }
    $editeur = Initialize-OutilEditeur $racine
    $clePublique = Get-ClePubliqueLivraison $editeur $ClePrivee
    if ($CleEssai) { Write-Warning "Clé de TEST : la livraison est marquée « essai » et ne se livre pas." } else { Assert-ClePubliqueReelle $racine $clePublique }
}

# L'outil d'obfuscation est cherché avant toute publication : pas de livraison fabriquée à moitié
if (-not $SansObfuscation) { $Obfuscateur = & (Join-Path $PSScriptRoot "obfusquer_livraison.ps1") -ChercherOutil -Obfuscateur $Obfuscateur }

# Le dossier de sortie n'est jamais dans le dépôt des sources, et un dossier existant n'est vidé que s'il est une livraison déjà fabriquée
. (Join-Path $PSScriptRoot "garde_livraison.ps1")
$Sortie = Assert-DossierHorsDepot $Sortie $racine

if (Test-Path -LiteralPath $Sortie) {
    if (@(Get-ChildItem -LiteralPath $Sortie -Force).Count -gt 0) {
        if (-not $Remplacer) { throw "Le dossier $Sortie existe et n'est pas vide : choisissez un autre dossier ou ajoutez -Remplacer." }
        Assert-DossierLivraison $Sortie
    }
}
# Fabrication dans un dossier provisoire, à côté : la livraison précédente n'est remplacée qu'une fois la nouvelle entièrement fabriquée
# et contrôlée (correction du 2026-11-28 : elle était supprimée avant toute vérification, et une livraison refusée restait à sa place).
$Finale = $Sortie
$Sortie = "$Finale.en-cours"
if (-not $Correspondances) { $Correspondances = "$Finale-correspondances" }
if (-not $DossierTechnique) { $DossierTechnique = "$Finale-dossier-technique" }
if (Test-Path -LiteralPath $Sortie) { Remove-Item -LiteralPath $Sortie -Recurse -Force }
New-Item -ItemType Directory -Force $Sortie | Out-Null
try {

function Publier([string]$Projet, [string]$Dossier, [string[]]$Propietes = @()) {
    Write-Host "== Publication de $Projet vers $Dossier" -ForegroundColor Cyan
    # Autonome (runtime .NET inclus, rien à installer chez le client) ; le manifeste signé couvre aussi les fichiers du runtime
    & dotnet publish (Join-Path $racine "src\$Projet\$Projet.csproj") -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=false -p:DebugType=none -p:DebugSymbols=false @Propietes -o (Join-Path $Sortie $Dossier) -nologo -v q
    if ($LASTEXITCODE -ne 0) { throw "Échec de la publication de $Projet" }
}
# L'API livrée refuse de démarrer si un fichier livré ne correspond plus au manifeste (métadonnée posée à la publication, aucun réglage local)
$proprietesApi = @()
if (-not $SansManifeste) {
    $proprietesApi += "-p:ControleLivraison=true"
    if ($CleEssai) { $proprietesApi += "-p:ClePubliqueEssai=$clePublique" }
}
Publier "Pharma.Api" "Api" $proprietesApi
Publier "Pharma.Desktop" "Poste"

# Aucun mot de passe dans la configuration livrée (il est saisi sur le PC serveur, voir le manuel de MEP)
$livree = Get-Content -LiteralPath (Join-Path $Sortie "Api\appsettings.json") -Raw -Encoding UTF8
if ($livree -match "Password=[^;`"]+") { throw "Mot de passe présent dans Api\appsettings.json : livraison refusée." }

# Obfuscation de nos assemblys (lot P2) : scripts\mep\obfusquer_livraison.ps1 (liste des assemblys, réglage, contrôles, correspondances hors livraison)
if ($SansObfuscation) {
    Write-Warning "Livraison NON obfusquée (-SansObfuscation) : essai interne seulement, ne pas la livrer en officine."
}
else {
    & (Join-Path $PSScriptRoot "obfusquer_livraison.ps1") -Dossier $Sortie -Obfuscateur $Obfuscateur -Correspondances $Correspondances
}

# Scripts livrés en officine (lot P1 bis) : liste fermée, rien d'autre du dossier scripts\ du dépôt ne part (ni dev\, ni paquet\, ni les
# scripts du PC des sources, ni ceux du serveur central). Un nouveau script se classe ici ou dans ScriptsLivraisonTests (« non livrés »).
$scriptsLivres = @(
    "certificat_https.ps1"
    "garde_script.ps1"
    "verifier_livraison.ps1"
    "sauvegarde_pharmacie.ps1"
    "restaurer_pharmacie.ps1"
    "basculer-pc-secours.ps1"
    "mep\creer_base_officine.ps1"
    "mep\creer_dossier_journaux.ps1"
    "mep\migrer-secrets-serveur.ps1"
    "mep\passer-api-compte-service.ps1"
    "mep\ouvrir-intervention.ps1"
    "mep\fermer-intervention.ps1"
    "mep\verifier-administrateurs.ps1"
    "mep\mettre_a_jour_base_officine.ps1"
    "second-serveur\autoriser-lecture-copie-ged.ps1"
    "second-serveur\basculer-second-serveur.ps1"
    "second-serveur\copier-ged.ps1"
    "second-serveur\initialiser-second-serveur.ps1"
    "second-serveur\ouvrir-port-base.ps1"
    "second-serveur\partager-ged.ps1"
    "second-serveur\preparer-principal.ps1"
    "second-serveur\remettre-en-second.ps1"
    "second-serveur\verifier-second-serveur.ps1"
)
Write-Host "== Scripts d'officine vers scripts ($($scriptsLivres.Count))" -ForegroundColor Cyan
$sortieScripts = Join-Path $Sortie "scripts"
# Les deux scripts de l'init officine vivent dans le dépôt avec leur init (database\init\officine) ; la livraison les range, comme avant, dans scripts\mep.
$sourcesParticulieres = @{ "mep\creer_base_officine.ps1" = "database\init\officine\00_creer_base_officine.ps1"; "mep\mettre_a_jour_base_officine.ps1" = "database\init\officine\mettre_a_jour_base_officine.ps1" }
foreach ($s in $scriptsLivres) {
    $cible = Join-Path $sortieScripts $s
    New-Item -ItemType Directory -Force (Split-Path $cible -Parent) | Out-Null
    if ($sourcesParticulieres.ContainsKey($s)) {
        # Chemin de garde_script.ps1 relatif au dépôt remplacé par celui de la livraison (scripts\mep vers scripts)
        $lu = [System.IO.File]::ReadAllText((Join-Path $racine $sourcesParticulieres[$s]), (New-Object System.Text.UTF8Encoding($true)))
        $depot = "'..\..\..\scripts\garde_script.ps1'"; $livre = "'..\garde_script.ps1'"
        if (-not $lu.Contains($depot)) { throw "Chemin de garde_script.ps1 introuvable dans $($sourcesParticulieres[$s])." }
        [System.IO.File]::WriteAllText($cible, $lu.Replace($depot, $livre), (New-Object System.Text.UTF8Encoding($true)))
    }
    else { Copy-Item -LiteralPath (Join-Path $racine "scripts\$s") -Destination $cible }
}

& (Join-Path $PSScriptRoot "nettoyer_livraison.ps1") -Dossier $Sortie

$racineScripts = (Get-Item -LiteralPath $sortieScripts).FullName.TrimEnd('\')
$presents = @(Get-ChildItem -LiteralPath $sortieScripts -Recurse -File | ForEach-Object { $_.FullName.Substring($racineScripts.Length + 1) })
$enTrop = @($presents | Where-Object { $scriptsLivres -notcontains $_ })
if ($enTrop.Count -gt 0 -or $presents.Count -ne $scriptsLivres.Count) { throw "Le dossier scripts de la livraison ne correspond pas à la liste des scripts livrés ($($enTrop -join ', ')) : livraison refusée." }

if (-not $SansManifeste) {
    # Garde des scripts : la clé publique de livraison est écrite dans garde_script.ps1 et chaque script se contrôle avant de s'exécuter
    Write-Host "== Garde des scripts et manifeste signé" -ForegroundColor Cyan
    $cles = $clePublique
    if (-not $CleEssai) { $cles = (@([regex]::Matches((Get-Content -LiteralPath (Join-Path $racine "src\Pharma.Application\Livraison\ManifesteLivraison.cs") -Raw -Encoding UTF8), 'Base64 = "(?<c>[^"]+)";') | ForEach-Object { $_.Groups["c"].Value }) -join ";") }
    Add-GardeScripts (Join-Path $sortieScripts "garde_script.ps1") @(Get-ChildItem -LiteralPath $sortieScripts -Recurse -File -Filter "*.ps1" | ForEach-Object { $_.FullName }) $cles `
        @{ "creer_base_officine.ps1" = @("Api"); "mettre_a_jour_base_officine.ps1" = @("Api") }
    # Signature Authenticode (lot S3) : après le nettoyage et la garde, avant le manifeste (qui scelle les octets finaux)
    if ($Certificat -or $CertificatEssai) {
        $signer = @{ Dossier = $Sortie; Horodatage = $Horodatage }
        if ($CertificatEssai) { $signer.CertificatEssai = $true } else { $signer.Empreinte = $Certificat }
        & (Join-Path $PSScriptRoot "signer_livraison.ps1") @signer
    }
    else { Write-Warning "Programmes et scripts NON signés en Authenticode (aucun certificat : lot S3, décision du titulaire ouverte) : seul le manifeste signé les protège." }
    Write-ManifesteLivraison $editeur $ClePrivee $clePublique $Sortie ([bool]$CleEssai -or [bool]$CertificatEssai) (Join-Path $sortieScripts "garde_script.ps1") @("Api", "Poste", "scripts")
}

$dernier = @(Get-ChildItem -LiteralPath (Join-Path $Sortie "Api\database") -File -Filter "*.sql" | Where-Object { $_.Name -match '^\d{3}_' } |
    Sort-Object Name)[-1].Name
}
catch {
    Clear-MotDePasseCle
    Remove-Item -LiteralPath $Sortie -Recurse -Force -ErrorAction SilentlyContinue
    Write-Warning "Fabrication interrompue : rien n'a été livré, le dossier $Finale n'a pas été touché."
    throw
}
if (Test-Path -LiteralPath $Finale) { Remove-Item -LiteralPath $Finale -Recurse -Force }
Move-Item -LiteralPath $Sortie -Destination $Finale
# Dossier technique de la version (fiscalité, F4) : hors de la livraison, jamais effacé ; la livraison reste en place si sa fabrication échoue
Write-Host "== Dossier technique de la version" -ForegroundColor Cyan
$essaiLivraison = [bool]$SansManifeste -or [bool]$CleEssai -or [bool]$CertificatEssai -or [bool]$SansObfuscation
$paramsTechnique = @{ Livraison = $Finale; Destination = $DossierTechnique; Racine = $racine }
if ($essaiLivraison) { $paramsTechnique.Essai = $true }
$dossierTechniqueEcrit = & (Join-Path $PSScriptRoot "dossier_technique_livraison.ps1") @paramsTechnique
Write-Host ""
Write-Host "Livraison prête dans $Finale (dernier script : $dernier)." -ForegroundColor Green
Write-Host "Dossier technique (à garder 6 ans, jamais livré) : $($dossierTechniqueEcrit | Select-Object -Last 1)" -ForegroundColor Green
