<#
.SYNOPSIS
    Écrit le « dossier technique » d'une version livrée (documentation des traitements fiscaux), rangé HORS de la livraison et gardé 6 ans par l'éditeur.

.DESCRIPTION
    Appelé par creer_livraison.ps1 à la fin de chaque fabrication réussie (conformité fiscale : articles 51 sexies et 64 du code des procédures fiscales,
    docs\conformite-fiscale.md § 6.1 et F4). Reste sur le PC des sources de l'éditeur, n'est jamais livré aux officines. Il écrit, dans
    <Destination>\<version>_script-<dernier script>_<date UTC> :
      - LISEZMOI-dossier-technique.md : version, date, commit des sources, contenu, durée de conservation ;
      - conformite-fiscale.md          : description des traitements fiscaux ;
      - regles-metier-extraits.md      : extraits de docs\regles-metier.md (caisse et ventes, journal et audit, intégrité des journaux, journal fiscal
                                         des ventes, sauvegardes et restauration) ;
      - base-de-donnees.md             : schéma de la base ;
      - scripts-sql-sha256.txt         : scripts SQL de la livraison, avec leur empreinte SHA-256 (ceux qui partent en officine, après nettoyage) ;
      - manifeste-livraison.json / .sig : manifeste signé de la livraison (empreinte de chaque fichier livré), s'il existe ;
      - empreintes-dossier-technique.txt : empreinte SHA-256 de chacun des fichiers ci-dessus.
    JAMAIS EFFACÉ NI ÉCRASÉ : chaque version a son dossier daté ; si le dossier existe déjà, le script s'arrête. Les fichiers sont en lecture seule.
    Le dossier de destination est refusé s'il est dans le dépôt des sources ou dans la livraison. Conserver ce dossier 6 ans après l'année de la version
    (sauvegarde hors du PC), avec le code source de la version (étiquette git).

.PARAMETER Livraison
    Dossier de la livraison terminée (contient Api\ et scripts\).

.PARAMETER Destination
    Dossier de l'éditeur où se rangent les dossiers techniques de toutes les versions (hors du dépôt et hors de la livraison).

.PARAMETER Racine
    Dossier du dépôt des sources (défaut : celui de ce script).

.PARAMETER Essai
    Livraison d'essai (clé de test, sans manifeste, non obfusquée) : le dossier porte le suffixe « -essai ». Il est gardé quand même (jamais effacé).

.EXAMPLE
    .\scripts\mep\dossier_technique_livraison.ps1 -Livraison D:\Livraison -Destination E:\Editeur\dossiers-techniques
#>
param(
    [Parameter(Mandatory)][string]$Livraison,
    [Parameter(Mandatory)][string]$Destination,
    [string]$Racine = "",
    [switch]$Essai
)

$ErrorActionPreference = "Stop"
if (-not $Racine) { $Racine = Split-Path (Split-Path $PSScriptRoot -Parent) -Parent }
. (Join-Path $PSScriptRoot "garde_livraison.ps1")

