<#
.SYNOPSIS
    Garde commune des scripts livrés : un script modifié depuis sa fabrication refuse de s'exécuter (lot S2 de la protection du code).

.DESCRIPTION
    Chargé en tête de chaque script livré par « . garde_script.ps1 » (ligne ajoutée à la fabrication par creer_livraison.ps1 ; ce script ne
    fait rien seul). Il contrôle, avant que le script ne fasse quoi que ce soit :
      1. le manifeste de livraison (manifeste-livraison.json, à la racine de la livraison) : sa signature est vérifiée avec la clé publique
         de livraison de l'éditeur, écrite dans ce fichier à la fabrication ;
      2. l'empreinte SHA-256 du script appelant et de ce fichier : elle doit être celle du manifeste signé.
    Sinon le script est REFUSÉ (erreur claire, trace dans C:\Logs\PharmaOfficine\Scripts). Aucun réglage local ne le contourne : la sortie de
    secours est un nouveau manifeste signé fourni par l'éditeur (docs\protection-du-code.md § 10.4).
      Assert-ScriptLivre          contrôle le script appelant (et ce fichier).
      Assert-LivraisonIntacte     contrôle tous les fichiers d'un ou plusieurs dossiers de la livraison (programmes, scripts, SQL).
      Set-LectureSeuleLivraison   droits en lecture seule pour les utilisateurs sur un dossier installé (administrateurs et système : tout).
    Limite assumée : un administrateur du PC peut modifier ce contrôle lui-même ; c'est un frein, pas une barrière. La signature
    Authenticode des scripts (lot S3) et la politique d'exécution AllSigned le renforceront.
#>

$script:ClesPubliquesLivraison = '__CLE_PUBLIQUE_LIVRAISON__'
$script:CheminGarde = $PSCommandPath
$script:ManifestesVerifies = @{}

function Write-TraceLivraison([string]$Message) {
    try {
        $dossier = if ($env:PHARMA_LOGS_SCRIPTS) { $env:PHARMA_LOGS_SCRIPTS } else { Join-Path ([System.IO.Path]::GetPathRoot($env:SystemRoot)) "Logs\PharmaOfficine\Scripts" }
        New-Item -ItemType Directory -Force $dossier | Out-Null
        $ligne = "{0:yyyy-MM-dd HH:mm:ss} CRITIQUE controle-livraison {1}" -f (Get-Date), $Message
        Add-Content -LiteralPath (Join-Path $dossier "controle-livraison.log") -Value $ligne -Encoding UTF8
    }
    catch { Write-Verbose "Trace non écrite : $($_.Exception.GetType().Name)" }
}

function Stop-Livraison([string]$Message) {
    Write-TraceLivraison $Message
    throw "Exécution refusée : $Message Réinstallez la livraison d'origine, ou demandez à l'éditeur un nouveau manifeste signé."
}

