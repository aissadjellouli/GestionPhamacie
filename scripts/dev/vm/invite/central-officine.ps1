# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS win11-central par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Parcours A, étape 8.1 : création de l'officine d'essai sur le central et code d'activation du serveur principal (usage unique, 24 h).
# Le code n'est jamais écrit dans le journal : il va dans C:\essai\code-activation.txt, rapatrié dans les secrets de l'essai puis effacé.
$ErrorActionPreference = "Continue"
$E = "C:\essai"; $S = "$E\secrets"
function Lire($n) { (Get-Content "$S\$n" -Raw).Trim() }
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
$base = "tracodex_central"
$cloud = "C:\Program Files\Tracodex\Central\Api\Pharma.Cloud.Api.exe"

Etape "Variables de la session d'administration (jamais en variable machine)"
$env:TRACODEX_CENTRAL_DOSSIER = "C:\PharmaCentral\Autorite"
$env:TRACODEX_CENTRAL_MOT_DE_PASSE = Lire central_cles
$env:TRACODEX_CENTRAL_CONNEXION = "Host=localhost;Port=5432;Database=$base;Username=pharma_cloud_api;Password=$(Lire cloud_api)"
$env:TRACODEX_CENTRAL_ADMIN_CONNEXION = "Host=localhost;Port=5432;Database=$base;Username=central_proprietaire;Password=$(Lire central_proprietaire)"

Etape "8.1 Création de l'officine d'essai"
$sortie = @(& $cloud --creer-officine "Pharmacie d'essai (machines virtuelles)" 2>&1 | ForEach-Object { "$_" })
"Code de sortie : $LASTEXITCODE"
$i = [Array]::FindIndex([string[]]$sortie, [Predicate[string]] { param($l) $l -like "Code d'activation du serveur*" })
for ($j = 0; $j -lt $sortie.Count; $j++) { if ($j -ne $i + 1 -or $i -lt 0) { $sortie[$j] } else { "(code écrit dans C:\essai\code-activation.txt, non affiché)" } }
if ($i -ge 0) { [IO.File]::WriteAllText("$E\code-activation.txt", $sortie[$i + 1].Trim()) } else { throw "Code d'activation absent de la sortie" }

Remove-Item -Recurse -Force $S
Etape "Fin"
