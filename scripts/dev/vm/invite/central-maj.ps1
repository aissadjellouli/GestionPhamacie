# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS win11-central par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md).
# Mise à jour de l'API centrale (parcours E, étape 10) avec une nouvelle publication copiée dans C:\essai\Cloud-2, par l'installeur
# du dépôt (mise à jour du service existant : arrêt, copie, démarrage, contrôle). Aucun secret : les variables du service restent.
$ErrorActionPreference = "Continue"
$E = "C:\essai"
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }

Etape "10 Mise à jour de l'API centrale"
& "$E\depot\scripts\mep\installer_central_services.ps1" -Partie Api -DossierPublication "$E\Cloud-2" -DossierCentral "C:\PharmaCentral\Autorite" -Confirm:$false
"Code de sortie : $LASTEXITCODE"
if ($LASTEXITCODE -ne 0) { throw "Mise à jour de l'API centrale en échec" }

Etape "Contrôle : autorité publiée sur la route publique"
Start-Sleep 5
[Net.ServicePointManager]::ServerCertificateValidationCallback = { $true }
try {
    $pem = (Invoke-WebRequest -UseBasicParsing "https://192.168.56.12:5090/api/v1/autorite").Content
    $publie = [Security.Cryptography.X509Certificates.X509Certificate2]::new([Text.Encoding]::ASCII.GetBytes($pem))
    $fichier = [Security.Cryptography.X509Certificates.X509Certificate2]::new("C:\PharmaCentral\Autorite\autorite.crt")
    "Autorité publiée = autorite.crt : $($publie.Thumbprint -eq $fichier.Thumbprint)"
}
catch { "Route de l'autorité : ÉCHEC $($_.Exception.Message)" }
finally { [Net.ServicePointManager]::ServerCertificateValidationCallback = $null }
Get-Service "Tracodex Central" | Select-Object Name, Status | Format-Table -AutoSize | Out-String
Remove-Item -Recurse -Force "$E\code-activation.txt" -ErrorAction SilentlyContinue
Etape "Fin"
