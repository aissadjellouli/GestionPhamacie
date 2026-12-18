# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS win11 par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Reprise du serveur principal après l'arrêt du 2026-12-18 : le service, passé sous « NT SERVICE\Tracodex API », ne lisait pas
# secrets-serveur.dat (droits restreints posés par --definir-secret à l'étape 4.4, avant que le service existe ; passer-api-compte-service
# ne les élargit pas : icacls « (OI)(CI) /T » ne touche pas un fichier dont l'héritage est coupé). Contournement d'essai : les secrets
# sont réenregistrés avec --compte-service, option prévue par l'API.
# « Continue » : sous PowerShell 5.1, un outil qui écrit sur sa sortie d'erreur arrêterait tout le script avec « Stop » (code 33 de
# guestcontrol) ; chaque étape importante contrôle son code de sortie et s'arrête par throw
$ErrorActionPreference = "Continue"
$E = "C:\essai"; $S = "$E\secrets"
function Lire($n) { (Get-Content "$S\$n" -Raw).Trim() }
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
$racine = "C:\Program Files\Tracodex"; $api = "$racine\Api"; $exe = "$api\Tracodex.Api.exe"
$compte = "NT SERVICE\Tracodex API"
Set-Location $racine

Etape "4.4 (reprise) Secrets réenregistrés avec la lecture pour $compte"
(Lire jwt) | & $exe --definir-secret Jwt:Cle --compte-service $compte
"Host=localhost;Port=5432;Database=tracodex;Username=pharma_app;Password=$(Lire pharma_app)" | & $exe --definir-secret ConnectionStrings:Pharmacie --compte-service $compte
(Lire interserveurs) | & $exe --definir-secret InterServeurs:Cle --compte-service $compte
& $exe --verifier-secrets
icacls "C:\ProgramData\Tracodex\secrets-serveur.dat"

Etape "4.7 bis Clé de ce serveur (droit propre donné au compte du service)"
& $exe --creer-cle-serveur --autoriser-cle-serveur $compte
& $exe --empreinte-serveur

Etape "4.7 Compte du service et redémarrage"
"O`nO`nO" | powershell -ExecutionPolicy Bypass -File .\scripts\mep\passer-api-compte-service.ps1 -Redemarrer
"Code de sortie : $LASTEXITCODE"
Start-Sleep 15
Get-CimInstance Win32_Service -Filter "Name='Tracodex API'" | Select-Object State, StartMode, StartName | Format-Table -AutoSize | Out-String

Etape "Empreintes à transmettre (offre, 2e serveur)"
& $exe --empreinte-jeton

Etape "4.8 et 7.2 Contrôle de l'API et des écoutes"
try { "Santé http://localhost:5080/api/healthcheck : $((Invoke-WebRequest http://localhost:5080/api/healthcheck -UseBasicParsing -TimeoutSec 20).Content)" }
catch { "Santé : ÉCHEC $($_.Exception.Message)" }
netstat -ano | findstr /R ":5080 :5443"
"cle-integrite.dat : $(Test-Path 'C:\ProgramData\Tracodex\cle-integrite.dat')"
Get-Content "C:\Logs\Tracodex\Api\pharma-api-$(Get-Date -Format yyyyMMdd).log" -Tail 8

Remove-Item -Recurse -Force $S
Etape "Fin (secrets effacés de C:\essai)"
