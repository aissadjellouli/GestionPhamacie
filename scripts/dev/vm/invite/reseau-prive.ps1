# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS chaque VM par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Remise en état de la carte « privé hôte » après un redémarrage : Windows peut la repasser en profil Public (réseau non identifié), ce qui
# ferme les règles de pare-feu des services (profil Privé seul), ou lui donner une adresse 169.254 (§ 4). Adresse fixe selon le nom de la
# machine (même bloc que central.ps1 et poste.ps1), puis profil Privé.
$ErrorActionPreference = "Continue"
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
    Set-NetConnectionProfile -InterfaceIndex $_.InterfaceIndex -NetworkCategory Private; "Carte $($_.InterfaceAlias) : $($_.IPAddress), profil $((Get-NetConnectionProfile -InterfaceIndex $_.InterfaceIndex).NetworkCategory)" }
