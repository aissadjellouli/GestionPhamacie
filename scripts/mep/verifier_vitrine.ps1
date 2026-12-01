<#
.SYNOPSIS
    Contrôle, en lecture seule, l'état du service vitrine « Tracodex Qarib » (Pharma.Vitrine) : port public et port d'ingestion.

.DESCRIPTION
    Lot M de Tracodex Qarib (2026-12-01). Ne modifie rien : aucune écriture, aucun redémarrage, aucune clé lue ni affichée.
      1. Port public : GET /api/v1/etat (état « ouverte », « fermee » ou « indisponible », date du dernier instantané, gardes à jour).
      2. Port d'ingestion (si -AdresseIngestion est donnée) : GET /sante (numéro du dernier instantané, âge, alerte).
         /sante exige le certificat client du serveur central, sauf si la vitrine a Ingestion:SanteSansCertificat à vrai.
         Avec -CertificatClient, le mot de passe du PFX est lu dans la variable d'environnement dont le NOM est donné par
         -NomVariablePfx (jamais en paramètre). Avec -EmpreinteServeur, le certificat TLS du port d'ingestion doit avoir cette
         empreinte SHA-256 ; sans elle, le certificat doit être reconnu par le système.
    Codes de sortie : 0 = tout va bien ; 1 = alerte (instantané absent, trop ancien, état inattendu) ; 2 = service injoignable.
    Sans -EtatAttendu, tous les états lus sont acceptés : « fermee » est l'état NORMAL tant que le service n'est pas ouvert au public
    (les deux verrous sont fermés par défaut, voir docs\vitrine-exploitation.md).
    Nécessite PowerShell 7 (pwsh). Ne tente aucune connexion hors des adresses données. Fonctionne sous Windows ou Linux.

