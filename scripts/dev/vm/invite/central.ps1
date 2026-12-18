# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS une machine d'essai par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Installation d'essai du serveur central (machine virtuelle win11-central, 192.168.56.12), d'après mise-en-production.md, parcours E,
# étapes 1.2 à 4.2 et 12.2 à 12.3. Fichiers attendus dans C:\essai : postgresql-18-windows-x64.exe, Cloud, Ecrans,
# depot (database\init\cloud, database\migration\cloud, scripts\mep) ; secrets dans C:\essai\secrets, effacés à la fin.
# Écarts propres à l'essai (notés dans le manuel) : écoute sur toutes les adresses (0.0.0.0) avec un pare-feu limité au réseau privé hôte,
# mots de passe des rôles posés par psql lisant l'entrée standard (jamais dans une commande), certificat des écrans auto-signé.
# « Continue » : sous PowerShell 5.1, un outil qui écrit sur sa sortie d'erreur arrêterait tout le script avec « Stop » (code 33 de
# guestcontrol) ; chaque étape importante contrôle son code de sortie et s'arrête par throw
$ErrorActionPreference = "Continue"
$E = "C:\essai"; $S = "$E\secrets"
function Lire($n) { (Get-Content "$S\$n" -Raw).Trim() }
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
$psql = "C:\Program Files\PostgreSQL\18\bin\psql.exe"
$base = "tracodex_central"; $proprio = "central_proprietaire"; $compteEcrans = "central_ecrans"
$dossierCentral = "C:\PharmaCentral\Autorite"
$adresse = "192.168.56.12"
$cloud = "C:\Program Files\Tracodex\Central\Api\Pharma.Cloud.Api.exe"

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

Etape "1.2 PostgreSQL 18 (serveur et outils en ligne de commande seulement)"
if (-not (Test-Path $psql)) {
    $p = Start-Process "$E\postgresql-18-windows-x64.exe" -Wait -PassThru -ArgumentList @(
        "--mode", "unattended", "--unattendedmodeui", "none", "--superpassword", (Lire pg_postgres), "--serverport", "5432",
        "--servicename", "postgresql-x64-18", "--enable-components", "server,commandlinetools", "--disable-components", "pgAdmin,stackbuilder")
    "Installeur PostgreSQL : code $($p.ExitCode)"
}
& $psql --version
"Écoute de 5432 : $((Get-NetTCPConnection -LocalPort 5432 -State Listen).LocalAddress -join ', ')"

Etape "Mots de passe PostgreSQL de la session (pgpass.conf du compte d'installation)"
$dossierPg = Join-Path $env:APPDATA "postgresql"; New-Item -ItemType Directory -Force $dossierPg | Out-Null
@("localhost:5432:*:postgres:$(Lire pg_postgres)", "localhost:5432:*:${proprio}:$(Lire central_proprietaire)",
  "localhost:5432:*:pharma_cloud_api:$(Lire cloud_api)", "localhost:5432:*:${compteEcrans}:$(Lire central_ecrans)") -join "`n" |
    Set-Content -Encoding ascii "$dossierPg\pgpass.conf"
function Sql([string]$Texte, [string]$Base = "postgres", [string]$Compte = "postgres") {
    $Texte | & $psql -h localhost -U $Compte -d $Base -w -v ON_ERROR_STOP=1 -q -f -
    if ($LASTEXITCODE -ne 0) { throw "psql en échec ($Compte sur $Base)" }
}

Etape "1.3 Compte propriétaire de la base centrale ($proprio, droit CREATEROLE pour les rôles du central)"
$existe = & $psql -h localhost -U postgres -d postgres -w -tAc "SELECT count(*) FROM pg_roles WHERE rolname = '$proprio'"
if ($existe -eq "0") { Sql "CREATE ROLE $proprio LOGIN CREATEROLE PASSWORD '$(Lire central_proprietaire)';" ; "Compte $proprio créé." }
else { "Compte $proprio déjà présent." }

# Sans -AvecTests (étape E-04) : sous Windows, les tests SQL du central échouent (\g /dev/null, assertions en retard sur le schéma ;
# constaté le 2026-12-18, voir docs\essai-machines-virtuelles.md § 8 quater)
Etape "2.1 Base centrale $base (init du central)"
$deja = & $psql -h localhost -U postgres -d postgres -w -tAc "SELECT count(*) FROM pg_database WHERE datname = '$base'"
if ($deja -eq "0") {
    Set-Location "$E\depot"
    powershell -ExecutionPolicy Bypass -File .\database\init\cloud\00_creer_base_centrale.ps1 -Base $base -Proprietaire $proprio -DossierDepot "$E\depot"
    "Code de sortie : $LASTEXITCODE"
    if ($LASTEXITCODE -ne 0) { throw "Création de la base centrale en échec" }
}
else { "Base $base déjà présente." }
"pharma_cloud_api peut se connecter (attendu f avant 2.4) : $(& $psql -h localhost -U $proprio -d $base -w -tAc "SELECT rolcanlogin FROM pg_roles WHERE rolname = 'pharma_cloud_api'")"

