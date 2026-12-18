# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS une machine d'essai par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Installation d'essai d'un poste de caisse (win11-poste1, win11-poste2), d'après mise-en-production.md, parcours A, étapes 5.1 à 5.6.
# Le nom du poste vient de l'adresse « privé hôte » de la machine (.13 : Caisse 1, .14 : Caisse 2).
# Fichiers attendus dans C:\essai : livraison\Poste, autorite-pharmacie.crt, empreinte-autorite-pharmacie.txt.
# « Continue » : sous PowerShell 5.1, un outil qui écrit sur sa sortie d'erreur arrêterait tout le script avec « Stop » (code 33 de
# guestcontrol) ; chaque étape importante contrôle son code de sortie et s'arrête par throw
$ErrorActionPreference = "Continue"
$E = "C:\essai"
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
$serveur = "192.168.56.10"; $secours = "192.168.56.11"
$noms = @{ "192.168.56.13" = "Caisse 1"; "192.168.56.14" = "Caisse 2" }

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
$ip = (Get-NetIPAddress -AddressFamily IPv4 | Where-Object IPAddress -like '192.168.56.*' | Select-Object -First 1)
if (-not $ip) { throw "Aucune adresse 192.168.56.x : carte privé hôte absente" }
Set-NetConnectionProfile -InterfaceIndex $ip.InterfaceIndex -NetworkCategory Private
"Carte $($ip.InterfaceAlias) : $($ip.IPAddress), profil Privé"
$poste = $noms[$ip.IPAddress]
if (-not $poste) { throw "Adresse $($ip.IPAddress) inattendue pour un poste (attendu .13 ou .14)" }
Set-TimeZone -Id "W. Central Africa Standard Time"; (Get-TimeZone).DisplayName
powercfg /change standby-timeout-ac 0

Etape "5.1 Navigateur intégré (WebView2, version minimale 135.0.3179.45)"
$cles = "HKLM:\SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
        "HKLM:\SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
$version = $cles | Where-Object { Test-Path $_ } | ForEach-Object { (Get-ItemProperty $_).pv } | Select-Object -First 1
if ($version) { "WebView2 $version : $(if ([version]$version -ge [version]'135.0.3179.45') { 'suffisant' } else { 'TROP ANCIEN' })" }
else { "WebView2 absent : à installer avant d'ouvrir le poste" }

Etape "5.3 Autorité de la pharmacie : contrôle de l'empreinte"
$calculee = (Get-FileHash "$E\autorite-pharmacie.crt" -Algorithm SHA256).Hash
$attendue = ((Get-Content "$E\empreinte-autorite-pharmacie.txt")[2]) -replace '[^0-9A-Fa-f]', ''
"Calculée : $calculee"; "Attendue : $attendue"
if ($calculee -ne $attendue) { throw "Empreinte différente : autorité non installée" }

Etape "5.4 Autorité dans les racines de confiance de l'ordinateur"
certutil -addstore -f Root "$E\autorite-pharmacie.crt" | Select-Object -Last 1
Get-ChildItem Cert:\LocalMachine\Root | Where-Object { $_.Subject -eq "CN=PharmaOfficine Autorite pharmacie" } | Select-Object Subject, NotAfter | Format-Table -AutoSize | Out-String
Remove-Item "$E\autorite-pharmacie.crt"

Etape "5.5 Programme du poste et raccourci"
$dossier = "C:\Program Files\Tracodex\Poste"
New-Item -ItemType Directory -Force $dossier | Out-Null
Copy-Item -Recurse -Force "$E\livraison\Poste\*" $dossier
$exe = Get-ChildItem $dossier -Filter "Tracodex.exe" | Select-Object -First 1
if (-not $exe) { throw "Tracodex.exe absent de la livraison" }
$raccourci = (New-Object -ComObject WScript.Shell).CreateShortcut("C:\Users\Public\Desktop\Tracodex Officine.lnk")
$raccourci.TargetPath = $exe.FullName; $raccourci.WorkingDirectory = $dossier; $raccourci.Save()
"Programme : $($exe.FullName) ; raccourci sur le bureau commun"

Etape "5.6 Variables du poste"
[Environment]::SetEnvironmentVariable("TRACODEX_API", "https://${serveur}:5443/", "Machine")
[Environment]::SetEnvironmentVariable("TRACODEX_POSTE", $poste, "Machine")
"TRACODEX_API = $([Environment]::GetEnvironmentVariable('TRACODEX_API', 'Machine'))"
"TRACODEX_POSTE = $([Environment]::GetEnvironmentVariable('TRACODEX_POSTE', 'Machine'))"

Etape "Câblage vu du poste"
foreach ($c in @(@($serveur, 5443), @($serveur, 5080), @($serveur, 5432), @($secours, 5443))) {
    $ok = Test-NetConnection $c[0] -Port $c[1] -InformationLevel Quiet -WarningAction SilentlyContinue
    "$($c[0]):$($c[1]) joignable : $ok"
}
# PowerShell 5.1 ne propose pas TLS 1.2 par défaut (le programme du poste, en .NET 10, n'est pas concerné)
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
try {
    $r = Invoke-WebRequest -UseBasicParsing "https://${serveur}:5443/api/healthcheck" -TimeoutSec 15
    "HTTPS https://${serveur}:5443/api/healthcheck : $($r.StatusCode), certificat accepté sans avertissement"
}
catch { "HTTPS https://${serveur}:5443/api/healthcheck : ÉCHEC $($_.Exception.Message)" }

Remove-Item -Recurse -Force "$E\livraison" -ErrorAction SilentlyContinue
Etape "Fin : poste $poste prêt"
