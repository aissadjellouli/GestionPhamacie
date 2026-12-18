# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS une machine d'essai par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Installation d'essai du serveur principal (machine virtuelle win11), d'après mise-en-production.md, parcours A.
# Les secrets sont lus dans C:\essai\secrets (copiés depuis l'hôte) et passés aux outils par l'entrée standard ; le dossier est effacé à la fin.
# « Continue » : sous PowerShell 5.1, un outil qui écrit sur sa sortie d'erreur arrêterait tout le script avec « Stop » (code 33 de
# guestcontrol) ; chaque étape importante contrôle son code de sortie et s'arrête par throw
$ErrorActionPreference = "Continue"
$E = "C:\essai"; $S = "$E\secrets"
function Lire($n) { (Get-Content "$S\$n" -Raw).Trim() }
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
$racine = "C:\Program Files\Tracodex"; $api = "$racine\Api"; $exe = "$api\Tracodex.Api.exe"
$psql = "C:\Program Files\PostgreSQL\18\bin\psql.exe"

Etape "Réseau : carte privé hôte en profil Privé, fuseau, veille"
# Adresse fixe de la carte privé hôte selon le nom de la machine (les serveurs ont une IP fixe : mise-en-production.md, parcours C, étape 1).
# La carte privé hôte est celle qui n'a pas de passerelle (la carte NAT en a une).
$adresses = @{ "WIN11" = "192.168.56.10"; "WIN11-2" = "192.168.56.11"; "WIN11-CENTRAL" = "192.168.56.12"; "WIN11-POSTE1" = "192.168.56.13"; "WIN11-POSTE2" = "192.168.56.14"; "WIN11-QARIB" = "192.168.56.15" }
$voulue = $adresses[$env:COMPUTERNAME.ToUpper()]
if (-not $voulue) { throw "Machine $env:COMPUTERNAME inconnue : adresse privé hôte non définie" }
if (-not (Get-NetIPAddress -AddressFamily IPv4 | Where-Object IPAddress -eq $voulue)) {
    $carte = Get-NetIPConfiguration | Where-Object { -not $_.IPv4DefaultGateway -and $_.NetAdapter.Status -eq "Up" } | Select-Object -First 1
    if (-not $carte) { throw "Carte privé hôte introuvable" }
    Set-NetIPInterface -InterfaceIndex $carte.InterfaceIndex -Dhcp Disabled
    Get-NetIPAddress -InterfaceIndex $carte.InterfaceIndex -AddressFamily IPv4 -ErrorAction SilentlyContinue | Remove-NetIPAddress -Confirm:$false
    New-NetIPAddress -InterfaceIndex $carte.InterfaceIndex -IPAddress $voulue -PrefixLength 24 | Out-Null
    Start-Sleep 5
    "Adresse fixe $voulue posée sur $($carte.InterfaceAlias)"
}
Get-NetIPAddress -AddressFamily IPv4 | Where-Object IPAddress -like '192.168.56.*' | ForEach-Object {
    Set-NetConnectionProfile -InterfaceIndex $_.InterfaceIndex -NetworkCategory Private; "Carte $($_.InterfaceAlias) : $($_.IPAddress), profil Privé" }
Set-TimeZone -Id "W. Central Africa Standard Time"; (Get-TimeZone).DisplayName
powercfg /change standby-timeout-ac 0

Etape "2.1 PostgreSQL 18 (serveur et outils en ligne de commande seulement)"
if (-not (Test-Path $psql)) {
    $p = Start-Process "$E\postgresql-18-windows-x64.exe" -Wait -PassThru -ArgumentList @(
        "--mode", "unattended", "--unattendedmodeui", "none", "--superpassword", (Lire pg_postgres), "--serverport", "5432",
        "--servicename", "postgresql-x64-18", "--enable-components", "server,commandlinetools", "--disable-components", "pgAdmin,stackbuilder")
    "Installeur PostgreSQL : code $($p.ExitCode)"
}
& $psql --version
Get-Service postgresql* | Select-Object Name, Status, StartType | Format-Table -AutoSize | Out-String

Etape "2.4 PostgreSQL fermé au réseau"
Get-NetTCPConnection -LocalPort 5432 -State Listen | Select-Object -ExpandProperty LocalAddress