Etape "2.4 Connexion du rôle applicatif pharma_cloud_api ; 12.3 compte des écrans $compteEcrans"
Sql "ALTER ROLE pharma_cloud_api LOGIN PASSWORD '$(Lire cloud_api)';"
$existe = & $psql -h localhost -U postgres -d postgres -w -tAc "SELECT count(*) FROM pg_roles WHERE rolname = '$compteEcrans'"
if ($existe -eq "0") { Sql "CREATE ROLE $compteEcrans LOGIN PASSWORD '$(Lire central_ecrans)';" }
Sql "GRANT pharma_cloud_ecrans TO $compteEcrans;"
& $psql -h localhost -U postgres -d postgres -w -tAc "SELECT rolname || ' connexion=' || rolcanlogin || ' super=' || rolsuper || ' bypassrls=' || rolbypassrls FROM pg_roles WHERE rolname IN ('pharma_cloud_api', '$compteEcrans', '$proprio') ORDER BY 1"

Etape "3.1 Dossier de l'autorité du central"
New-Item -ItemType Directory -Force $dossierCentral | Out-Null
icacls $dossierCentral /inheritance:r /grant:r "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-18:(OI)(CI)F" | Select-Object -Last 1

Etape "3.2 Variables de la session d'administration (jamais en variable machine)"
$env:TRACODEX_CENTRAL_DOSSIER = $dossierCentral
$env:TRACODEX_CENTRAL_MOT_DE_PASSE = Lire central_cles
$cnxApi = "Host=localhost;Port=5432;Database=$base;Username=pharma_cloud_api;Password=$(Lire cloud_api)"
$cnxEcrans = "Host=localhost;Port=5432;Database=$base;Username=$compteEcrans;Password=$(Lire central_ecrans)"
$env:TRACODEX_CENTRAL_CONNEXION = $cnxApi
$env:TRACODEX_CENTRAL_ADMIN_CONNEXION = "Host=localhost;Port=5432;Database=$base;Username=$proprio;Password=$(Lire central_proprietaire)"
"Variables posées dans la session (valeurs non affichées)."

Etape "12.2 API centrale (service « Tracodex Central ») : installation, autorité, certificat"
if (-not (Test-Path "$dossierCentral\autorite.crt")) {
    & "$E\Cloud\Pharma.Cloud.Api.exe" --initialiser-autorite
    if ($LASTEXITCODE -ne 0) { throw "--initialiser-autorite en échec" }
}
else { "Autorité du central déjà présente." }
if (-not (Test-Path "$dossierCentral\serveur.pfx")) {
    & "$E\Cloud\Pharma.Cloud.Api.exe" --certificat-serveur --noms "$adresse,win11-central,localhost"
    if ($LASTEXITCODE -ne 0) { throw "--certificat-serveur en échec" }
}
"Empreinte SHA-256 de l'autorité du central : $((Get-FileHash "$dossierCentral\autorite.crt" -Algorithm SHA256).Hash)"
Copy-Item "$dossierCentral\autorite.crt" "$E\autorite-central.crt" -Force
# L'installeur exige l'autorité et le certificat du serveur (parcours E, étape 4) : ils sont créés avant, par l'exécutable publié
$installeur = "$E\depot\scripts\mep\installer_central_services.ps1"
& $installeur -Partie Api -DossierPublication "$E\Cloud" -DossierCentral $dossierCentral -SansDemarrage -Confirm:$false
if ($LASTEXITCODE -ne 0) { throw "Installation de l'API centrale en échec" }

Etape "5.1 Écoute de l'API centrale (essai : toutes les adresses, pare-feu limité au réseau privé hôte)"
$reglages = "C:\Program Files\Tracodex\Central\Api\appsettings.Production.json"
$r = Get-Content $reglages -Raw | ConvertFrom-Json
$r | Add-Member -NotePropertyName Cloud -NotePropertyValue ([pscustomobject]@{ Adresse = "0.0.0.0"; Port = 5090 }) -Force
[IO.File]::WriteAllText($reglages, ($r | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding $false))
Get-Content $reglages

Etape "12.2 bis Variables du service de l'API centrale (valeur Environment de la clé du service)"
$cle = 'HKLM:\SYSTEM\CurrentControlSet\Services\Tracodex Central'
New-ItemProperty -LiteralPath $cle -Name Environment -PropertyType MultiString -Force -Value @(
    "TRACODEX_CENTRAL_DOSSIER=$dossierCentral", "TRACODEX_CENTRAL_MOT_DE_PASSE=$(Lire central_cles)", "TRACODEX_CENTRAL_CONNEXION=$cnxApi") | Out-Null
# Sous Windows PowerShell 5.1, Get-Acl -LiteralPath ne trouve pas la clé d'un service (constaté sur win11-qarib) : API .NET
$k = [Microsoft.Win32.Registry]::LocalMachine.OpenSubKey('SYSTEM\CurrentControlSet\Services\Tracodex Central')
if ($k) { $k.GetAccessControl().Access | Select-Object IdentityReference, RegistryRights | Format-Table -AutoSize | Out-String; $k.Close() }

