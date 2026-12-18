<#
.SYNOPSIS
    Fonctions de fabrication du manifeste de livraison signé et de la garde des scripts (lot S2 de la protection du code, 2026-11-29).

.DESCRIPTION
    À charger par « . proteger_livraison.ps1 » (ce script ne fait rien seul), depuis creer_livraison.ps1 et creer_paquet_essai.ps1. Il reste
    sur le PC des sources, il n'est pas livré. La clé privée de l'éditeur vient d'un chemin donné en paramètre : elle n'est jamais dans le dépôt,
    son chemin et son mot de passe ne sont jamais écrits dans un journal ni dans la livraison.
      Initialize-OutilEditeur     compile Pharma.Editeur dans un dossier provisoire et rend le chemin de sa .dll.
      Get-ClePubliqueLivraison    clé publique (base64) d'une clé privée de livraison.
      Assert-ClePubliqueReelle    refuse une clé qui n'est pas celle écrite dans le programme (CleLivraison), sauf clé d'essai.
      Assert-CleEditeurOffre      refuse toute fabrication sans clé publique de l'éditeur compilée pour les codes d'offre (CleEditeur).
      Add-GardeScripts            écrit la clé publique dans garde_script.ps1 et ajoute à chaque script livré la ligne qui le contrôle.
      Write-ManifesteLivraison    écrit et signe le manifeste, puis le relit avec deux implémentations (C# et PowerShell).
#>

# Mot de passe demandé UNE fois par fabrication (2026-12-18 : il l'était à chaque usage de la clé, trois fois), gardé en mémoire chiffrée
# (SecureString) le temps de la fabrication ; il n'est mis dans PHARMA_EDITEUR_MDP que pendant chaque appel de l'outil, puis retiré.
$script:MotDePasseCle = $null

function Get-MotDePasseCle {
    if ($env:PHARMA_EDITEUR_MDP) { return $false }      # donné par l'appelant : laissé tel quel
    if (-not $script:MotDePasseCle) { $script:MotDePasseCle = Read-Host "Mot de passe de la clé de livraison" -AsSecureString }
    $bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($script:MotDePasseCle)
    try { $env:PHARMA_EDITEUR_MDP = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr) }
    finally { [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr) }
    return $true
}

# Oublie le mot de passe (fin de la signature, ou échec) : il n'est plus redemandé que pour une nouvelle fabrication.
function Clear-MotDePasseCle {
    if ($script:MotDePasseCle) { $script:MotDePasseCle.Dispose(); $script:MotDePasseCle = $null }
}

function Initialize-OutilEditeur([string]$Racine) {
    $dossier = Join-Path ([System.IO.Path]::GetTempPath()) ("pharma_editeur_" + [guid]::NewGuid().ToString("N"))
    $projet = Join-Path $Racine "src\Pharma.Editeur\Pharma.Editeur.csproj"
    & dotnet build $projet -c Release -o $dossier -nologo -v q | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation de Pharma.Editeur." }
    # Nom du programme lu dans le projet (AssemblyName, « Tracodex.Editeur » depuis le renommage), jamais supposé
    $nom = ([xml](Get-Content -LiteralPath $projet -Raw)).Project.PropertyGroup.AssemblyName | Where-Object { $_ } | Select-Object -First 1
    if (-not $nom) { $nom = "Pharma.Editeur" }
    $dll = Join-Path $dossier "$nom.dll"
    if (-not (Test-Path -LiteralPath $dll -PathType Leaf)) { throw "Outil de l'éditeur compilé introuvable ($nom.dll)." }
    return $dll
}

function Invoke-Editeur([string]$Editeur, [string[]]$Arguments, [switch]$SansCle) {
    # verifier-livraison n'utilise que la clé publique : aucun mot de passe
    $pose = if ($SansCle) { $false } else { Get-MotDePasseCle }
    try {
        $sortie = & dotnet $Editeur @Arguments 2>&1
        $code = $LASTEXITCODE
    }
    finally { if ($pose) { Remove-Item Env:\PHARMA_EDITEUR_MDP -ErrorAction SilentlyContinue } }
    if ($code -ne 0) { throw "Pharma.Editeur $($Arguments[0]) : $(($sortie | Out-String).Trim())" }
    return @($sortie | ForEach-Object { [string]$_ })
}

function Get-ClePubliqueLivraison([string]$Editeur, [string]$ClePrivee) {
    if (-not (Test-Path -LiteralPath $ClePrivee -PathType Leaf)) { throw "Clé privée de livraison introuvable (chemin donné en paramètre)." }
    $lignes = Invoke-Editeur $Editeur @("cle-publique", "--cle", $ClePrivee)
    $cle = $lignes | Where-Object { $_ -match '^[A-Za-z0-9+/]{100,}={0,2}$' } | Select-Object -Last 1
    if (-not $cle) { throw "Clé publique illisible : la clé privée ou son mot de passe est faux." }
    return $cle
}

