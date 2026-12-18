# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS une machine d'essai par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Installation d'essai de Tracodex Qarib FERMÉ (machine virtuelle win11-qarib, 192.168.56.15, séparée du central), d'après
# mise-en-production.md, parcours E, étapes 2.1 bis, 2.1 ter, 12.4, et docs\vitrine-exploitation.md.
# Fichiers attendus dans C:\essai : postgresql-18-windows-x64.exe, Vitrine, Patient, depot, caddy.exe ; secrets dans
# C:\essai\secrets, effacés à la fin. Qarib reste FERMÉ (Vitrine:Ouverte, Patient:Ouvert et Patient:Demandes:Ouvertes à false) :
# l'ouverture suit R1, R4, R7, jamais un essai.
# Écarts propres à l'essai : domaine du proxy = adresse privé hôte (certificat interne de Caddy, avertissement attendu dans le navigateur
# du PC hôte qui joue le patient), ports 80 et 443 ouverts au seul réseau privé hôte, service patient sous compte virtuel.
# « Continue » : sous PowerShell 5.1, un outil qui écrit sur sa sortie d'erreur arrêterait tout le script avec « Stop » (code 33 de
# guestcontrol) ; chaque étape importante contrôle son code de sortie et s'arrête par throw
$ErrorActionPreference = "Continue"
$E = "C:\essai"; $S = "$E\secrets"
function Lire($n) { (Get-Content "$S\$n" -Raw).Trim() }
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
function Ecrire-Json($Objet, $Fichier) { [IO.File]::WriteAllText($Fichier, ($Objet | ConvertTo-Json -Depth 8), (New-Object Text.UTF8Encoding $false)) }
$psql = "C:\Program Files\PostgreSQL\18\bin\psql.exe"
$proprio = "qarib_proprietaire"; $adresse = "192.168.56.15"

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

Etape "PostgreSQL 18 (serveur et outils en ligne de commande seulement)"
if (-not (Test-Path $psql)) {
    $p = Start-Process "$E\postgresql-18-windows-x64.exe" -Wait -PassThru -ArgumentList @(
        "--mode", "unattended", "--unattendedmodeui", "none", "--superpassword", (Lire pg_postgres), "--serverport", "5432",
        "--servicename", "postgresql-x64-18", "--enable-components", "server,commandlinetools", "--disable-components", "pgAdmin,stackbuilder")
    "Installeur PostgreSQL : code $($p.ExitCode)"
}
& $psql --version
"Écoute de 5432 : $((Get-NetTCPConnection -LocalPort 5432 -State Listen).LocalAddress -join ', ')"
$dossierPg = Join-Path $env:APPDATA "postgresql"; New-Item -ItemType Directory -Force $dossierPg | Out-Null
@("localhost:5432:*:postgres:$(Lire pg_postgres)", "localhost:5432:*:${proprio}:$(Lire qarib_proprietaire)") -join "`n" |
    Set-Content -Encoding ascii "$dossierPg\pgpass.conf"
function Sql([string]$Texte) {
    $Texte | & $psql -h localhost -U postgres -d postgres -w -v ON_ERROR_STOP=1 -q -f -
    if ($LASTEXITCODE -ne 0) { throw "psql en échec" }
}

Etape "2.1 bis Base qarib_patient (propriétaire $proprio), connexion du rôle qarib_patient_app"
if ((& $psql -h localhost -U postgres -d postgres -w -tAc "SELECT count(*) FROM pg_roles WHERE rolname = '$proprio'") -eq "0") {
    Sql "CREATE ROLE $proprio LOGIN CREATEROLE PASSWORD '$(Lire qarib_proprietaire)';" }
if ((& $psql -h localhost -U postgres -d postgres -w -tAc "SELECT count(*) FROM pg_database WHERE datname = 'qarib_patient'") -eq "0") {
    Set-Location "$E\depot"
    powershell -ExecutionPolicy Bypass -File .\database\init\qarib\00_creer_base_qarib.ps1 -Proprietaire $proprio -DossierDepot "$E\depot"
    "Code de sortie : $LASTEXITCODE"
    if ($LASTEXITCODE -ne 0) { throw "Création de la base qarib_patient en échec" }
}
else { "Base qarib_patient déjà présente." }
Sql "ALTER ROLE qarib_patient_app LOGIN PASSWORD '$(Lire qarib_app)';"
& $psql -h localhost -U postgres -d postgres -w -tAc "SELECT rolname || ' connexion=' || rolcanlogin || ' super=' || rolsuper || ' createdb=' || rolcreatedb FROM pg_roles WHERE rolname = 'qarib_patient_app'"

