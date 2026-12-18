# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS win11 par scripts\dev\vm\lancer_dans_vm.ps1 -Secrets pg_postgres
# (docs\essai-machines-virtuelles.md). Remise à zéro de la base de l'officine d'essai entre deux essais de reprise de données :
#   -Sauver     : une seule fois, AVANT la première reprise (offre et super admin déjà en place) : C:\essai\reprise-etat\avant-reprise.dump
#   -Restaurer  : après chaque reprise : service arrêté, base « tracodex » remise exactement dans l'état sauvé (données reprises, schéma import,
#                 rapports et journaux de la reprise compris), service redémarré, contrôle /api/healthcheck.
# Hors base, rien n'est touché (super-admin.dat, clés, date plancher de l'offre). La synchronisation avec le central revient elle aussi à
# l'état sauvé : à éviter si des lots sont partis vers le central depuis la sauvegarde.
param([switch]$Sauver, [switch]$Restaurer)
$ErrorActionPreference = "Continue"
$bin = "C:\Program Files\PostgreSQL\18\bin"
$dossier = "C:\essai\reprise-etat"; $dump = "$dossier\avant-reprise.dump"
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
try {
    $env:PGPASSWORD = (Get-Content "C:\essai\secrets\pg_postgres" -Raw).Trim()
    if ($Sauver -eq $Restaurer) { throw "Choisir -Sauver ou -Restaurer" }
    if ($Sauver) {
        Etape "Sauvegarde de la base tracodex avant reprise"
        if (Test-Path $dump) { throw "Sauvegarde déjà présente ($dump) : la supprimer à la main pour en refaire une" }
        New-Item -ItemType Directory -Force $dossier | Out-Null
        & "$bin\pg_dump.exe" -h localhost -U postgres -Fc -f $dump tracodex
        if ($LASTEXITCODE -ne 0) { throw "pg_dump : code $LASTEXITCODE" }
        $n = (& "$bin\pg_restore.exe" --list $dump | Measure-Object).Count
        "Sauvegarde : $dump ($([math]::Round((Get-Item $dump).Length / 1MB, 1)) Mo, $n entrées relues)"
    }
    else {
        if (-not (Test-Path $dump)) { throw "Aucune sauvegarde : lancer d'abord avec -Sauver" }
        Etape "Arrêt du service"
        Stop-Service "Tracodex API" -Force; (Get-Service "Tracodex API").Status
        & "$bin\psql.exe" -h localhost -U postgres -d postgres -tAc "SELECT count(pg_terminate_backend(pid)) FROM pg_stat_activity WHERE datname = 'tracodex' AND pid <> pg_backend_pid()" | ForEach-Object { "Connexions fermées : $_" }
        Etape "Restauration de l'état avant reprise"
        & "$bin\pg_restore.exe" -h localhost -U postgres -d tracodex --clean --if-exists --single-transaction --exit-on-error $dump
        if ($LASTEXITCODE -ne 0) { throw "pg_restore : code $LASTEXITCODE (base inchangée : transaction annulée)" }
        "Restaurée."
        & "$bin\psql.exe" -h localhost -U postgres -d tracodex -tAc "SELECT 'Tables du schéma import : ' || count(*) FROM information_schema.tables WHERE table_schema = 'import'"
    }
}
catch { "ÉCHEC : $($_.Exception.Message)" }
finally {
    Remove-Item Env:\PGPASSWORD -ErrorAction SilentlyContinue
    if ($Restaurer) {
        Etape "Redémarrage du service"
        Start-Service "Tracodex API"; Start-Sleep 15
        try { "healthcheck : $((Invoke-WebRequest -UseBasicParsing http://localhost:5080/api/healthcheck).StatusCode)" } catch { "healthcheck : $($_.Exception.Message)" }
    }
    Remove-Item -Recurse -Force "C:\essai\secrets" -ErrorAction SilentlyContinue
}
Etape "Fin"