# Clé publique ECDSA P-256 (SubjectPublicKeyInfo, 91 octets) vers un objet vérificateur compatible Windows PowerShell 5.1 et PowerShell 7
function New-VerificateurLivraison([byte[]]$Spki) {
    if ($Spki.Length -ne 91) { return $null }
    $blob = New-Object byte[] 72
    [BitConverter]::GetBytes([int]0x31534345).CopyTo($blob, 0)   # « ECS1 » : clé publique ECDSA P-256
    [BitConverter]::GetBytes([int]32).CopyTo($blob, 4)
    [Array]::Copy($Spki, 27, $blob, 8, 64)
    $cle = [System.Security.Cryptography.CngKey]::Import($blob, [System.Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob)
    return New-Object System.Security.Cryptography.ECDsaCng($cle)
}

function Get-RacineLivraison([string]$Depart) {
    $d = $Depart
    for ($i = 0; $i -lt 5 -and $d; $i++) {
        if (Test-Path -LiteralPath (Join-Path $d "manifeste-livraison.json") -PathType Leaf) { return $d }
        $d = Split-Path $d -Parent
    }
    return $null
}

function Read-ManifesteLivraison([string]$Racine) {
    if ($script:ManifestesVerifies.ContainsKey($Racine)) { return $script:ManifestesVerifies[$Racine] }
    if ($script:ClesPubliquesLivraison -like '__*') { Stop-Livraison "ce script n'a pas été préparé par la fabrication de la livraison (clé de contrôle absente)." }
    $fichierSignature = Join-Path $Racine "manifeste-livraison.sig"
    if (-not (Test-Path -LiteralPath $fichierSignature -PathType Leaf)) { Stop-Livraison "signature du manifeste de livraison absente." }
    $contenu = [System.IO.File]::ReadAllBytes((Join-Path $Racine "manifeste-livraison.json"))
    try { $signature = [Convert]::FromBase64String(([System.IO.File]::ReadAllText($fichierSignature)).Trim()) }
    catch { Stop-Livraison "signature du manifeste de livraison illisible." }
    $valide = $false
    foreach ($b64 in ($script:ClesPubliquesLivraison -split ';' | Where-Object { $_ })) {
        try {
            $v = New-VerificateurLivraison ([Convert]::FromBase64String($b64))
            if ($v -and $v.VerifyData($contenu, $signature)) { $valide = $true; break }
        }
        catch { Write-Verbose "Clé non utilisable : $($_.Exception.GetType().Name)" }
    }
    if (-not $valide) { Stop-Livraison "la signature du manifeste de livraison n'est pas celle de l'éditeur (manifeste modifié ou signé par une autre clé)." }
    $texte = (New-Object System.Text.UTF8Encoding($false)).GetString($contenu)
    $manifeste = $texte | ConvertFrom-Json
    $index = @{}
    foreach ($f in $manifeste.fichiers) { $index[([string]$f.chemin).ToLowerInvariant()] = $f }
    $resultat = @{ Index = $index; Essai = [bool]$manifeste.essai }
    $script:ManifestesVerifies[$Racine] = $resultat
    return $resultat
}

function Get-RelatifLivraison([string]$Racine, [string]$Chemin) {
    $plein = [System.IO.Path]::GetFullPath($Chemin)
    $r = [System.IO.Path]::GetFullPath($Racine).TrimEnd('\') + '\'
    if (-not $plein.StartsWith($r, [StringComparison]::OrdinalIgnoreCase)) { return $null }
    return $plein.Substring($r.Length).Replace('\', '/')
}

function Test-FichierLivre($Manifeste, [string]$Racine, [string]$Chemin) {
    $relatif = Get-RelatifLivraison $Racine $Chemin
    if (-not $relatif) { return "$Chemin : hors de la livraison" }
    $f = $Manifeste.Index[$relatif.ToLowerInvariant()]
    if (-not $f) { return "$relatif : absent du manifeste signé" }
    if (-not (Test-Path -LiteralPath $Chemin -PathType Leaf)) { return "$relatif : fichier absent" }
    if ((Get-Item -LiteralPath $Chemin).Length -ne [long]$f.taille) { return "$relatif : taille modifiée" }
    $flux = [System.IO.File]::OpenRead($Chemin)
    try { $h = ([System.BitConverter]::ToString([System.Security.Cryptography.SHA256]::Create().ComputeHash($flux)).Replace('-', '')).ToLowerInvariant() }
    finally { $flux.Dispose() }
    if ($h -ne ([string]$f.sha256).ToLowerInvariant()) { return "$relatif : contenu modifié" }
    return $null
}

function Assert-ScriptLivre([string]$Script) {
    $racine = Get-RacineLivraison (Split-Path $Script -Parent)
    if (-not $racine) { Stop-Livraison "manifeste de livraison introuvable autour de $(Split-Path $Script -Leaf)." }
    $manifeste = Read-ManifesteLivraison $racine
    foreach ($fichier in @($Script, $script:CheminGarde)) {
        $ecart = Test-FichierLivre $manifeste $racine $fichier
        if ($ecart) { Stop-Livraison "$ecart." }
    }
    Write-AvertissementEssai $manifeste
}

function Write-AvertissementEssai($Manifeste) {
    if ($Manifeste.Essai -and -not $script:EssaiSignale) { $script:EssaiSignale = $true; Write-Warning "Livraison d'ESSAI (clé de test) : elle ne se livre pas en officine." }
}

function Assert-LivraisonIntacte([string]$Racine = "", [string[]]$Dossiers = @("Api", "scripts")) {
    if (-not $Racine) { $Racine = Get-RacineLivraison (Split-Path $script:CheminGarde -Parent) }
    if (-not $Racine) { Stop-Livraison "manifeste de livraison introuvable." }
    $manifeste = Read-ManifesteLivraison $Racine
    $ecarts = New-Object System.Collections.Generic.List[string]
    $verifies = 0
    $executables = @(".dll", ".exe", ".ps1", ".psm1", ".psd1", ".cmd", ".bat", ".vbs", ".js", ".msi", ".sys")
    foreach ($nom in $Dossiers) {
        $dossier = Join-Path $Racine $nom
        if (-not (Test-Path -LiteralPath $dossier -PathType Container)) { $ecarts.Add("$nom : dossier absent"); continue }
        $prefixe = ($nom + "/").ToLowerInvariant()
        foreach ($cle in $manifeste.Index.Keys) {
            if (-not $cle.StartsWith($prefixe)) { continue }
            $f = $manifeste.Index[$cle]
            $ecart = Test-FichierLivre $manifeste $Racine (Join-Path $Racine (([string]$f.chemin).Replace('/', '\')))
            if ($ecart) { $ecarts.Add($ecart) } else { $verifies++ }
        }
        foreach ($present in (Get-ChildItem -LiteralPath $dossier -Recurse -File)) {
            if ($executables -notcontains $present.Extension.ToLowerInvariant()) { continue }
            $relatif = Get-RelatifLivraison $Racine $present.FullName
            if (-not $manifeste.Index.ContainsKey($relatif.ToLowerInvariant())) { $ecarts.Add("${relatif} : fichier exécutable absent du manifeste") }
        }
    }
    if ($ecarts.Count -gt 0) { Stop-Livraison ("la livraison ne correspond plus au manifeste signé : " + (($ecarts | Select-Object -First 10) -join " ; ") + $(if ($ecarts.Count -gt 10) { " (+$($ecarts.Count - 10))" } else { "" })) }
    Write-AvertissementEssai $manifeste
    return $verifies
}

function Set-LectureSeuleLivraison([string]$Dossier) {
    $acl = New-Object System.Security.AccessControl.DirectorySecurity
    $acl.SetAccessRuleProtection($true, $false)
    $heritage = [System.Security.AccessControl.InheritanceFlags]"ContainerInherit,ObjectInherit"
    $aucune = [System.Security.AccessControl.PropagationFlags]::None
    $regles = @(
        @([System.Security.Principal.WellKnownSidType]::LocalSystemSid, "FullControl"),
        @([System.Security.Principal.WellKnownSidType]::BuiltinAdministratorsSid, "FullControl"),
        @([System.Security.Principal.WellKnownSidType]::BuiltinUsersSid, "ReadAndExecute"),
        @([System.Security.Principal.WellKnownSidType]::AuthenticatedUserSid, "ReadAndExecute")
    )
    foreach ($r in $regles) {
        $sid = New-Object System.Security.Principal.SecurityIdentifier($r[0], $null)
        $acl.AddAccessRule((New-Object System.Security.AccessControl.FileSystemAccessRule($sid, $r[1], $heritage, $aucune, "Allow")))
    }
    Set-Acl -LiteralPath $Dossier -AclObject $acl
}