Etape "Vitrine (service « Tracodex Qarib »), installée fermée"
& "$E\depot\scripts\mep\installer_vitrine_service.ps1" -DossierPublication "$E\Vitrine" -SansDemarrage -Confirm:$false
"Code de sortie : $LASTEXITCODE"
$reglages = "C:\Program Files\Tracodex\Qarib\appsettings.Production.json"
$r = Get-Content $reglages -Raw | ConvertFrom-Json
$r.Vitrine | Add-Member -NotePropertyName ProxysDeConfiance -NotePropertyValue @("127.0.0.1", "::1") -Force
Ecrire-Json $r $reglages
Get-Content $reglages
try { Start-Service "Tracodex Qarib"; (Get-Service "Tracodex Qarib").WaitForStatus('Running', [TimeSpan]::FromSeconds(60)) } catch { "Démarrage de la vitrine : $($_.Exception.Message)" }
Start-Sleep 5
try { "Vitrine /api/v1/etat : $((Invoke-WebRequest -UseBasicParsing http://127.0.0.1:5096/api/v1/etat -TimeoutSec 10).Content)" } catch { "Vitrine /api/v1/etat : ÉCHEC $($_.Exception.Message)" }

Etape "12.4 Service patient (service « Tracodex Qarib Patient »), installé fermé"
$app = "C:\Program Files\Tracodex\Patient"; $nom = "Tracodex Qarib Patient"; $compte = "NT SERVICE\$nom"
$journaux = "C:\Logs\Tracodex\Qarib"
New-Item -ItemType Directory -Force $app, $journaux | Out-Null
Copy-Item -Recurse -Force "$E\Patient\*" $app
$reglages = "$app\appsettings.Production.json"
Ecrire-Json ([pscustomobject]@{ Patient = [pscustomobject]@{ Ouvert = $false; ProxysDeConfiance = @("127.0.0.1", "::1"); Demandes = [pscustomobject]@{ Ouvertes = $false } } }) $reglages
Get-Content $reglages
if (-not (Get-Service $nom -ErrorAction SilentlyContinue)) {
    New-Service -Name $nom -BinaryPathName "`"$app\Pharma.Patient.exe`"" -StartupType Automatic -DisplayName $nom | Out-Null
    & sc.exe config $nom obj= $compte | Out-Null
    & sc.exe failure $nom reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
}
$cle = "HKLM:\SYSTEM\CurrentControlSet\Services\$nom"
# Clé du service réservée aux administrateurs et au système AVANT d'y poser les secrets (Get-Acl sur le registre échoue ici : API .NET)
$k = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Services\$nom", [Microsoft.Win32.RegistryKeyPermissionCheck]::ReadWriteSubTree, [Security.AccessControl.RegistryRights]::ChangePermissions -bor [Security.AccessControl.RegistryRights]::ReadKey)
$acl = $k.GetAccessControl(); $acl.SetAccessRuleProtection($true, $false)
foreach ($r in @($acl.Access)) { [void]$acl.RemoveAccessRule($r) }
foreach ($sid in "S-1-5-32-544", "S-1-5-18") {
    $acl.AddAccessRule((New-Object Security.AccessControl.RegistryAccessRule((New-Object Security.Principal.SecurityIdentifier $sid), "FullControl", "ContainerInherit", "None", "Allow"))) }
$k.SetAccessControl($acl); $k.Close()
New-ItemProperty -LiteralPath $cle -Name Environment -PropertyType MultiString -Force -Value @(
    "PHARMA_QARIB_CONNEXION=Host=localhost;Port=5432;Database=qarib_patient;Username=qarib_patient_app;Password=$(Lire qarib_app)",
    "PHARMA_QARIB_CLE_CHIFFREMENT=$(Lire qarib_chiffrement)", "PHARMA_QARIB_CLE_EMPREINTE=$(Lire qarib_empreinte)",
    "ASPNETCORE_ENVIRONMENT=Production") | Out-Null
$k = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey("SYSTEM\CurrentControlSet\Services\$nom"); "Clé du service : $(($k.GetAccessControl().Access | ForEach-Object { $_.IdentityReference }) -join ', ')"; $k.Close()
icacls $app /grant "${compte}:(OI)(CI)RX" | Select-Object -Last 1
icacls $journaux /grant "${compte}:(OI)(CI)M" | Select-Object -Last 1
Start-Service $nom; (Get-Service $nom).WaitForStatus('Running', [TimeSpan]::FromSeconds(60)); Start-Sleep 5
Get-Service "Tracodex Qarib*", postgresql* | Select-Object Name, Status, StartType | Format-Table -AutoSize | Out-String
Set-Location "$E\depot"
& .\scripts\mep\verifier_service_patient.ps1
"Code de sortie de verifier_service_patient : $LASTEXITCODE (0 attendu : fermé, rien à signaler)"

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

Etape "Journaux"
Get-ChildItem "$journaux\*.log" -ErrorAction SilentlyContinue | ForEach-Object { "--- $($_.Name)"; Get-Content $_.FullName -Tail 6 }

Remove-Item -Recurse -Force $S, "$dossierPg\pgpass.conf"
Etape "Fin : Qarib installé FERMÉ (secrets et pgpass effacés de la machine)"
