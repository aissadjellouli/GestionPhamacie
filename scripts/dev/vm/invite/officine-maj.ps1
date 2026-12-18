# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS win11 par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Mise à jour de l'API de l'officine (mise-en-production.md, « Mise à jour », étapes 3, 11 et 12) avec C:\essai\livraison\Api.
# Étape 4 (base) non rejouée : la livraison a les mêmes scripts SQL que celle qui a créé la base (dernier script 263).
$ErrorActionPreference = "Continue"
$E = "C:\essai"
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
$api = "C:\Program Files\Tracodex\Api"
$ancien = "C:\Program Files\Tracodex\Api_ancien_$(Get-Date -Format yyyyMMdd-HHmmss)"

Etape "3 Arrêt du service"
Stop-Service "Tracodex API" -Force
(Get-Service "Tracodex API").Status
# Le processus peut finir quelques secondes après l'arrêt du service : le dossier reste occupé (renommage refusé, constaté le 2026-12-18)
for ($i = 0; $i -lt 30 -and (Get-Process Tracodex.Api -ErrorAction SilentlyContinue); $i++) { Start-Sleep 1 }
"Processus de l'API encore présent : $([bool](Get-Process Tracodex.Api -ErrorAction SilentlyContinue))"
# Reste d'un essai précédent (copie partie dans Api\Api quand le renommage avait échoué)
if (Test-Path "$api\Api\Tracodex.Api.exe") { Remove-Item -Recurse -Force "$api\Api"; "Sous-dossier Api\Api d'un essai précédent retiré." }

Etape "11 Remplacement des fichiers de l'API (ancien dossier gardé : $ancien)"
for ($i = 0; $i -lt 10; $i++) {
    try { Rename-Item $api $ancien -ErrorAction Stop; break } catch { Start-Sleep 3 }
}
if (Test-Path $api) { Start-Service "Tracodex API"; throw "Renommage de $api refusé (dossier occupé) : service relancé sur l'ancienne version" }
Copy-Item -Recurse "$E\livraison\Api" $api
$nouveaux = @(Get-ChildItem $api -Recurse -File | ForEach-Object { $_.FullName.Substring($api.Length) })
$absents = @(Get-ChildItem $ancien -Recurse -File | ForEach-Object { $_.FullName.Substring($ancien.Length) } | Where-Object { $_ -notin $nouveaux })
"Fichiers de l'ancien dossier absents du nouveau : $($absents.Count)"
foreach ($f in $absents) {
    if ($f -like "\appsettings*.json") { Copy-Item "$ancien$f" "$api$f"; "  recopié : $f" } else { "  laissé : $f" }
}
icacls $api | Select-Object -First 6

Etape "12 Démarrage et contrôle"
Start-Service "Tracodex API"
Start-Sleep 15
(Get-Service "Tracodex API").Status
try { "healthcheck : $((Invoke-WebRequest http://localhost:5080/api/healthcheck -UseBasicParsing).StatusCode)" } catch { "healthcheck : ÉCHEC $($_.Exception.Message)" }
Get-Content (Get-ChildItem C:\Logs\Tracodex\Api -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName -Tail 6
Remove-Item -Recurse -Force "$E\livraison" -ErrorAction SilentlyContinue
Etape "Fin"
