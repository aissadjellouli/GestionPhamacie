# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS win11 par scripts\dev\vm\lancer_dans_vm.ps1 -Secrets titulaire_officine
# (docs\essai-machines-virtuelles.md). Parcours A, étape 13.0 : NIF d'essai saisi dans Administration › Langue et pharmacie (un code d'offre
# est lié au code de l'officine et au NIF), puis relevé de Mon offre (code de l'officine, NIF, empreinte) pour la signature par l'éditeur.
$ErrorActionPreference = "Continue"
$S = "C:\essai\secrets"
$base = "http://localhost:5080"
$poste = @{ "X-Pharma-Poste" = "SERVEUR-ESSAI" }
$nif = "000016000000000"
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
try {
    $corps = @{ identifiant = "titulaire"; motDePasse = (Get-Content "$S\titulaire_officine" -Raw).Trim() } | ConvertTo-Json
    $r = Invoke-RestMethod -Method Post -Uri "$base/api/auth/connexion" -Headers $poste -ContentType "application/json" -Body $corps
    $h = $poste + @{ Authorization = "Bearer $($r.jeton)" }

    Etape "Identité de la pharmacie (NIF $nif)"
    $p = Invoke-RestMethod -Uri "$base/api/pharmacie" -Headers $h
    $p.nif = $nif
    Invoke-RestMethod -Method Put -Uri "$base/api/admin/pharmacie" -Headers $h -ContentType "application/json; charset=utf-8" `
        -Body ([Text.Encoding]::UTF8.GetBytes(($p | ConvertTo-Json))) | Out-Null
    "NIF relu : $((Invoke-RestMethod -Uri "$base/api/pharmacie" -Headers $h).nif)"

    Etape "Mon offre"
    $o = Invoke-RestMethod -Uri "$base/api/offre" -Headers $h
    "État : $($o.etat) ; officine : $($o.officine) ; NIF : $($o.nif) ; postes : $($o.postes)"
    $o.PSObject.Properties | Where-Object { $_.Name -like "*mpreinte*" } | ForEach-Object { "$($_.Name) : $($_.Value)" }
}
catch { "ÉCHEC : $($_.Exception.Message) $($_.ErrorDetails.Message)" }
finally { Remove-Item -Recurse -Force $S -ErrorAction SilentlyContinue }
Etape "Fin"