.PARAMETER AdressePublique
    Adresse du port public (défaut : http://127.0.0.1:5096). Derrière le proxy inverse, donner l'adresse publique.

.PARAMETER AdresseIngestion
    Adresse du port d'ingestion (ex. https://127.0.0.1:5097). Facultatif : sans elle, seul le port public est contrôlé.

.PARAMETER CertificatClient
    Fichier PFX du certificat client du serveur central (pour /sante).

.PARAMETER NomVariablePfx
    NOM de la variable d'environnement qui porte le mot de passe du PFX (défaut : TRACODEX_VITRINE_CLIENT_MDP).

.PARAMETER EmpreinteServeur
    Empreinte SHA-256 (hexadécimal) attendue du certificat TLS du port d'ingestion.

.PARAMETER EtatAttendu
    « ouverte » ou « fermee » : toute autre valeur lue est une alerte. Sans ce paramètre, tout état est accepté.

.PARAMETER AgeMaxHeures
    Âge maximal toléré du dernier instantané (défaut : 2 heures, seuil d'alerte de la vitrine).

.EXAMPLE
    pwsh .\scripts\mep\verifier_vitrine.ps1
    pwsh .\scripts\mep\verifier_vitrine.ps1 -AdresseIngestion https://127.0.0.1:5097 -CertificatClient D:\cles\client-central.pfx -EmpreinteServeur <sha256> -EtatAttendu fermee
#>
#Requires -Version 7.0
[CmdletBinding()]
param(
    [string]$AdressePublique = "http://127.0.0.1:5096",
    [string]$AdresseIngestion = "",
    [string]$CertificatClient = "",
    [string]$NomVariablePfx = "TRACODEX_VITRINE_CLIENT_MDP",
    [string]$EmpreinteServeur = "",
    [ValidateSet("", "ouverte", "fermee")][string]$EtatAttendu = "",
    [int]$AgeMaxHeures = 2
)

$ErrorActionPreference = "Stop"

function Lire-Json([string]$Url, $Client) {
    try {
        $reponse = $Client.GetAsync($Url).GetAwaiter().GetResult()
        $corps = $reponse.Content.ReadAsStringAsync().GetAwaiter().GetResult()
        return [pscustomobject]@{ Statut = [int]$reponse.StatusCode; Json = ($corps | ConvertFrom-Json -ErrorAction SilentlyContinue) }
    }
    catch {
        return [pscustomobject]@{ Statut = 0; Json = $null; Erreur = $_.Exception.GetBaseException().Message }
    }
}

Add-Type -TypeDefinition @"
using System.Net.Http;
using System.Security.Cryptography;
public static class ValideurEmpreinteVitrine
{
    public static HttpClientHandler Creer(string attendue)
    {
        var h = new HttpClientHandler();
        h.ServerCertificateCustomValidationCallback = (m, c, ch, e) => c != null && c.GetCertHashString(HashAlgorithmName.SHA256) == attendue;
        return h;
    }
}
"@

function Nouveau-Client([string]$Certificat, [string]$NomVariable, [string]$Empreinte) {
    $handler = if ($Empreinte) { [ValideurEmpreinteVitrine]::Creer(($Empreinte -replace '[:\s]', '').ToUpperInvariant()) } else { [System.Net.Http.HttpClientHandler]::new() }
    if ($Certificat) {
        $mdp = [Environment]::GetEnvironmentVariable($NomVariable)
        if (-not $mdp) { throw "La variable d'environnement $NomVariable (mot de passe du PFX) est vide ou absente." }
        $handler.ClientCertificates.Add([System.Security.Cryptography.X509Certificates.X509CertificateLoader]::LoadPkcs12FromFile($Certificat, $mdp)) | Out-Null
    }
    $client = [System.Net.Http.HttpClient]::new($handler)
    $client.Timeout = [TimeSpan]::FromSeconds(15)
    return $client
}

$alerte = $false
$injoignable = $false

# 1. Port public
$public = Nouveau-Client "" "" ""
$etat = Lire-Json ($AdressePublique.TrimEnd('/') + "/api/v1/etat") $public
if ($etat.Statut -eq 0) {
    Write-Host "Port public : INJOIGNABLE ($($etat.Erreur))"
    $injoignable = $true
}
else {
    $j = $etat.Json
    Write-Host ("Port public : HTTP {0}, état « {1} », dernier instantané {2}, gardes à jour : {3}" -f $etat.Statut, $j.etat, $j.majLe, $j.gardesAJour)
    if ($etat.Statut -ne 200) { $alerte = $true }
    if ($j.etat -eq "indisponible") { Write-Host "  ALERTE : aucun instantané valide (le serveur central n'a rien envoyé, ou la signature est refusée)."; $alerte = $true }
    if ($EtatAttendu -and $j.etat -ne $EtatAttendu) { Write-Host "  ALERTE : état attendu « $EtatAttendu »."; $alerte = $true }
}

# 2. Port d'ingestion
if ($AdresseIngestion) {
    $ingestion = Nouveau-Client $CertificatClient $NomVariablePfx $EmpreinteServeur
    $sante = Lire-Json ($AdresseIngestion.TrimEnd('/') + "/sante") $ingestion
    if ($sante.Statut -eq 0) {
        Write-Host "Port d'ingestion : INJOIGNABLE ($($sante.Erreur))"
        $injoignable = $true
    }
    elseif ($sante.Statut -eq 401) {
        Write-Host "Port d'ingestion : HTTP 401 (certificat client absent ou non reconnu : voir -CertificatClient et Ingestion:EmpreintesClients)."
        $alerte = $true
    }
    else {
        $s = $sante.Json
        Write-Host ("Port d'ingestion : HTTP {0}, instantané n° {1}, âge {2} s, {3} officine(s), {4} garde(s), alerte : {5}" -f $sante.Statut, $s.numero, $s.ageSecondes, $s.officines, $s.gardes, $s.alerte)
        if ($s.alerte -eq $true) { Write-Host "  ALERTE : aucun instantané ou instantané de plus de 2 h."; $alerte = $true }
        if ($null -ne $s.ageSecondes -and $s.ageSecondes -gt ($AgeMaxHeures * 3600)) { Write-Host "  ALERTE : instantané de plus de $AgeMaxHeures h."; $alerte = $true }
    }
}

if ($injoignable) { exit 2 }
if ($alerte) { exit 1 }
Write-Host "Vitrine : rien à signaler."
exit 0
