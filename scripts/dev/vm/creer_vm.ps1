<#
.SYNOPSIS
    OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Crée (ou réinstalle) une machine virtuelle Windows 11 Professionnel d'essai, installée
    sans assistance avec le compte administrateur « tracodex » et les Additions invité (docs\essai-machines-virtuelles.md § 3 et 4).

.DESCRIPTION
    1. Machine neuve (si -Nom n'existe pas) : UEFI + démarrage sécurisé, TPM 2.0, -MemoireMo, -Processeurs, disque de -DisqueGo,
       carte 1 NAT, carte 2 « privé hôte ». Machine existante : -Reinstaller obligatoire (son disque sera EFFACÉ par l'installation).
    2. Adresse fixe -Adresse réservée dans le serveur DHCP de VirtualBox pour la carte 2.
    3. Installation sans assistance (VBoxManage unattended install), image -ImageIndex (6 = Professionnel), langue fr-FR.
    4. Script de fin d'installation complété : contrôle de compte d'utilisateur DÉSACTIVÉ (sinon les commandes à distance n'ont pas de
       jeton administrateur ; MACHINES D'ESSAI SEULEMENT), fuseau de l'Algérie, pas de mise en veille.
    5. Mémoire UEFI réinitialisée (sinon l'ancien Windows du disque démarre), démarrage, « Entrée » envoyée 15 s pour démarrer sur le DVD.
    Ensuite : surveiller_vm.ps1 (relance à froid si la machine se fige au redémarrage, attente des commandes à distance).
    Prérequis : generer_secrets.ps1 (mot de passe du compte tracodex).

.EXAMPLE
    .\scripts\dev\vm\creer_vm.ps1 -Nom win11-poste1 -Adresse 192.168.56.13 -Iso C:\Users\<moi>\Downloads\Windows11_Client_x64_fr-fr.iso
.EXAMPLE
    .\scripts\dev\vm\creer_vm.ps1 -Nom win11 -Adresse 192.168.56.10 -Iso <iso> -Reinstaller
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [Parameter(Mandatory)][string]$Nom,
    [Parameter(Mandatory)][ValidatePattern('^192\.168\.56\.\d{1,3}$')][string]$Adresse,
    [Parameter(Mandatory)][string]$Iso,
    [int]$ImageIndex = 6,
    [int]$MemoireMo = 4096,
    [int]$Processeurs = 2,
    [int]$DisqueGo = 60,
    [switch]$Reinstaller,
    [switch]$SansDemarrer
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "vm_communs.ps1")
Test-OutilsVm
if (-not (Test-Path $FichierMotDePasse)) { throw "Mot de passe du compte tracodex absent : lancer d'abord generer_secrets.ps1" }
if (-not (Test-Path $Iso)) { throw "Image d'installation introuvable : $Iso" }

$existe = (Invoke-VBox @("list", "vms")) -match "^`"$([regex]::Escape($Nom))`" "
if ($existe -and -not $Reinstaller) { throw "La machine $Nom existe déjà : -Reinstaller pour effacer son disque et réinstaller Windows." }
if (-not $PSCmdlet.ShouldProcess($Nom, $(if ($existe) { "Réinstaller Windows (disque effacé)" } else { "Créer et installer Windows" }))) { return }

if ($existe) {
    $etat = (Get-EtatVm $Nom)["VMState"]
    if ($etat -ne "poweroff") { throw "La machine $Nom doit être éteinte (état : $etat). Un état « saved » se quitte en la rallumant puis en arrêtant Windows." }
    Invoke-VBox @("modifyvm", $Nom, "--tpm-type", "2.0") | Out-Null
} else {
    Invoke-VBox @("createvm", "--name", $Nom, "--ostype", "Windows11_64", "--register") | Out-Null
    $dossier = Split-Path (Get-EtatVm $Nom)["CfgFile"]
    $disque = Join-Path $dossier "$Nom.vdi"
    Invoke-VBox @("modifyvm", $Nom, "--memory", $MemoireMo, "--cpus", $Processeurs, "--firmware", "efi", "--tpm-type", "2.0",
        "--graphicscontroller", "vboxsvga", "--vram", "128", "--nic1", "nat",
        "--clipboard-mode", "bidirectional", "--drag-and-drop", "bidirectional") | Out-Null
    Invoke-VBox @("createmedium", "disk", "--filename", $disque, "--size", ($DisqueGo * 1024), "--format", "VDI") | Out-Null
    Invoke-VBox @("storagectl", $Nom, "--name", "SATA", "--add", "sata", "--controller", "IntelAhci") | Out-Null
    Invoke-VBox @("storageattach", $Nom, "--storagectl", "SATA", "--port", "0", "--device", "0", "--type", "hdd", "--medium", $disque) | Out-Null
    Invoke-VBox @("storageattach", $Nom, "--storagectl", "SATA", "--port", "1", "--device", "0", "--type", "dvddrive", "--medium", "emptydrive") | Out-Null
}
Invoke-VBox @("modifyvm", $Nom, "--nic2", "hostonly", "--hostonlyadapter2", $CartePriveHote) | Out-Null
Invoke-VBox @("dhcpserver", "modify", "--network=$ReseauPriveHote", "--vm=$Nom", "--nic=2", "--fixed-address=$Adresse") | Out-Null
"Adresse réservée pour la carte 2 : $Adresse"

Invoke-VBox @("unattended", "install", $Nom, "--iso=$Iso", "--image-index=$ImageIndex", "--user=tracodex", "--full-user-name=Tracodex",
    "--password-file=$FichierMotDePasse", "--install-additions", "--locale=fr_FR", "--country=FR", "--language=fr-FR",
    "--time-zone=Romance Standard Time", "--hostname=$Nom.tracodex.test") | Out-Null
"Installation sans assistance préparée (image $ImageIndex)."

# Script de fin d'installation : lignes ajoutées après « @echo off » (la machine n'a pas encore démarré : la taille peut changer).
$dossier = Split-Path (Get-EtatVm $Nom)["CfgFile"]
$post = Get-ChildItem $dossier -Filter "Unattended-*-VBOXPOST.CMD" | Select-Object -First 1
if (-not $post) { throw "Script de fin d'installation introuvable dans $dossier" }
$lignes = [IO.File]::ReadAllText($post.FullName) -split "`n"
if (-not ($lignes -match 'EnableLUA')) {
    $ajout = @('reg.exe add "HKLM\SOFTWARE\Microsoft\Windows\CurrentVersion\Policies\System" /v EnableLUA /t REG_DWORD /d 0 /f',
        'tzutil /s "W. Central Africa Standard Time"', 'powercfg /change standby-timeout-ac 0')
    [IO.File]::WriteAllText($post.FullName, (@($lignes[0]) + $ajout + $lignes[1..($lignes.Count - 1)]) -join "`n")
}
"Fin d'installation complétée : contrôle de compte désactivé (essai), fuseau de l'Algérie, pas de veille."

Invoke-VBox @("modifyvm", $Nom, "--boot1", "dvd", "--boot2", "disk", "--boot3", "none", "--boot4", "none") | Out-Null
foreach ($n in @("inituefivarstore", "enrollmssignatures", "enrollorclpk")) { Invoke-VBox @("modifynvram", $Nom, $n) | Out-Null }
Invoke-VBox @("modifynvram", $Nom, "secureboot", "--enable") | Out-Null
"Mémoire UEFI réinitialisée, démarrage sur le DVD en premier."

if ($SansDemarrer) { return }
Invoke-VBox @("startvm", $Nom, "--type", "gui") | Out-Null
for ($i = 0; $i -lt 21; $i++) { Invoke-VBox -Tolerer @("controlvm", $Nom, "keyboardputscancode", "1c", "9c") | Out-Null; Start-Sleep -Milliseconds 700 }
"Machine $Nom démarrée sur l'installation. Suite : .\scripts\dev\vm\surveiller_vm.ps1 -Vm $Nom"
