<#
.SYNOPSIS
    OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Fonctions communes des scripts d'essai dans des machines virtuelles VirtualBox
    (docs\essai-machines-virtuelles.md). Chargé par les autres scripts de scripts\dev\vm (dot-sourcing).

.DESCRIPTION
    Dossier d'essai (hors dépôt) : C:\MesAtlassian\essai-vm (à côté du dépôt), ou la variable TRACODEX_ESSAI_VM.
      - motdepasse.txt : mot de passe du compte Windows « tracodex » des machines (créé par generer_secrets.ps1) ;
      - secrets\       : secrets de l'essai, un fichier par secret, jamais affichés ;
      - journaux\      : journaux rapatriés des machines.
    Les machines sont pilotées par « VBoxManage guestcontrol » avec le compte tracodex : mot de passe passé par fichier, jamais en argument.
#>

$script:VBox = Join-Path ${env:ProgramFiles} "Oracle\VirtualBox\VBoxManage.exe"
$script:DossierEssai = if ($env:TRACODEX_ESSAI_VM) { $env:TRACODEX_ESSAI_VM } else { Join-Path (Split-Path (Split-Path (Split-Path (Split-Path $PSScriptRoot)))) "essai-vm" }
$script:FichierMotDePasse = Join-Path $script:DossierEssai "motdepasse.txt"
$script:DossierSecrets = Join-Path $script:DossierEssai "secrets"
$script:DossierJournaux = Join-Path $script:DossierEssai "journaux"
$script:ReseauPriveHote = "HostInterfaceNetworking-VirtualBox Host-Only Ethernet Adapter"
$script:CartePriveHote = "VirtualBox Host-Only Ethernet Adapter"

function Test-OutilsVm {
    if (-not (Test-Path $script:VBox)) { throw "VBoxManage introuvable : $script:VBox" }
}

# Lance VBoxManage ; lève une erreur si le code de sortie n'est pas 0 (sauf -Tolerer).
function Invoke-VBox {
    param([Parameter(Mandatory)][string[]]$Arguments, [switch]$Tolerer)
    $ea = $ErrorActionPreference; $ErrorActionPreference = "Continue"
    try { $sortie = & $script:VBox @Arguments 2>&1; $code = $LASTEXITCODE } finally { $ErrorActionPreference = $ea }
    if ($code -ne 0 -and -not $Tolerer) { throw "VBoxManage $($Arguments[0]) $($Arguments[1]) : code $code`n$($sortie -join "`n")" }
    return $sortie
}

function Get-EtatVm([Parameter(Mandatory)][string]$Vm) {
    $infos = @{}
    foreach ($l in (Invoke-VBox @("showvminfo", $Vm, "--machinereadable"))) {
        if ("$l" -match '^"?([^"=]+)"?="?(.*?)"?$') { $infos[$Matches[1]] = $Matches[2] }
    }
    return $infos
}

function Get-ArgumentsInvite { @("--username", "tracodex", "--passwordfile", $script:FichierMotDePasse) }

# Copie un fichier ou un dossier de l'hôte vers la machine.
function Copy-VersVm {
    param([Parameter(Mandatory)][string]$Vm, [Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Destination)
    $args1 = @("guestcontrol", $Vm, "copyto") + (Get-ArgumentsInvite)
    if (Test-Path $Source -PathType Container) { $args1 += "--recursive" }
    Invoke-VBox ($args1 + @($Source, $Destination)) | Out-Null
}

function Copy-DepuisVm {
    param([Parameter(Mandatory)][string]$Vm, [Parameter(Mandatory)][string]$Source, [Parameter(Mandatory)][string]$Destination)
    Invoke-VBox (@("guestcontrol", $Vm, "copyfrom") + (Get-ArgumentsInvite) + @($Source, $Destination)) | Out-Null
}

# Vrai si la machine accepte les commandes (service système des Additions actif et session possible).
function Test-VmPrete([Parameter(Mandatory)][string]$Vm) {
    $r = Invoke-VBox -Tolerer (@("guestcontrol", $Vm, "run") + (Get-ArgumentsInvite) +
        @("--timeout", "30000", "--exe", "C:\Windows\System32\hostname.exe", "--wait-stdout"))
    return ("$r" -match '\S') -and ("$r" -notmatch 'error')
}
