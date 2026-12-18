# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS win11 par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Parcours A, étapes 8.3 à 8.5 par l'API locale (http://localhost:5080) : réglages de la synchronisation (adresse du central d'essai),
# activation avec le code du central (secret code_activation_central, jamais affiché), puis état après deux minutes.
$ErrorActionPreference = "Continue"
$E = "C:\essai"; $S = "$E\secrets"
function Lire($n) { (Get-Content "$S\$n" -Raw).Trim() }
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
function Erreur($x) { "$($x.Exception.Message) $($x.ErrorDetails.Message)" }
$base = "http://localhost:5080"
$central = "https://192.168.56.12:5090"
$poste = @{ "X-Pharma-Poste" = "SERVEUR-ESSAI" }

Etape "Central joignable depuis le serveur de l'officine"
"192.168.56.12:5090 joignable : $((Test-NetConnection 192.168.56.12 -Port 5090 -WarningAction SilentlyContinue).TcpTestSucceeded)"

Etape "Connexion du titulaire"
$corps = @{ identifiant = "titulaire"; motDePasse = (Lire titulaire_officine) } | ConvertTo-Json
$r = Invoke-RestMethod -Method Post -Uri "$base/api/auth/connexion" -Headers $poste -ContentType "application/json" -Body $corps
$h = $poste + @{ Authorization = "Bearer $($r.jeton)" }
"Connecté."

Etape "8.3 Réglages de la synchronisation"
$e = Invoke-RestMethod -Uri "$base/api/admin/synchronisation" -Headers $h
"Avant : active=$($e.active) adresse=$($e.adresse) textes=$($e.textesLibres) medecins=$($e.envoyerMedecins)"
$reglages = @{ active = $true; adresse = $central; textesLibres = $e.textesLibres; envoyerMedecins = $e.envoyerMedecins } | ConvertTo-Json
try { Invoke-RestMethod -Method Put -Uri "$base/api/admin/synchronisation/reglages" -Headers $h -ContentType "application/json" -Body $reglages | Out-Null; "Réglages enregistrés." }
catch { "Réglages : ÉCHEC $(Erreur $_)" }

Etape "8.4 Activation (code du central, non affiché)"
try {
    $a = Invoke-RestMethod -Method Post -Uri "$base/api/admin/synchronisation/activation" -Headers $h -ContentType "application/json" -Body (@{ code = (Lire code_activation_central) } | ConvertTo-Json)
    "Activation : $($a | ConvertTo-Json -Compress -Depth 3)"
}
catch { "Activation : ÉCHEC $(Erreur $_)" }
Remove-Item -Recurse -Force $S

Etape "8.5 État après deux minutes"
Start-Sleep 120
$e = Invoke-RestMethod -Uri "$base/api/admin/synchronisation" -Headers $h
$e | Select-Object active, officineId, adresse, inscrite, inscriteLe, dernierEnvoiLe, dernierAccuseLe, dernierLot, dernierAccuse, lignesEnAttente,
    lotsEnAttente, echeanceCertificat, derniereErreur, derniereErreurLe, famillesEnvoyees, famillesVersion | Format-List | Out-String
if ($e.chargement) { "Chargement : $($e.chargement | ConvertTo-Json -Compress)" }
Get-ChildItem C:\Logs\Tracodex -Recurse -File -Filter *.log -ErrorAction SilentlyContinue | Sort-Object LastWriteTime -Descending | Select-Object -First 1 |
    ForEach-Object { "--- $($_.FullName)"; Get-Content $_.FullName -Tail 400 | Select-String -Pattern 'ynchro|central|Central' | Select-Object -Last 12 | ForEach-Object { "$_" } }
Etape "Fin"
