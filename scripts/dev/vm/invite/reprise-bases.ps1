# OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Exécuté DANS win11 par scripts\dev\vm\lancer_dans_vm.ps1 (docs\essai-machines-virtuelles.md) :
#   -Fichiers C:\MesAtlassian\essai-vm\reprise -Secrets pg_postgres, ancien_postgres, ancien_sqlserver, ancien_mariadb, ancien_firebird -DelaiMinutes 120
# Installe sur le PC serveur d'essai des « anciens logiciels » FICTIFS de types différents (fabriqués par scripts\dev\vm\reprise), pour vérifier
# que l'assistant de reprise trouve la base en place et la lit quel que soit son type :
#   fichiers sous C:\AncienLogiciel : Access .accdb et .mdb, dBase, SQLite (avec anomalies), CSV, Excel, Firebird .fdb, faux HFSQL ;
#   serveurs : PostgreSQL (base tiers_essai, sans source ODBC : connexion à saisir), SQL Server Express (source ODBC « GestPharma »),
#   MariaDB (source ODBC « OfficineMySQL »), plus une source ODBC 32 bits seule (« AncienPharma32 », avertissement attendu).
# Pilotes ODBC 64 bits : moteur Access 2016, psqlODBC, SQLite3 ODBC, MySQL Connector/ODBC (aussi pour MariaDB), Firebird ODBC.
# Rejouable : chaque étape vérifie ce qui est déjà installé. Les mots de passe ne sont jamais affichés.
$ErrorActionPreference = "Continue"
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$E = "C:\essai"; $S = "$E\secrets"; $T = "$E\telechargements"; $A = "C:\AncienLogiciel"; $G = "$E\reprise"
function Lire($n) { (Get-Content "$S\$n" -Raw).Trim() }
function Etape($t) { Write-Output ""; Write-Output "=== $t ($(Get-Date -Format HH:mm:ss))" }
function Pilote($motif) { Get-OdbcDriver -Platform '64-bit' | Where-Object Name -like $motif | Select-Object -First 1 -ExpandProperty Name }
New-Item -ItemType Directory -Force $T, $A | Out-Null

function Telecharger($url, $nom) {
    $f = Join-Path $T $nom
    if (-not (Test-Path $f)) {
        try { Invoke-WebRequest -UseBasicParsing -Uri $url -OutFile $f -TimeoutSec 1800 } catch { Write-Host "Téléchargement impossible ($nom) : $($_.Exception.Message)"; return $null }
    }
    $sig = Get-AuthenticodeSignature $f
    Write-Host "$nom : $([math]::Round((Get-Item $f).Length / 1MB, 1)) Mo, signature $($sig.Status) $($sig.SignerCertificate.Subject -replace ',.*$', '')"
    return $f
}
function Executer($exe, $arguments) {
    $p = Start-Process -FilePath $exe -ArgumentList $arguments -Wait -PassThru -WindowStyle Hidden
    "  code de sortie : $($p.ExitCode)"
}