# La clé publique doit être celle écrite dans le programme (Pharma.Application\Livraison\ManifesteLivraison.cs) : sinon l'API refuserait
# de démarrer chez le client. Constante vide : le titulaire n'a pas encore généré sa paire (Pharma.Editeur generer-cle).
function Assert-ClePubliqueReelle([string]$Racine, [string]$ClePublique) {
    $source = Get-Content -LiteralPath (Join-Path $Racine "src\Pharma.Application\Livraison\ManifesteLivraison.cs") -Raw -Encoding UTF8
    $ecrites = @([regex]::Matches($source, 'public const string (Principale|Secours)Base64 = "(?<c>[^"]*)";') | ForEach-Object { $_.Groups["c"].Value } | Where-Object { $_ })
    if ($ecrites.Count -eq 0) {
        throw "Aucune clé publique de livraison dans le programme (CleLivraison) : générez la paire avec « Pharma.Editeur generer-cle --dossier <dossier hors dépôt> », écrivez la clé publique dans CleLivraison, recompilez. Pour un essai : option d'essai avec une clé de test."
    }
    if ($ecrites -notcontains $ClePublique) { throw "La clé privée donnée ne correspond à aucune clé publique de CleLivraison : livraison refusée." }
}

# Code d'activation obligatoire (décision du titulaire du 2026-12-12) : sans clé de l'éditeur dans le programme (CleEditeur), l'API livrée
# n'exigerait aucun code (contrôle inactif, prévu pour le développement seulement). Aucune livraison, même d'essai, ne se fabrique sans elle.
function Assert-CleEditeurOffre([string]$Racine) {
    $source = Get-Content -LiteralPath (Join-Path $Racine "src\Pharma.Application\Offre\ActivationOffre.cs") -Raw -Encoding UTF8
    $classe = [regex]::Match($source, 'public static class CleEditeur\s*\{(?<corps>[\s\S]*?)\n\}')
    if (-not $classe.Success) { throw "Classe CleEditeur introuvable dans src\Pharma.Application\Offre\ActivationOffre.cs : livraison refusée." }
    $ecrites = @([regex]::Matches($classe.Groups["corps"].Value, 'public const string (Principale|Secours)Base64 = "(?<c>[^"]*)";') | ForEach-Object { $_.Groups["c"].Value } | Where-Object { $_ })
    if ($ecrites.Count -eq 0) {
        throw "Aucune clé publique de l'éditeur pour les codes d'offre dans le programme (CleEditeur.PrincipaleBase64 et SecoursBase64 vides) : la livraison n'exigerait aucun code d'activation. Générez la clé (Pharma.Editeur generer-cle, docs\procedure-cle-editeur.md), écrivez sa clé publique dans CleEditeur, recompilez. Aucune clé d'essai dans les sources."
    }
}

function Read-ScriptLivre([string]$Chemin) {
    $octets = [System.IO.File]::ReadAllBytes($Chemin)
    $signature = ($octets.Length -ge 3 -and $octets[0] -eq 0xEF -and $octets[1] -eq 0xBB -and $octets[2] -eq 0xBF)
    $debut = if ($signature) { 3 } else { 0 }
    $texte = (New-Object System.Text.UTF8Encoding($false, $true)).GetString($octets, $debut, $octets.Length - $debut)
    return @{ Texte = $texte; Signature = $signature }
}

function Write-ScriptLivre([string]$Chemin, [string]$Texte, [bool]$Signature) {
    [System.IO.File]::WriteAllText($Chemin, $Texte, (New-Object System.Text.UTF8Encoding($Signature)))
}

