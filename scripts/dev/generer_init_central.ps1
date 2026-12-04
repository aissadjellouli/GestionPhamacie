<#
.SYNOPSIS
    Régénère l'init du serveur central (database\init\cloud\02_schema_central.sql) à partir d'un rejeu des scripts database\migration\cloud 001 au dernier.

.DESCRIPTION
    Outil de développement (jamais en officine ni sur un serveur de production). À lancer après chaque nouveau script central.
      1. crée une base jetable « pharma_cloud_init_gen_… » sur le serveur PostgreSQL de développement ;
      2. y passe les scripts database\migration\cloud\NNN_*.sql dans l'ordre (comme 00_creer_base_centrale.ps1 -SansInit) ;
      3. pg_dump --no-owner (structure, droits et données de référence), SANS les partitions mensuelles de lot_recu, les partitions journalières de reseau_consultation_detail ni les clés secrètes vitrine_cle_id_public et patient_cle_code (propres
         à chaque installation : 03_complements_central.sql) ;
      4. écrit 02_schema_central.sql (en-tête, garde « base déjà remplie », dump) puis supprime la base jetable.
    Le test InitCentralEquivalentScriptsTests (Pharma.Cloud.Tests) vérifie que l'init donne la même base que le rejeu des scripts.

    Rôles : pg_dump ne crée pas les rôles ; database\init\cloud\01_roles_central.sql les crée avant 02_schema_central.sql.
    Connexion : variable PHARMA_TEST_CNX (chaîne Npgsql : Host, Port, Username, Password), sinon paramètres ci-dessous et mot de passe saisi.

.EXAMPLE
    .\scripts\dev\generer_init_central.ps1
#>
[CmdletBinding()]
param(
    [string]$Hote = "localhost",
    [int]$Port = 5432,
    [string]$Compte = "postgres",
    [string]$DossierPg
)
$ErrorActionPreference = "Stop"
$racine = (Resolve-Path (Join-Path $PSScriptRoot "..\..")).Path
$dossierCloud = Join-Path $racine "database\migration\cloud"
$dossierInit = Join-Path $racine "database\init\cloud"

if ($env:PHARMA_TEST_CNX) {
    $parts = @{}
    foreach ($p in $env:PHARMA_TEST_CNX.Split(';')) { $kv = $p.Split('=', 2); if ($kv.Count -eq 2) { $parts[$kv[0].Trim().ToLowerInvariant()] = $kv[1].Trim() } }
    if ($parts['host']) { $Hote = $parts['host'] }
    if ($parts['port']) { $Port = [int]$parts['port'] }
    if ($parts['username']) { $Compte = $parts['username'] }
    if ($parts['password']) { $env:PGPASSWORD = $parts['password'] }
}
if (-not $env:PGPASSWORD) {
    $s = Read-Host -AsSecureString "Mot de passe PostgreSQL de $Compte"
    $env:PGPASSWORD = [Runtime.InteropServices.Marshal]::PtrToStringAuto([Runtime.InteropServices.Marshal]::SecureStringToBSTR($s))
}
if (-not $DossierPg) {
    $DossierPg = Get-ChildItem (Join-Path $env:ProgramFiles "PostgreSQL") -Directory | Sort-Object { [int]($_.Name -replace '\D', '0') } -Descending |
        ForEach-Object { Join-Path $_.FullName "bin" } | Where-Object { Test-Path (Join-Path $_ "pg_dump.exe") } | Select-Object -First 1
}
$psql = Join-Path $DossierPg "psql.exe"
$pgDump = Join-Path $DossierPg "pg_dump.exe"
$env:PGCLIENTENCODING = "UTF8"
$env:PGOPTIONS = "-c client_min_messages=warning"

