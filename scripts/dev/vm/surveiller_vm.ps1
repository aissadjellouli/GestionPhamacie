<#
.SYNOPSIS
    OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Accompagne l'installation de Windows dans une ou plusieurs machines d'essai jusqu'à ce
    qu'elles acceptent les commandes à distance (docs\essai-machines-virtuelles.md § 4).

.DESCRIPTION
    Toutes les 30 s, pour chaque machine :
      - figée au redémarrage (dernière ligne de VBox.log = « PciHostBridgeDxe » depuis plus de 90 s : le micrologiciel UEFI de VirtualBox
        se fige au redémarrage à chaud) : relance à froid (arrêt brutal puis démarrage), l'installation reprend où elle en était ;
      - écran noir sans Additions, VBox.log immobile depuis 45 min : relance à froid ;
      - service système des Additions actif et commande « hostname » acceptée : machine prête, affichée une fois.
    S'arrête quand toutes les machines sont prêtes, ou après -DelaiMinutes.
      - bureau ouvert mais service système des Additions absent depuis 10 min : arrêt de Windows au clavier, puis rallumage (§ 4, pièges).

.EXAMPLE
    .\scripts\dev\vm\surveiller_vm.ps1 -Vm win11-central, win11-poste1, win11-poste2
#>
[CmdletBinding()]
param([Parameter(Mandatory)][string[]]$Vm, [int]$DelaiMinutes = 120)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "vm_communs.ps1")
Test-OutilsVm
# Rallumage après un arrêt : VirtualBox garde la machine verrouillée quelques secondes après « poweroff » (constaté le 2026-12-18)
function Start-VmApresArret([string]$Nom) {
    for ($i = 0; $i -lt 12; $i++) {
        Invoke-VBox -Tolerer @("startvm", $Nom, "--type", "gui") | Out-Null
        if ((Get-EtatVm $Nom)["VMState"] -eq "running") { return }
        Start-Sleep 10
    }
    "$(Get-Date -Format HH:mm) $Nom ne redémarre pas : à rallumer à la main"
}
$pretes = @{}; $attente = @{}
$fin = (Get-Date).AddMinutes($DelaiMinutes)
while ((Get-Date) -lt $fin) {
    foreach ($m in $Vm) {
        if ($pretes[$m]) { continue }
        $etat = Get-EtatVm $m
        $journal = Join-Path (Split-Path $etat["CfgFile"]) "Logs\VBox.log"
        if ($etat["VMState"] -eq "running" -and (Test-Path $journal)) {
            $derniere = Get-Content $journal -Tail 1
            $age = ((Get-Date) - (Get-Item $journal).LastWriteTime).TotalSeconds
            if ($derniere -match 'PciHostBridgeDxe' -and $age -gt 90) {
                "$(Get-Date -Format HH:mm) $m figée au redémarrage : relance à froid"
                Invoke-VBox -Tolerer @("controlvm", $m, "poweroff") | Out-Null; Start-Sleep 5
                Start-VmApresArret $m
                continue
            }
            # Écran noir sans Additions, journal immobile depuis 45 min (constaté sur win11, win11-central et win11-poste1) : relance à froid
            if ("$($etat['GuestAdditionsRunLevel'])" -in "", "0" -and $age -gt 2700) {
                "$(Get-Date -Format HH:mm) $m figée (écran noir, journal immobile depuis $([int]($age / 60)) min) : relance à froid"
                Invoke-VBox -Tolerer @("controlvm", $m, "poweroff") | Out-Null; Start-Sleep 5
                Start-VmApresArret $m
                continue
            }
        }
        if ($etat["GuestAdditionsFacility_VirtualBox System Service"] -like "50,*" -and (Test-VmPrete $m)) {
            $pretes[$m] = $true; "$(Get-Date -Format HH:mm) $m : prête (commandes à distance acceptées)"
            continue
        }
        # Bureau ouvert (Additions actives) mais service système absent : il ne démarre qu'après un redémarrage qui suit leur
        # installation. Au bout de 10 min : arrêt de Windows au clavier (Windows+D, Alt+F4, Entrée), puis rallumage.
        if ($etat["VMState"] -eq "running" -and $etat["GuestAdditionsRunLevel"] -in "1", "3") {
            $attente[$m] = 1 + [int]$attente[$m]
            if ($attente[$m] -ge 20) {
                "$(Get-Date -Format HH:mm) $m : service système des Additions absent, arrêt de Windows puis rallumage"
                Invoke-VBox -Tolerer @("controlvm", $m, "keyboardputscancode", "2a", "aa") | Out-Null; Start-Sleep 2
                Invoke-VBox -Tolerer @("controlvm", $m, "keyboardputscancode", "e0", "5b", "20", "a0", "e0", "db") | Out-Null; Start-Sleep 2
                Invoke-VBox -Tolerer @("controlvm", $m, "keyboardputscancode", "38", "3e", "be", "b8") | Out-Null; Start-Sleep 3
                Invoke-VBox -Tolerer @("controlvm", $m, "keyboardputscancode", "1c", "9c") | Out-Null
                for ($i = 0; $i -lt 36 -and (Get-EtatVm $m)["VMState"] -ne "poweroff"; $i++) { Start-Sleep 5 }
                if ((Get-EtatVm $m)["VMState"] -eq "poweroff") { Start-VmApresArret $m }
                else { "$m ne s'est pas arrêtée : à arrêter à la main (Démarrer › Arrêter)" }
                $attente[$m] = 0
            }
        }
    }
    if ($pretes.Count -eq $Vm.Count) { "Toutes les machines sont prêtes."; exit 0 }
    Start-Sleep 30
}
"Délai dépassé : machines prêtes = $($pretes.Keys -join ', ')"; exit 1
