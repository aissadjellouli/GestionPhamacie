# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS une machine d'essai par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# 2e serveur (win11-2), première partie : réseau, PostgreSQL 18 sans base, API et scripts copiés (parcours C, étapes 1 et 2).
$ErrorActionPreference = "Stop"
$E = "C:\essai"; $S = "$E\secrets"
function Lire($n) { (Get-Content "$S\$n" -Raw).Trim() }
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
$racine = "C:\Program Files\Tracodex"; $psql = "C:\Program Files\PostgreSQL\18\bin\psql.exe"

Etape "Réseau : carte privé hôte en profil Privé, veille"
Get-NetIPAddress -AddressFamily IPv4 | Where-Object IPAddress -like '192.168.56.*' | ForEach-Object {
    Set-NetConnectionProfile -InterfaceIndex $_.InterfaceIndex -NetworkCategory Private; "Carte $($_.InterfaceAlias) : $($_.IPAddress), profil Privé" }
(Get-TimeZone).DisplayName
powercfg /change standby-timeout-ac 0

Etape "PostgreSQL 18 (serveur et outils en ligne de commande seulement)"
if (-not (Test-Path $psql)) {
    $p = Start-Process "$E\postgresql-18-windows-x64.exe" -Wait -PassThru -ArgumentList @(
        "--mode", "unattended", "--unattendedmodeui", "none", "--superpassword", (Lire pg_postgres), "--serverport", "5432",
        "--servicename", "postgresql-x64-18", "--enable-components", "server,commandlinetools", "--disable-components", "pgAdmin,stackbuilder")
    "Installeur PostgreSQL : code $($p.ExitCode)"
}
& $psql --version
Get-Service postgresql* | Select-Object Name, Status, StartType | Format-Table -AutoSize | Out-String

Etape "API et scripts de la livraison"
New-Item -ItemType Directory -Force $racine | Out-Null
Copy-Item -Recurse -Force "$E\livraison\Api" "$racine\"
Copy-Item -Recurse -Force "$E\livraison\scripts" "$racine\"
Test-Path "$racine\Api\Tracodex.Api.exe"
Get-ChildItem "$racine\scripts\second-serveur" | ForEach-Object Name
New-Item -ItemType Directory -Force "C:\CHIFA_OFFICINE\CNAS_SIGNED" | Out-Null
[Environment]::SetEnvironmentVariable("Chifa__DossierExport", "C:\CHIFA_OFFICINE\CNAS_SIGNED", "Machine")
Remove-Item -Recurse -Force "$E\secrets"
Etape "Fin (secrets effacés de C:\essai)"