Etape "1. Pilotes ODBC"
if (-not (Pilote "Microsoft Access Driver*")) {
    $f = Telecharger "https://download.microsoft.com/download/3/5/C/35C84C36-661A-44E6-9324-8786B8DBE231/accessdatabaseengine_X64.exe" "accessdatabaseengine_X64.exe"
    if ($f) { Executer $f "/quiet /norestart" }
}
if (-not (Pilote "PostgreSQL*")) {
    $f = Telecharger "https://ftp.postgresql.org/pub/odbc/releases/REL-17_00_0010/psqlodbc_x64.msi" "psqlodbc_x64.msi"
    if ($f) { Executer "msiexec.exe" "/i `"$f`" /qn /norestart" }
}
if (-not (Pilote "SQLite3*")) {
    # Seule distribution du pilote SQLite3 ODBC (Christian Werner), servie en HTTP et non signée : acceptable dans la machine d'essai seulement
    $f = Telecharger "http://www.ch-werner.de/sqliteodbc/sqliteodbc_w64.exe" "sqliteodbc_w64.exe"
    if ($f) { Executer $f "/S" }
}
if (-not (Pilote "MySQL*Unicode*")) {
    $f = Telecharger "https://aka.ms/vs/17/release/vc_redist.x64.exe" "vc_redist.x64.exe"
    if ($f) { Executer $f "/install /quiet /norestart" }
    # dev.mysql.com refuse le téléchargement depuis la machine (403, constaté) : fichier copié par -Fichiers depuis le PC hôte
    if (Test-Path "$E\mysql-connector-odbc-winx64.msi") { Copy-Item -Force "$E\mysql-connector-odbc-winx64.msi" $T }
    $f = Telecharger "https://dev.mysql.com/get/Downloads/Connector-ODBC/9.5/mysql-connector-odbc-9.5.0-winx64.msi" "mysql-connector-odbc-winx64.msi"
    if ($f) { Executer "msiexec.exe" "/i `"$f`" /qn /norestart" }
}

Etape "2. PostgreSQL : base tiers_essai (organisation à table de tiers commune)"
$psql = "C:\Program Files\PostgreSQL\18\bin\psql.exe"
$env:PGPASSWORD = Lire pg_postgres
$existe = & $psql -h localhost -U postgres -d postgres -tAc "SELECT 1 FROM pg_database WHERE datname = 'tiers_essai'"
if ($existe -ne "1") {
    $mdp = (Lire ancien_postgres) -replace "'", "''"
    & $psql -h localhost -U postgres -d postgres -v ON_ERROR_STOP=1 -q -c "CREATE ROLE ancien_tiers LOGIN PASSWORD '$mdp'" -c "CREATE DATABASE tiers_essai OWNER ancien_tiers ENCODING 'UTF8'"
    $env:PGPASSWORD = Lire ancien_postgres
    & $psql -h localhost -U ancien_tiers -d tiers_essai -v ON_ERROR_STOP=1 -q -f "$G\sql\postgres_tiers.sql"
    "  chargement : code $LASTEXITCODE"
}
$env:PGPASSWORD = Lire ancien_postgres
"  lots : $(& $psql -h localhost -U ancien_tiers -d tiers_essai -tAc 'SELECT count(*) || '' lots, '' || sum(qte_stock) || '' unites'' FROM stock_produits')"
Remove-Item Env:\PGPASSWORD

Etape "3. SQL Server Express : base GestPharma"
if (-not (Get-Service 'MSSQL$SQLEXPRESS' -ErrorAction SilentlyContinue)) {
    $f = Telecharger "https://download.microsoft.com/download/ffd82b4c-9955-47c0-8efe-6290f7795cf6/SQL2025-SSEI-Expr.exe" "SQL2025-SSEI-Expr.exe"
    if ($f) {
        "  téléchargement du support d'installation"
        Executer $f "/ACTION=Download /MEDIAPATH=$T\sqlexpr /MEDIATYPE=Core /QUIET"
        $paquet = Get-ChildItem "$T\sqlexpr" -Filter "SQLEXPR*.exe" | Select-Object -First 1
        if ($paquet) {
            Executer $paquet.FullName "/q /x:$T\sqlexpr\setup"
            $sa = Lire ancien_sqlserver
            "  installation (plusieurs minutes)"
            Executer "$T\sqlexpr\setup\setup.exe" ("/Q /ACTION=Install /FEATURES=SQLENGINE /INSTANCENAME=SQLEXPRESS /SECURITYMODE=SQL /SAPWD=`"$sa`" " +
                "/SQLSYSADMINACCOUNTS=`"$env:USERDOMAIN\$env:USERNAME`" /TCPENABLED=1 /UPDATEENABLED=0 /IACCEPTSQLSERVERLICENSETERMS")
        } else { "  support d'installation introuvable dans $T\sqlexpr" }
    }
}
if (Get-Service 'MSSQL$SQLEXPRESS' -ErrorAction SilentlyContinue) {
    try {
        $cx = New-Object System.Data.SqlClient.SqlConnection "Server=.\SQLEXPRESS;Integrated Security=true;Database=master"
        $cx.Open()
        $c = $cx.CreateCommand()
        # Base restée incomplète d'un essai précédent (chargement arrêté) : refaite
        $c.CommandText = ("SELECT CASE WHEN DB_ID('GestPharma') IS NULL THEN 0 WHEN (SELECT SUM(p.rows) FROM GestPharma.sys.partitions p " +
            "WHERE p.object_id = OBJECT_ID('GestPharma.dbo.T_FACT_CHIFA') AND p.index_id IN (0, 1)) > 0 THEN 2 ELSE 1 END")
        $etat = $c.ExecuteScalar()
        if ($etat -eq 1) {
            foreach ($i in "ALTER DATABASE GestPharma SET SINGLE_USER WITH ROLLBACK IMMEDIATE", "DROP DATABASE GestPharma", "IF SUSER_ID('gestpharma') IS NOT NULL DROP LOGIN gestpharma") { $c.CommandText = $i; [void]$c.ExecuteNonQuery() }
            "  base incomplète d'un essai précédent : refaite"
        }
        if ($etat -ne 2) {
            $mdp = (Lire ancien_sqlserver) -replace "'", "''"
            foreach ($i in "CREATE DATABASE GestPharma", "CREATE LOGIN gestpharma WITH PASSWORD = '$mdp', CHECK_POLICY = OFF") { $c.CommandText = $i; [void]$c.ExecuteNonQuery() }
            $cx.ChangeDatabase("GestPharma")
            $texte = [IO.File]::ReadAllText("$G\sql\sqlserver_gestpharma.sql", [Text.Encoding]::UTF8)
            foreach ($bloc in ($texte -split "(?m)^GO\s*$")) { if ($bloc.Trim()) { $c.CommandText = $bloc; [void]$c.ExecuteNonQuery() } }
            foreach ($i in "CREATE USER gestpharma FOR LOGIN gestpharma", "ALTER ROLE db_datareader ADD MEMBER gestpharma") { $c.CommandText = $i; [void]$c.ExecuteNonQuery() }
        }
        $cx.ChangeDatabase("GestPharma")
        $c.CommandText = "SELECT CAST(COUNT(*) AS varchar) + ' lots, ' + CAST(SUM(LOT_QTE) AS varchar) + ' unites' FROM dbo.T_LOT"
        "  $($c.ExecuteScalar())"
        $cx.Close()
    } catch { "  ÉCHEC : $($_.Exception.Message)" }
} else { "  SQL Server Express absent" }

Etape "4. MariaDB : base officine_db (noms anglais)"
$mysqlExe = Get-ChildItem "C:\Program Files\MariaDB*\bin\mysql.exe" -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
if (-not $mysqlExe) {
    $f = Telecharger "https://downloads.mariadb.org/rest-api/mariadb/11.8.10/mariadb-11.8.10-winx64.msi" "mariadb-winx64.msi"
    if ($f) {
        $root = Lire ancien_mariadb
        Executer "msiexec.exe" "/i `"$f`" /qn /norestart SERVICENAME=MariaDB PORT=3306 PASSWORD=`"$root`""
        $mysqlExe = Get-ChildItem "C:\Program Files\MariaDB*\bin\mysql.exe" -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
    }
}
if ($mysqlExe) {
    $env:MYSQL_PWD = Lire ancien_mariadb
    $existe = & $mysqlExe -uroot -N -e "SELECT COUNT(*) FROM information_schema.schemata WHERE schema_name = 'officine_db'"
    if ($existe -eq "0") {
        $mdp = (Lire ancien_mariadb) -replace "'", "''"
        & $mysqlExe -uroot -e "CREATE DATABASE officine_db CHARACTER SET utf8mb4; CREATE USER 'officine'@'localhost' IDENTIFIED BY '$mdp'; GRANT SELECT ON officine_db.* TO 'officine'@'localhost';"
        Get-Content -Raw -Encoding UTF8 "$G\sql\mariadb_officine.sql" | & $mysqlExe -uroot --default-character-set=utf8mb4 officine_db
        "  chargement : code $LASTEXITCODE"
    }
    "  $(& $mysqlExe -uroot -N -e "SELECT CONCAT(COUNT(*), ' lots, ', SUM(quantity), ' unites') FROM officine_db.batches")"
    Remove-Item Env:\MYSQL_PWD
} else { "  MariaDB absent" }

Etape "5. Firebird : C:\AncienLogiciel\MedicFB\MEDIC.FDB (noms abrégés)"
$isql = Get-ChildItem "C:\Program Files\Firebird\*\isql.exe" -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
"  isql : $isql"
if (-not $isql) {
    $f = Telecharger "https://github.com/FirebirdSQL/firebird/releases/download/v5.0.4/Firebird-5.0.4.1812-0-windows-x64.exe" "Firebird-windows-x64.exe"
    if ($f) {
        $sysdba = Lire ancien_firebird
        Executer $f "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP- /NOICONS /SYSDBAPASSWORD=`"$sysdba`""
        $isql = Get-ChildItem "C:\Program Files\Firebird\*\isql.exe" -ErrorAction SilentlyContinue | Select-Object -First 1 -ExpandProperty FullName
    }
}
if (-not (Pilote "Firebird*")) {
    $f = Telecharger "https://github.com/FirebirdSQL/firebird-odbc-driver/releases/download/v3-0-1-release/win_installers.zip" "firebird-odbc-win_installers.zip"
    if ($f) {
        Expand-Archive -Force $f "$T\firebird-odbc"
        $inst = Get-ChildItem "$T\firebird-odbc" -Recurse -Include *.exe, *.msi | Where-Object Name -match "x64|amd64|win64" | Select-Object -First 1
        if (-not $inst) { "  installeur x64 introuvable : $((Get-ChildItem "$T\firebird-odbc" -Recurse -File).Name -join ', ')" }
        elseif ($inst.Extension -eq ".msi") { Executer "msiexec.exe" "/i `"$($inst.FullName)`" /qn /norestart" }
        else { Executer $inst.FullName "/VERYSILENT /SUPPRESSMSGBOXES /NORESTART /SP-" }
    }
}
$fdb = "$A\MedicFB\MEDIC.FDB"
if ($isql -and -not (Test-Path $fdb)) {
    New-Item -ItemType Directory -Force (Split-Path $fdb) | Out-Null
    $sysdba = Lire ancien_firebird
    $script = "$T\firebird_creer.sql"
    ("CREATE DATABASE '$fdb' USER 'SYSDBA' PASSWORD '$sysdba' PAGE_SIZE 8192 DEFAULT CHARACTER SET UTF8;`r`n" +
     "INPUT '$G\sql\firebird_medic.sql';`r`n") | ForEach-Object { [IO.File]::WriteAllText($script, $_, (New-Object Text.UTF8Encoding $false)) }   # isql ne lit pas l'en-tête UTF-8 (BOM)
    & $isql -q -b -m -ch UTF8 -i $script 2>&1 | Select-Object -First 5 | ForEach-Object { "  isql : $_" }
    "  isql : code $LASTEXITCODE"
    Remove-Item $script
}
if ($isql -and (Test-Path $fdb)) {
    $sysdba = Lire ancien_firebird
    $verif = "$T\firebird_verif.sql"
    [IO.File]::WriteAllText($verif, "SELECT COUNT(*) || ' lots, ' || SUM(QTE) || ' unites' FROM STK;`r`n", (New-Object Text.UTF8Encoding $false))
    & $isql -q -m -pag 0 -user SYSDBA -password $sysdba -i $verif $fdb 2>&1 | Where-Object { "$_" -match "lots" } | ForEach-Object { "  $("$_".Trim())" }
    Remove-Item $verif
} else { "  Firebird absent ou base non créée" }

Etape "6. Fichiers des anciens logiciels sous $A"
$places = @{ "access\GestOfficine.accdb" = "GestOfficine\Data"; "access\PHARMA2000.mdb" = "Pharma2000"; "sqlite\pharmasoft.db" = "PharmaSoft"; "sqlite\abrege.db" = "GestAbrege"; "sqlite\illisible.db" = "GestIllisible";
             "excel\export-officine.xlsx" = "Exports\Excel" }
foreach ($k in $places.Keys) { New-Item -ItemType Directory -Force "$A\$($places[$k])" | Out-Null; Copy-Item -Force "$G\fichiers\$k" "$A\$($places[$k])\" }
New-Item -ItemType Directory -Force "$A\PharmaDBF", "$A\Exports\CSV", "$A\GestWin\Donnees" | Out-Null
Copy-Item -Force "$G\fichiers\dbase\*" "$A\PharmaDBF\"; Copy-Item -Force "$G\fichiers\csv\*" "$A\Exports\CSV\"
# Faux HFSQL (WinDev) : seulement pour vérifier que l'assistant reconnaît le type et dit quel pilote installer
foreach ($n in "PRODUIT", "STOCK", "CLIENT") {
    foreach ($x in ".FIC", ".NDX") { if (-not (Test-Path "$A\GestWin\Donnees\$n$x")) { [IO.File]::WriteAllBytes("$A\GestWin\Donnees\$n$x", [byte[]](0x50, 0x43, 0x53, 0x4F, 0x46, 0x54) + (New-Object byte[] 506)) } } }
Get-ChildItem $A -Recurse -File | ForEach-Object { "  $($_.FullName.Substring($A.Length + 1)) ($([math]::Round($_.Length / 1KB)) Ko)" }

Etape "7. Sources ODBC déclarées"
$sqlsrv = Pilote "ODBC Driver * for SQL Server"; if (-not $sqlsrv) { $sqlsrv = "SQL Server" }
if (-not (Get-OdbcDsn -Name GestPharma -Platform '64-bit' -ErrorAction SilentlyContinue)) {
    Add-OdbcDsn -Name GestPharma -DriverName $sqlsrv -DsnType System -Platform '64-bit' -SetPropertyValue @("Server=.\SQLEXPRESS", "Database=GestPharma") }
$my = Pilote "MySQL*Unicode*"
if ($my -and -not (Get-OdbcDsn -Name OfficineMySQL -Platform '64-bit' -ErrorAction SilentlyContinue)) {
    Add-OdbcDsn -Name OfficineMySQL -DriverName $my -DsnType System -Platform '64-bit' -SetPropertyValue @("SERVER=localhost", "PORT=3306", "DATABASE=officine_db") }
if (-not (Get-OdbcDsn -Name AncienPharma32 -Platform '32-bit' -ErrorAction SilentlyContinue)) {
    Add-OdbcDsn -Name AncienPharma32 -DriverName "SQL Server" -DsnType System -Platform '32-bit' -SetPropertyValue @("Server=.\SQLEXPRESS", "Database=GestPharma") }
Get-OdbcDsn | Select-Object Name, DriverName, Platform | Format-Table -AutoSize | Out-String
"Pilotes 64 bits : $((Get-OdbcDriver -Platform '64-bit').Name -join ' | ')"

Remove-Item -Recurse -Force $S, $G -ErrorAction SilentlyContinue
Etape "Fin"
