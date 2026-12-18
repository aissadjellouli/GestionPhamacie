# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS win11-qarib par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Reprise de qarib.ps1 après l'arrêt du 2026-12-18 : droits de la clé du service patient (non restreints : Get-Acl échouait) et proxy Caddy.
$ErrorActionPreference = "Continue"
$E = "C:\essai"
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
$adresse = "192.168.56.15"; $nom = "Tracodex Qarib Patient"

Etape "12.4 Clé du service patient réservée aux administrateurs et au système"
# Clé du service réservée aux administrateurs et au système AVANT d'y poser les secrets (Get-Acl sur le registre échoue ici : API .NET)
$k = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Services\$nom", [Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree, [Security.AccessControl.RegistryRights]::ChangePermissions -bor [Security.AccessControl.RegistryRights]::ReadKey)
$acl = $k.GetAccessControl(); $acl.SetAccessRuleProtection($true, $false)
foreach ($r in @($acl.Access)) { [void]$acl.RemoveAccessRule($r) }
foreach ($sid in "S-1-5-32-544", "S-1-5-18") {
    $acl.AddAccessRule((New-Object Security.AccessControl.RegistryAccessRule((New-Object Security.Principal.SecurityIdentifier $sid), "FullControl", "ContainerInherit", "None", "Allow"))) }
$k.SetAccessControl($acl); $k.Close()
$k = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Services\$nom"); "Clé du service : $(($k.GetAccessControl().Access | ForEach-Object { $_.IdentityReference }) -join ', ')"; $k.Close()

Etape "2.1 ter Proxy Caddy (domaine d'essai : $adresse)"
New-Item -ItemType Directory -Force "C:\Qarib\outils" | Out-Null
Copy-Item "$E\caddy.exe" "C:\Qarib\outils\caddy.exe" -Force
"SHA-512 de caddy.exe : $((Get-FileHash C:\Qarib\outils\caddy.exe -Algorithm SHA512).Hash)"
& "$E\depot\deploy\qarib\installer_proxy_qarib.ps1" -CaddyExe "C:\Qarib\outils\caddy.exe" -Domaine $adresse -Confirm:$false
# Essai : les règles 80 et 443 du script s'ouvrent à toute adresse ; ici, au seul réseau privé hôte
Get-NetFirewallRule -DisplayName "Tracodex Qarib Proxy 80 et 443" | Set-NetFirewallRule -Profile Private -RemoteAddress 192.168.56.0/24
Start-Service TracodexQaribProxy; Start-Sleep 10
Get-Service TracodexQaribProxy | Select-Object Name, Status | Format-Table -AutoSize | Out-String
"Écoute : $((Get-NetTCPConnection -State Listen | Where-Object LocalPort -in 80, 443, 5096, 5097, 5098, 5099, 5432 | ForEach-Object { "$($_.LocalAddress):$($_.LocalPort)" } | Sort-Object -Unique) -join ', ')"

Etape "Fin"