Etape "4.2 et 4.3 Copie de l'API et des scripts de la livraison"
New-Item -ItemType Directory -Force $racine | Out-Null
Copy-Item -Recurse -Force "$E\livraison\Api" "$racine\"
Copy-Item -Recurse -Force "$E\livraison\scripts" "$racine\"
Test-Path $exe

Etape "3.1 Base de l'officine (pgpass pour postgres, mot de passe de pharma_app sur l'entrée standard)"
$dossierPg = Join-Path $env:APPDATA "postgresql"; New-Item -ItemType Directory -Force $dossierPg | Out-Null
"localhost:5432:*:postgres:$(Lire pg_postgres)`nlocalhost:5432:*:pharma_app:$(Lire pharma_app)" | Set-Content -Encoding ascii "$dossierPg\pgpass.conf"
Set-Location $racine
$app = Lire pharma_app
"$app`n$app" | powershell -ExecutionPolicy Bypass -File .\scripts\mep\creer_base_officine.ps1 -Base tracodex -DossierDepot $api
"Code de sortie : $LASTEXITCODE"
if ($LASTEXITCODE -ne 0) { throw "Création de la base en échec" }
& $psql -h localhost -U pharma_app -d tracodex -tAc "show timezone"
& $psql -h localhost -U pharma_app -d tracodex -tAc "SELECT count(*) FROM utilisateur"

Etape "4.4 Secrets de l'API (fichier protégé) et dossier CHIFA d'essai"
(Lire jwt) | & $exe --definir-secret Jwt:Cle
"Host=localhost;Port=5432;Database=tracodex;Username=pharma_app;Password=$app" | & $exe --definir-secret ConnectionStrings:Pharmacie
(Lire interserveurs) | & $exe --definir-secret InterServeurs:Cle
& $exe --verifier-secrets
New-Item -ItemType Directory -Force "C:\CHIFA_OFFICINE\CNAS_SIGNED" | Out-Null
[Environment]::SetEnvironmentVariable("Chifa__DossierExport", "C:\CHIFA_OFFICINE\CNAS_SIGNED", "Machine")

Etape "4.6 Autorité de la pharmacie et certificat HTTPS"
New-Item -ItemType Directory -Force "$E\export", "$E\coffre" | Out-Null
$phrase = Lire phrase_pfx
"$phrase`n$phrase" | powershell -ExecutionPolicy Bypass -File .\scripts\certificat_https.ps1 -DossierApi $api -DossierExport "$E\export" -FichierSauvegardeAutorite "$E\coffre\autorite-pharmacie.pfx" -PareFeu
"Code de sortie : $LASTEXITCODE"
if ($LASTEXITCODE -ne 0) { throw "Certificat HTTPS en échec" }
Get-Content "$api\appsettings.Https.json"
Get-NetFirewallRule -DisplayName "Tracodex API (https 5443)" | Select-Object DisplayName, Enabled, Profile | Format-Table -AutoSize | Out-String

Etape "4.7 Service Tracodex API"
if (-not (Get-Service "Tracodex API" -ErrorAction SilentlyContinue)) {
    New-Service -Name "Tracodex API" -BinaryPathName "`"$exe`"" -DisplayName "Tracodex – API de l'officine" -StartupType Automatic | Out-Null }
Start-Service "Tracodex API"; Start-Sleep 15
Get-Service "Tracodex API" | Select-Object Status, StartType | Format-Table -AutoSize | Out-String
"O`nO`nO" | powershell -ExecutionPolicy Bypass -File .\scripts\mep\passer-api-compte-service.ps1 -Redemarrer
"Code de sortie : $LASTEXITCODE"

Etape "4.7 bis Clé de ce serveur"
& $exe --creer-cle-serveur
& $exe --empreinte-serveur
& $exe --empreinte-jeton

Etape "4.8 et 7.2 Contrôle de l'API et des écoutes"
Start-Sleep 10
(Invoke-WebRequest http://localhost:5080/api/healthcheck -UseBasicParsing).StatusCode
netstat -ano | findstr ":5080 :5443"
Test-Path "C:\ProgramData\Tracodex\cle-integrite.dat"

Remove-Item -Recurse -Force "$E\secrets"
Etape "Fin (secrets effacés de C:\essai)"