$scripts = @(Get-ChildItem -LiteralPath $dossierCloud -File -Filter "*.sql" | Where-Object { $_.Name -match '^\d{3}_' } | Sort-Object Name)
for ($i = 0; $i -lt $scripts.Count; $i++) {
    if ([int]$scripts[$i].Name.Substring(0, 3) -ne ($i + 1)) { throw "Suite des scripts cloud interrompue : « $($scripts[$i].Name) »." }
}
$dernier = $scripts[-1].Name.Substring(0, 3)
$base = "pharma_cloud_init_gen_" + [guid]::NewGuid().ToString("N").Substring(0, 8)
$commun = @("--no-password", "--host=$Hote", "--port=$Port", "--username=$Compte")

& $psql @commun --dbname=postgres -v ON_ERROR_STOP=1 -q -c "CREATE DATABASE $base ENCODING 'UTF8' TEMPLATE template0"
if ($LASTEXITCODE -ne 0) { throw "Création de la base jetable impossible." }
try {
    foreach ($s in $scripts) {
        & $psql @commun --dbname=$base -v ON_ERROR_STOP=1 -q -f $s.FullName | Out-Null
        if ($LASTEXITCODE -ne 0) { throw "Le script $($s.Name) a échoué." }
    }
    $dump = Join-Path ([IO.Path]::GetTempPath()) "$base.sql"
    & $pgDump @commun --dbname=$base --no-owner --enable-row-security --exclude-table='public.lot_recu_[0-9]*' --exclude-table='public.reseau_consultation_detail_j[0-9]*' --exclude-table-data='public.vitrine_cle_id_public' --exclude-table-data='public.patient_cle_code' --file=$dump
    if ($LASTEXITCODE -ne 0) { throw "pg_dump a échoué." }

    $entete = @"
-- =====================================================================
-- Pharma Officine : CRÉATION COMPLÈTE DE LA BASE CENTRALE (installation neuve)
--
-- Équivaut aux scripts database/migration/cloud/001 à $dernier appliqués dans l'ordre (vérifié par le test
-- InitCentralEquivalentScriptsTests : même structure, mêmes droits, mêmes données de référence). Pour une base centrale déjà
-- installée, rejouer les scripts database/migration/cloud numérotés à partir du premier non passé, jamais ce fichier.
--
-- Base vide uniquement. S'arrête sans rien faire si la base contient déjà le schéma central.
-- Ordre (00_creer_base_centrale.ps1) : 01_roles_central.sql, 02_schema_central.sql, 03_complements_central.sql, avec le compte propriétaire.
--
-- Fichier produit par scripts/dev/generer_init_central.ps1 (pg_dump --no-owner d'une base construite par les scripts 001 à $dernier,
-- partitions mensuelles de lot_recu et journalières de reseau_consultation_detail, clés vitrine_cle_id_public et patient_cle_code exclues) ; à régénérer à chaque nouveau script central. Ne pas modifier à la main.
-- =====================================================================

SELECT to_regclass('public.officine') IS NOT NULL AS schema_deja_present \gset
\if :schema_deja_present
    \echo 'La base contient déjà le schéma central : rien n''est fait. Base existante : passer les scripts database/migration/cloud manquants.'
    \quit
\endif

"@
    $corps = [IO.File]::ReadAllText($dump, [Text.Encoding]::UTF8)
    # Lignes « \restrict <jeton> » / « \unrestrict <jeton> » de pg_dump 18 : jeton aléatoire, retiré pour un fichier stable d'une génération à l'autre
    $corps = [regex]::Replace($corps, '(?m)^\\(un)?restrict \S+\r?\n', '')
    $sortie = Join-Path $dossierInit "02_schema_central.sql"
    [IO.File]::WriteAllText($sortie, (($entete + $corps) -replace "`r`n", "`n"), (New-Object Text.UTF8Encoding $false))
    Remove-Item $dump
    Write-Host "OK : $sortie (scripts 001 à $dernier)."
}
finally {
    & $psql @commun --dbname=postgres -q -c "DROP DATABASE IF EXISTS $base" | Out-Null
}