Etape "12.2 Démarrage (premier : création de jetons.cle), puis relance pour retirer le droit d'ajout"
& $installeur -Partie Api -DossierPublication "$E\Cloud" -DossierCentral $dossierCentral -Confirm:$false
"Code de sortie : $LASTEXITCODE"
Start-Sleep 10
"jetons.cle présent : $(Test-Path "$dossierCentral\jetons.cle")"
& $installeur -Partie Api -DossierPublication "$E\Cloud" -DossierCentral $dossierCentral -Confirm:$false
"Code de sortie : $LASTEXITCODE"
if ($LASTEXITCODE -ne 0) { throw "Démarrage de l'API centrale en échec" }

Etape "12.3 Portail (service « Tracodex Central Ecrans ») : certificat HTTPS d'essai, réglages, variables"
$dossierEcrans = "C:\PharmaCentral\Ecrans"; New-Item -ItemType Directory -Force $dossierEcrans | Out-Null
icacls $dossierEcrans /inheritance:r /grant:r "*S-1-5-32-544:(OI)(CI)F" "*S-1-5-18:(OI)(CI)F" | Out-Null
$pfxEcrans = "$dossierEcrans\ecrans.pfx"
if (-not (Test-Path $pfxEcrans)) {
    $c = New-SelfSignedCertificate -DnsName $adresse, "win11-central" -CertStoreLocation Cert:\LocalMachine\My -NotAfter (Get-Date).AddYears(1) -FriendlyName "Ecrans du central (essai)"
    Export-PfxCertificate -Cert $c -FilePath $pfxEcrans -Password (ConvertTo-SecureString (Lire phrase_ecrans) -AsPlainText -Force) | Out-Null
    Remove-Item "Cert:\LocalMachine\My\$($c.Thumbprint)"
}
& $installeur -Partie Ecrans -DossierPublication "$E\Ecrans" -DossierCentral $dossierCentral -SansDemarrage -Confirm:$false
$reglages = "C:\Program Files\Tracodex\Central\Ecrans\appsettings.Production.json"
$r = Get-Content $reglages -Raw | ConvertFrom-Json
$r | Add-Member -NotePropertyName Ecrans -NotePropertyValue ([pscustomobject]@{ Adresse = "0.0.0.0"; Port = 5094; ModeCodes = "reglage"; AdressePublique = "https://${adresse}:5094/" }) -Force
$r | Add-Member -NotePropertyName AllowedHosts -NotePropertyValue "127.0.0.1;localhost;$adresse" -Force
$r | Add-Member -NotePropertyName Kestrel -NotePropertyValue ([pscustomobject]@{ Certificates = [pscustomobject]@{ Default = [pscustomobject]@{ Path = $pfxEcrans } } }) -Force
[IO.File]::WriteAllText($reglages, ($r | ConvertTo-Json -Depth 6), (New-Object Text.UTF8Encoding $false))
Get-Content $reglages
New-ItemProperty -LiteralPath 'HKLM:\SYSTEM\CurrentControlSet\Services\Tracodex Central Ecrans' -Name Environment -PropertyType MultiString -Force -Value @(
    "TRACODEX_CENTRAL_DOSSIER=$dossierCentral", "TRACODEX_CENTRAL_ECRANS_CONNEXION=$cnxEcrans", "Kestrel__Certificates__Default__Password=$(Lire phrase_ecrans)") | Out-Null
& $installeur -Partie Ecrans -DossierPublication "$E\Ecrans" -DossierCentral $dossierCentral -Confirm:$false
"Code de sortie : $LASTEXITCODE"
if ($LASTEXITCODE -ne 0) { throw "Démarrage du portail en échec" }

Etape "Pare-feu : 5090 et 5094 ouverts au seul réseau privé hôte (192.168.56.0/24)"
foreach ($p in 5090, 5094) {
    $nom = "Tracodex Central essai $p"
    if (-not (Get-NetFirewallRule -DisplayName $nom -ErrorAction SilentlyContinue)) {
        New-NetFirewallRule -DisplayName $nom -Direction Inbound -Protocol TCP -LocalPort $p -RemoteAddress 192.168.56.0/24 -Profile Private -Action Allow | Out-Null }
    "$nom : règle présente"
}
"Écoute : $((Get-NetTCPConnection -State Listen | Where-Object LocalPort -in 5090, 5094, 5432 | ForEach-Object { "$($_.LocalAddress):$($_.LocalPort)" }) -join ', ')"

Etape "Journaux du central"
Get-ChildItem "C:\Logs\Tracodex\Central" -ErrorAction SilentlyContinue | Select-Object Name, Length | Format-Table -AutoSize | Out-String
Get-ChildItem "C:\Logs\Tracodex\Central\*.log" -ErrorAction SilentlyContinue | ForEach-Object { "--- $($_.Name)"; Get-Content $_.FullName -Tail 8 }

Remove-Item -Recurse -Force $S, "$dossierPg\pgpass.conf"
Etape "Fin : central prêt (secrets et pgpass effacés de la machine)"