$livraison = Get-CheminPlein $Livraison
if (-not (Test-Path -LiteralPath (Join-Path $livraison "Api") -PathType Container)) { throw "Livraison introuvable ou incomplète ($livraison : dossier Api absent)." }
$destination = Assert-DossierHorsDepot $Destination $Racine
if ($destination -ieq $livraison -or $destination.StartsWith($livraison + '\', [StringComparison]::OrdinalIgnoreCase) -or $livraison.StartsWith($destination + '\', [StringComparison]::OrdinalIgnoreCase)) {
    throw "Le dossier technique ($destination) ne doit pas être dans la livraison ($livraison) ni la contenir : il est rangé hors du paquet livré."
}

$utf8 = New-Object System.Text.UTF8Encoding($false)
function Get-Sha256([string]$Fichier) {
    $sha = [System.Security.Cryptography.SHA256]::Create()
    $flux = [System.IO.File]::OpenRead($Fichier)
    try { return ([System.BitConverter]::ToString($sha.ComputeHash($flux)) -replace '-', '').ToLowerInvariant() }
    finally { $flux.Dispose(); $sha.Dispose() }
}

# Extrait d'un document : les sections de niveau 2 (« ## Titre ») demandées, intégralement ; une section absente arrête la fabrication
function Get-Sections([string]$Fichier, [string[]]$Titres) {
    $lignes = [System.IO.File]::ReadAllLines($Fichier, $utf8)
    $sortie = New-Object System.Collections.Generic.List[string]
    foreach ($titre in $Titres) {
        $debut = -1
        for ($i = 0; $i -lt $lignes.Count; $i++) { if ($lignes[$i].TrimEnd() -ceq "## $titre") { $debut = $i; break } }
        if ($debut -lt 0) { throw "Section « $titre » introuvable dans $Fichier : mettre à jour la liste de dossier_technique_livraison.ps1 ou le document." }
        $fin = $lignes.Count
        for ($i = $debut + 1; $i -lt $lignes.Count; $i++) { if ($lignes[$i].StartsWith("## ")) { $fin = $i; break } }
        for ($i = $debut; $i -lt $fin; $i++) { $sortie.Add($lignes[$i]) }
        $sortie.Add("")
    }
    return $sortie.ToArray()
}

# Version : <Version> de Directory.Build.props ; dernier script SQL numéroté de la livraison
$props = Get-Content -LiteralPath (Join-Path $Racine "Directory.Build.props") -Raw -Encoding UTF8
$version = [regex]::Match($props, '<Version>(?<v>[^<]+)</Version>').Groups["v"].Value.Trim()
if (-not $version) { throw "Version introuvable dans Directory.Build.props." }
$sqlLivres = @(Get-ChildItem -LiteralPath (Join-Path $livraison "Api\database") -Recurse -File -Filter "*.sql" -ErrorAction SilentlyContinue | Sort-Object FullName)
if ($sqlLivres.Count -eq 0) { throw "Aucun script SQL dans la livraison ($livraison\Api\database) : dossier technique refusé." }
$numerotes = @($sqlLivres | Where-Object { $_.Name -match '^\d{3}_' } | Sort-Object Name)
$dernier = $numerotes[-1].Name -replace '^(\d{3})_.*$', '$1'

$maintenant = [DateTime]::UtcNow
$nom = "{0}_script-{1}_{2}{3}" -f $version, $dernier, $maintenant.ToString("yyyyMMdd-HHmmss"), $(if ($Essai) { "-essai" } else { "" })
$dossier = Join-Path $destination $nom
if (Test-Path -LiteralPath $dossier) { throw "Le dossier technique $dossier existe déjà : il n'est jamais écrasé ni effacé. Relancer dans une seconde." }
New-Item -ItemType Directory -Force $dossier | Out-Null

# Commit des sources (constaté par git s'il est disponible)
$commit = "non disponible (git absent ou dépôt sans historique)"; $modifie = "inconnu"
try {
    $h = (& git -C $Racine rev-parse HEAD 2>$null)
    if ($LASTEXITCODE -eq 0 -and $h) {
        $commit = ([string]$h).Trim()
        $etat = @(& git -C $Racine status --porcelain 2>$null)
        $modifie = if ($etat.Count -gt 0) { "OUI ($($etat.Count) fichier(s) modifié(s) ou non suivi(s) : la version livrée n'est pas exactement ce commit)" } else { "non" }
    }
}
catch { }

$docs = Join-Path $Racine "docs"
Copy-Item -LiteralPath (Join-Path $docs "conformite-fiscale.md") -Destination (Join-Path $dossier "conformite-fiscale.md")
Copy-Item -LiteralPath (Join-Path $docs "base-de-donnees.md") -Destination (Join-Path $dossier "base-de-donnees.md")

$titres = @("Caisse et ventes", "Journal et audit", "Intégrité des journaux", "Journal fiscal des ventes", "Sauvegardes et restauration")
$extraits = @("# Règles métier : extraits des domaines fiscaux, caisse et journaux", "", "Extrait de docs\regles-metier.md à la date de la livraison (version $version).", "") + (Get-Sections (Join-Path $docs "regles-metier.md") $titres)
[System.IO.File]::WriteAllLines((Join-Path $dossier "regles-metier-extraits.md"), $extraits, $utf8)

$lignesSql = foreach ($f in $sqlLivres) { "{0}  {1}" -f (Get-Sha256 $f.FullName), $f.FullName.Substring($livraison.Length + 1) }
[System.IO.File]::WriteAllLines((Join-Path $dossier "scripts-sql-sha256.txt"), @($lignesSql), $utf8)

$manifeste = "absent (livraison fabriquée sans manifeste signé : essai interne)"
foreach ($m in @("manifeste-livraison.json", "manifeste-livraison.sig")) {
    $source = Join-Path $livraison $m
    if (Test-Path -LiteralPath $source -PathType Leaf) { Copy-Item -LiteralPath $source -Destination (Join-Path $dossier $m); $manifeste = "manifeste-livraison.json et manifeste-livraison.sig (signés par la clé de livraison de l'éditeur)" }
}

$lisezmoi = @(
    "# Dossier technique de la version $version (dernier script SQL : $dernier)", "",
    "- Date de fabrication (UTC) : $($maintenant.ToString("yyyy-MM-dd HH:mm:ss"))" + $(if ($Essai) { "  **LIVRAISON D'ESSAI : ne s'est pas livrée en officine**" } else { "" }),
    "- Commit des sources : $commit", "- Sources modifiées depuis ce commit : $modifie",
    "- Scripts SQL livrés : $($sqlLivres.Count) (liste avec empreintes SHA-256 : scripts-sql-sha256.txt)",
    "- Manifeste de la livraison : $manifeste", "",
    "## Contenu", "",
    "| Fichier | Contenu |", "|---|---|",
    "| conformite-fiscale.md | description des traitements fiscaux : inaltérabilité, sécurisation, conservation, archivage |",
    "| regles-metier-extraits.md | règles de la caisse et des ventes, du journal et de l'audit, de l'intégrité des journaux, du journal fiscal, des sauvegardes |",
    "| base-de-donnees.md | schéma de la base et liste des scripts |",
    "| scripts-sql-sha256.txt | scripts SQL livrés et leur empreinte SHA-256 |",
    "| manifeste-livraison.json, .sig | empreinte de chaque fichier livré, signée |",
    "| empreintes-dossier-technique.txt | empreinte SHA-256 de chaque fichier de ce dossier |", "",
    "## Conservation", "",
    "À conserver jusqu'à l'expiration de la sixième année suivant celle de la version (article 64 du code des procédures fiscales), avec le code source de la version",
    "(étiquette git). Ce dossier n'est jamais effacé ni écrasé par les scripts de fabrication ; le sauvegarder hors du PC des sources.")
[System.IO.File]::WriteAllLines((Join-Path $dossier "LISEZMOI-dossier-technique.md"), $lisezmoi, $utf8)

# Empreinte de chaque fichier du dossier (écrite en dernier), puis lecture seule
$empreintes = foreach ($f in @(Get-ChildItem -LiteralPath $dossier -File | Sort-Object Name)) { "{0}  {1}" -f (Get-Sha256 $f.FullName), $f.Name }
[System.IO.File]::WriteAllLines((Join-Path $dossier "empreintes-dossier-technique.txt"), @($empreintes), $utf8)
foreach ($f in Get-ChildItem -LiteralPath $dossier -File) { $f.IsReadOnly = $true }

Write-Host "Dossier technique de la version $version : $dossier" -ForegroundColor Green
Write-Output $dossier
