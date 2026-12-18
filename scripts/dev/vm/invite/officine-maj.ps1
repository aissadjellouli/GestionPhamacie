# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS win11 par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Mise à jour de l'API de l'officine (mise-en-production.md, « Mise à jour », étapes 3, 11 et 12) avec C:\essai\livraison\Api.
# Étape 4 (base) non rejouée : refusé plus bas si les scripts SQL de la livraison diffèrent de ceux installés.
# Livraison signée (manifeste) : l'API contrôle au démarrage Api ET scripts contre le manifeste posé à côté (C:\Program Files\Tracodex) ;
# les trois sont donc remplacés ensemble, puis contrôlés et protégés par scripts\verifier_livraison.ps1 (étape 4.2).
$ErrorActionPreference = "Continue"
$E = "C:\essai"
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
$racine = "C:\Program Files\Tracodex"
$api = "$racine\Api"
$horodatage = Get-Date -Format yyyyMMdd-HHmmss
$ancien = "$racine\Api_ancien_$horodatage"

Etape "Contrôle préalable : scripts SQL de la livraison identiques à ceux installés"
function Get-EmpreintesSql($d) { Get-ChildItem $d -Recurse -File -Filter *.sql | ForEach-Object { "$($_.FullName.Substring($d.Length)) $((Get-FileHash $_.FullName -Algorithm SHA256).Hash)" } | Sort-Object }
$diff = @(Compare-Object @(Get-EmpreintesSql "$api\database") @(Get-EmpreintesSql "$E\livraison\Api\database"))
if ($diff.Count -gt 0) { $diff | Select-Object -First 5 | ForEach-Object { "  $($_.SideIndicator) $($_.InputObject)" }; throw "Scripts SQL différents ($($diff.Count) écart(s)) : la base doit d'abord être mise à jour (étape 4, mettre_a_jour_base_officine.ps1). Rien n'a été touché." }
"Scripts SQL identiques : étape 4 (base) inutile."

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
    # Configuration écrite sur le PC (jamais celle de développement)
    if ($f -like "\appsettings*.json" -and $f -notlike "*Development*") { Copy-Item "$ancien$f" "$api$f"; "  recopié : $f" } else { "  laissé : $f" }
}

Etape "11 bis Scripts et manifeste signé de la livraison (anciens gardés : *_ancien_$horodatage)"
if (Test-Path "$E\livraison\scripts") {
    if (Test-Path "$racine\scripts") { Rename-Item "$racine\scripts" "scripts_ancien_$horodatage" }
    Copy-Item -Recurse "$E\livraison\scripts" "$racine\scripts"
    "Scripts remplacés : $((Get-ChildItem "$racine\scripts" -Recurse -File -Filter *.ps1).Count) fichier(s) .ps1"
}
foreach ($n in "manifeste-livraison.json", "manifeste-livraison.sig") {
    if (Test-Path "$racine\$n") { Rename-Item "$racine\$n" "$n.ancien_$horodatage" }
    if (Test-Path "$E\livraison\$n") { Copy-Item "$E\livraison\$n" "$racine\$n"; "Copié : $n" } else { "Livraison sans $n (livraison d'essai sans manifeste)" }
}
if (Test-Path "$racine\manifeste-livraison.json") {
    Push-Location $racine
    "--- verifier_livraison.ps1"
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verifier_livraison.ps1 2>&1 | ForEach-Object { "  $_" }
    "--- verifier_livraison.ps1 -Proteger"
    powershell -NoProfile -ExecutionPolicy Bypass -File .\scripts\verifier_livraison.ps1 -Proteger 2>&1 | ForEach-Object { "  $_" }
    Pop-Location
}
icacls $api | Select-Object -First 6

Etape "12 Démarrage et contrôle"
Start-Service "Tracodex API"
Start-Sleep 15
(Get-Service "Tracodex API").Status
try { "healthcheck : $((Invoke-WebRequest http://localhost:5080/api/healthcheck -UseBasicParsing).StatusCode)" } catch { "healthcheck : ÉCHEC $($_.Exception.Message)" }
$journal = (Get-ChildItem C:\Logs\Tracodex\Api -File | Sort-Object LastWriteTime -Descending | Select-Object -First 1).FullName
Get-Content $journal -Tail 6
"--- Contrôle de la livraison au démarrage (journal)"
Select-String -Path $journal -Pattern "Livraison :|Démarrage refusé" | Select-Object -Last 3 | ForEach-Object { "  $($_.Line)" }
Remove-Item -Recurse -Force "$E\livraison" -ErrorAction SilentlyContinue
Etape "Fin"
