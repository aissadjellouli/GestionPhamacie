<#
.SYNOPSIS
    Contrôle, en lecture seule, que le service patient Tracodex Qarib (Pharma.Patient) répond et qu'il est FERMÉ au public (ou ouvert, si on l'attend).

.DESCRIPTION
    Procédure d'installation (docs\mise-en-production.md, parcours E, étape 12.4, et parcours G). Ne modifie rien : deux requêtes GET, aucune écriture,
    aucun redémarrage, aucune clé ni variable lue.
      1. GET /sante : « {"etat":"ok"} » (200) si le service et sa base répondent ; 503 si la base ne répond pas.
      2. GET /api/patient/v1/controle-installation : tant que le verrou Patient:Ouvert est faux (valeur livrée), le service répond 503 avec le code
         « service_ferme » à TOUTE route de l'API patient (constaté dans src\Pharma.Patient\ServeurPatient.cs). Une autre réponse veut dire que le
         verrou est ouvert (ou que l'adresse n'est pas celle du service patient).
    Le second verrou (Patient:Demandes:Ouvertes, premières demandes de la version légère) n'est pas contrôlé ici : il ne joue que si le premier est ouvert.
    Codes de sortie : 0 = conforme ; 1 = alerte (état différent de l'attendu, ou base du service injoignable) ; 2 = service injoignable.
    PowerShell 5.1 ou 7, Windows ou Linux. Non livré en officine (machine du service patient, chez l'éditeur).

.PARAMETER Adresse
    Adresse du port public du service patient, sans chemin (défaut : http://127.0.0.1:5098, valeur livrée de Patient:Public). Derrière le proxy
    inverse, l'adresse publique (https://…) convient aussi.

.PARAMETER EtatAttendu
    « ferme » (défaut : état normal tant que l'ouverture au public n'est pas décidée) ou « ouvert ».

.PARAMETER DelaiSecondes
    Délai d'attente de chaque requête (défaut : 10 secondes).

.EXAMPLE
    .\scripts\mep\verifier_service_patient.ps1
    Service patient local, fermé attendu.

.EXAMPLE
    .\scripts\mep\verifier_service_patient.ps1 -Adresse https://<nom public> -EtatAttendu ferme
#>
[CmdletBinding()]
param(
    [string]$Adresse = "http://127.0.0.1:5098",
    [ValidateSet("ferme", "ouvert")][string]$EtatAttendu = "ferme",
    [ValidateRange(1, 120)][int]$DelaiSecondes = 10
)

$ErrorActionPreference = "Stop"
Add-Type -AssemblyName System.Net.Http

function Get-Reponse([System.Net.Http.HttpClient]$Client, [string]$Url) {
    try {
        $reponse = $Client.GetAsync($Url).GetAwaiter().GetResult()
        $corps = $reponse.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        $json = $null
        try { $json = $corps | ConvertFrom-Json } catch { $json = $null }
        return [pscustomobject]@{ Statut = [int]$reponse.StatusCode; Json = $json; Erreur = "" }
    }
    catch {
        return [pscustomobject]@{ Statut = 0; Json = $null; Erreur = $_.Exception.GetBaseException().Message }
    }
}

$base = $Adresse.TrimEnd('/')
$client = New-Object System.Net.Http.HttpClient
$client.Timeout = [TimeSpan]::FromSeconds($DelaiSecondes)
try {
    $sante = Get-Reponse $client "$base/sante"
    $api = Get-Reponse $client "$base/api/patient/v1/controle-installation"
}
finally { $client.Dispose() }

if ($sante.Statut -eq 0 -and $api.Statut -eq 0) {
    Write-Host "[INJOIGNABLE] Service patient injoignable à $base : $($sante.Erreur)" -ForegroundColor Red
    exit 2
}

$code = 0
if ($sante.Statut -eq 200 -and $sante.Json -and $sante.Json.etat -eq "ok") {
    Write-Host "[OK] /sante : service et base du service patient répondent." -ForegroundColor Green
}
else {
    Write-Host "[ALERTE] /sante : réponse $($sante.Statut) (200 et « etat: ok » attendus) : la base du service patient ne répond pas, ou l'adresse n'est pas celle du service patient." -ForegroundColor Yellow
    $code = 1
}

$codeLu = if ($api.Json -and $api.Json.code) { [string]$api.Json.code } else { "" }
$ferme = ($api.Statut -eq 503 -and $codeLu -eq "service_ferme")
$etatLu = if ($ferme) { "ferme" } else { "ouvert ou inattendu (réponse $($api.Statut)$(if ($codeLu) { ", code $codeLu" }))" }
if (($EtatAttendu -eq "ferme" -and $ferme) -or ($EtatAttendu -eq "ouvert" -and -not $ferme -and $api.Statut -ne 0)) {
    Write-Host "[OK] API patient : état $etatLu, attendu $EtatAttendu." -ForegroundColor Green
}
else {
    Write-Host "[ALERTE] API patient : état $etatLu, attendu $EtatAttendu. Verrou Patient:Ouvert à contrôler dans la configuration du service." -ForegroundColor Yellow
    $code = 1
}

if ($code -eq 0) { Write-Host "Rien à signaler." -ForegroundColor Green }
exit $code
