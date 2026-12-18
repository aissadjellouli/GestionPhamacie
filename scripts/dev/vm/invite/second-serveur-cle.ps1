# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS win11-2 par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Parcours A, étape 4.7 bis, sur le 2e serveur : clé de ce serveur et empreinte à déclarer dans le code d'offre (le droit propre du
# compte du service sera donné quand l'API passera sous ce compte, comme sur win11).
$ErrorActionPreference = "Continue"
$exe = "C:\Program Files\Tracodex\Api\Tracodex.Api.exe"
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }

Etape "4.7 bis Clé de ce serveur"
& $exe --creer-cle-serveur
"Code de sortie : $LASTEXITCODE"
& $exe --empreinte-serveur
"Code de sortie : $LASTEXITCODE"
Etape "Fin"
