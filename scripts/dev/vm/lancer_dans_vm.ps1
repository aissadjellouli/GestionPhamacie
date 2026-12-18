<#
.SYNOPSIS
    OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécute un script PowerShell dans une machine d'essai, en administrateur (compte
    tracodex), et rapatrie son journal (docs\essai-machines-virtuelles.md § 5).

.DESCRIPTION
    1. Copie dans la machine, sous C:\essai : les secrets nommés par -Secrets (C:\essai\secrets\<nom>), la livraison si -Livraison
       (C:\essai\livraison, une seule fois), l'installeur PostgreSQL si -InstalleurPostgres (C:\essai\postgresql-18-windows-x64.exe), les
       (-RemplacerLivraison : la copie déjà présente est effacée puis remplacée), fichiers de -Fichiers (C:\essai\<nom>), puis le script et un lanceur d'une ligne qui écrit tout dans C:\essai\<script>.log.
    2. Exécute le lanceur (powershell -File : « cmd /c » ne rend pas la main et « -Command » perd les virgules du texte).
    3. Rapatrie le journal dans <dossier d'essai>\journaux\<vm>-<script>.log et l'affiche.
    Code de sortie : celui de l'exécution distante (0 si tout est bon).

.EXAMPLE
    .\scripts\dev\vm\lancer_dans_vm.ps1 -Vm win11 -Script .\scripts\dev\vm\invite\serveur-principal.ps1 -Livraison C:\livraison-vm `
        -InstalleurPostgres C:\Users\<moi>\Downloads\postgresql-18.6-5-windows-x64.exe -Secrets pg_postgres, pharma_app, jwt, interserveurs, phrase_pfx
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Vm,
    [Parameter(Mandatory)][string]$Script,
    [string[]]$Secrets = @(),
    [string]$Livraison,
    [switch]$RemplacerLivraison,
    [string]$InstalleurPostgres,
    [string[]]$Fichiers = @(),
    [int]$DelaiMinutes = 30
)
$ErrorActionPreference = "Stop"
. (Join-Path $PSScriptRoot "vm_communs.ps1")
Test-OutilsVm
$Script = (Resolve-Path $Script).Path
$nom = [IO.Path]::GetFileNameWithoutExtension($Script)
$g = Get-ArgumentsInvite

Invoke-VBox (@("guestcontrol", $Vm, "mkdir") + $g + @("--parents", "C:\essai\secrets")) | Out-Null
foreach ($s in $Secrets) { Copy-VersVm $Vm (Join-Path $DossierSecrets $s) "C:\essai\secrets\$s" }
foreach ($f in $Fichiers) { Copy-VersVm $Vm $f "C:\essai\$(Split-Path $f -Leaf)" }
if ($InstalleurPostgres) { Copy-VersVm $Vm $InstalleurPostgres "C:\essai\postgresql-18-windows-x64.exe" }
if ($Livraison) {
    # Le code de sortie fait foi (le texte d'erreur de VBoxManage peut être traduit) : 0 = fichier présent
    if ($RemplacerLivraison) { Invoke-VBox -Tolerer (@("guestcontrol", $Vm, "rmdir") + $g + @("--recursive", "C:\essai\livraison")) | Out-Null }
    Invoke-VBox -Tolerer (@("guestcontrol", $Vm, "stat") + $g + @("C:\essai\livraison\Api\Tracodex.Api.exe")) | Out-Null
    if ($LASTEXITCODE -ne 0) { Copy-VersVm $Vm $Livraison "C:\essai\livraison"; "Livraison copiée." } else { "Livraison déjà présente dans la machine." }
}

$lanceur = Join-Path $env:TEMP "lanceur-$nom.ps1"
# Une erreur bloquante (throw) arrêterait le tube sans écrire son message : elle est rattrapée et ajoutée au journal (code 1)
[IO.File]::WriteAllText($lanceur, ("Remove-Item -Force -ErrorAction SilentlyContinue 'C:\essai\$nom.log'`r`n" +
    "try { & 'C:\essai\$nom.ps1' *>&1 | Out-File -Encoding utf8 'C:\essai\$nom.log' }`r`n" +
    "catch { ""ARRÊT : `$(`$_.Exception.Message) (`$(`$_.InvocationInfo.PositionMessage))"" | Out-File -Append -Encoding utf8 'C:\essai\$nom.log'; exit 1 }`r`n" +
    "exit `$LASTEXITCODE`r`n"), (New-Object Text.UTF8Encoding $true))
Copy-VersVm $Vm $Script "C:\essai\$nom.ps1"
Copy-VersVm $Vm $lanceur "C:\essai\lanceur-$nom.ps1"
Remove-Item $lanceur

"$(Get-Date -Format HH:mm:ss) $nom lancé dans $Vm"
$ea = $ErrorActionPreference; $ErrorActionPreference = "Continue"
& $VBox @("guestcontrol", $Vm, "run") @g --timeout ($DelaiMinutes * 60000) --exe "C:\Windows\System32\WindowsPowerShell\v1.0\powershell.exe" `
    -- powershell -NoProfile -NonInteractive -ExecutionPolicy Bypass -File "C:\essai\lanceur-$nom.ps1" 2>&1 | Out-Null
$code = $LASTEXITCODE
$ErrorActionPreference = $ea
"$(Get-Date -Format HH:mm:ss) terminé, code $code"

New-Item -ItemType Directory -Force $DossierJournaux | Out-Null
$journal = Join-Path $DossierJournaux "$Vm-$nom.log"
# copyfrom réécrit le fichier sans le raccourcir : l'ancien journal est d'abord effacé (sinon sa fin reste après le nouveau)
Remove-Item -Force -ErrorAction SilentlyContinue $journal
Copy-DepuisVm $Vm "C:\essai\$nom.log" $journal
Get-Content $journal -Encoding UTF8
exit $code