# Ajoute à un script, juste après son bloc param (sinon avant sa première instruction), la ligne qui charge la garde et contrôle le script.
function Add-LigneGarde([string]$Chemin, [string]$GardeRelative, [string[]]$DossiersAControler) {
    $lu = Read-ScriptLivre $Chemin
    $jetons = $null; $erreurs = $null
    $ast = [System.Management.Automation.Language.Parser]::ParseInput($lu.Texte, [ref]$jetons, [ref]$erreurs)
    if ($erreurs.Count -gt 0) { throw "Script PowerShell mal formé ($(Split-Path $Chemin -Leaf)) : $($erreurs[0].Message)" }
    $ligne = ". (Join-Path `$PSScriptRoot '$GardeRelative'); Assert-ScriptLivre `$PSCommandPath"
    if ($DossiersAControler.Count -gt 0) {
        $ligne += "; [void](Assert-LivraisonIntacte -Dossiers @(" + (($DossiersAControler | ForEach-Object { "'$_'" }) -join ", ") + "))"
    }
    $fin = if ($lu.Texte.Contains("`r`n")) { "`r`n" } else { "`n" }
    if ($ast.ParamBlock) {
        $decalage = $ast.ParamBlock.Extent.EndOffset
        $nouveau = $lu.Texte.Insert($decalage, $fin + $ligne)
    }
    else {
        $decalage = $ast.EndBlock.Extent.StartOffset
        $nouveau = $lu.Texte.Insert($decalage, $ligne + $fin)
    }
    $erreurs = $null
    [void][System.Management.Automation.Language.Parser]::ParseInput($nouveau, [ref]$null, [ref]$erreurs)
    if ($erreurs.Count -gt 0) { throw "La garde rend $(Split-Path $Chemin -Leaf) illisible : $($erreurs[0].Message)" }
    Write-ScriptLivre $Chemin $nouveau $lu.Signature
}

# $Cibles : chemins complets des scripts livrés ; $Garde : chemin complet de garde_script.ps1 (dans la livraison) ;
# $ControleComplet : nom de fichier du script (minuscules) vers les dossiers dont tous les fichiers sont aussi contrôlés avant son exécution.
function Add-GardeScripts([string]$Garde, [string[]]$Cibles, [string]$ClesPubliques, [hashtable]$ControleComplet = @{}) {
    $lu = Read-ScriptLivre $Garde
    if (-not $lu.Texte.Contains("'__CLE_PUBLIQUE_LIVRAISON__'")) { throw "Emplacement de la clé publique introuvable dans garde_script.ps1." }
    Write-ScriptLivre $Garde $lu.Texte.Replace("'__CLE_PUBLIQUE_LIVRAISON__'", "'$ClesPubliques'") $lu.Signature
    $racineGarde = New-Object System.Uri(($Garde))
    foreach ($c in $Cibles) {
        if ((Resolve-Path -LiteralPath $c).Path -ieq (Resolve-Path -LiteralPath $Garde).Path) { continue }
        $dossierCible = New-Object System.Uri(((Split-Path $c -Parent).TrimEnd('\') + '\'))
        $relative = [System.Uri]::UnescapeDataString($dossierCible.MakeRelativeUri($racineGarde).ToString()).Replace('/', '\')
        $dossiers = @($ControleComplet[(Split-Path $c -Leaf).ToLowerInvariant()])
        if ($dossiers.Count -eq 1 -and -not $dossiers[0]) { $dossiers = @() }
        Add-LigneGarde $c $relative $dossiers
    }
}

# Écrit et signe le manifeste (clé privée donnée en paramètre), puis le relit par les deux implémentations : Pharma.Editeur (C#, celle de l'API)
# et garde_script.ps1 (PowerShell, celle des scripts). Un désaccord ou un écart refuse la livraison.
function Write-ManifesteLivraison([string]$Editeur, [string]$ClePrivee, [string]$ClePublique, [string]$Dossier, [bool]$Essai, [string]$Garde, [string[]]$DossiersControles) {
    $options = @("signer-livraison", "--cle", $ClePrivee, "--dossier", $Dossier)
    if ($Essai) { $options += "--essai" }
    try { $sortie = Invoke-Editeur $Editeur $options }
    finally { Clear-MotDePasseCle }      # dernier usage de la clé privée
    Write-Host "   $($sortie | Where-Object { $_ -like 'Manifeste signé*' } | Select-Object -First 1)"
    [void](Invoke-Editeur $Editeur @("verifier-livraison", "--dossier", $Dossier, "--cle-publique", $ClePublique) -SansCle)
    $commande = ". '$Garde'; `$n = Assert-LivraisonIntacte -Racine '$Dossier' -Dossiers @(" + (($DossiersControles | ForEach-Object { "'$_'" }) -join ", ") + "); Write-Output ('PS-OK ' + `$n)"
    $ps = Join-Path $env:SystemRoot "System32\WindowsPowerShell\v1.0\powershell.exe"
    $retour = & $ps -NoProfile -ExecutionPolicy Bypass -Command $commande 2>&1
    if ($LASTEXITCODE -ne 0 -or -not (($retour | Out-String) -match 'PS-OK \d+')) {
        throw "Le contrôle PowerShell de la livraison échoue alors que celui de l'éditeur réussit : $(($retour | Out-String).Trim())"
    }
}
