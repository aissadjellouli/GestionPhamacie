<#
.SYNOPSIS
    OUTIL DE DEVELOPPEMENT, JAMAIS DE PRODUCTION. Construit les deux bases Access FICTIVES de l'essai de reprise (docs\essai-machines-virtuelles.md)
    à partir des scripts de generer_bases_reprise.py : une .accdb (noms français avec espaces et accents) et une .mdb au format Access 2000.
.PARAMETER Racine
    Dossier de sortie de generer_bases_reprise.py (contient sql\access_*.sql).
.NOTES
    Demande le moteur Access 64 bits (Microsoft.ACE.OLEDB.16.0 ou 12.0) sur le PC qui lance le script. Une instruction par ligne.
#>
param([Parameter(Mandatory)][string]$Racine)
$ErrorActionPreference = "Stop"
$fournisseur = @("Microsoft.ACE.OLEDB.16.0", "Microsoft.ACE.OLEDB.12.0") | Where-Object {
    (New-Object System.Data.OleDb.OleDbEnumerator).GetElements() | Where-Object SOURCES_NAME -eq $_ } | Select-Object -First 1
if (-not $fournisseur) { throw "Moteur Access (ACE OLEDB) absent de ce PC" }
$dossier = Join-Path $Racine "fichiers\access"
New-Item -ItemType Directory -Force $dossier | Out-Null
# Engine Type 5 = Access 2000-2003 (.mdb) ; 6 = Access 2007 et suivants (.accdb)
foreach ($b in @(@{ Sql = "access_medicaments.sql"; Fichier = "GestOfficine.accdb"; Type = 6 }, @{ Sql = "access_ancien.sql"; Fichier = "PHARMA2000.mdb"; Type = 5 })) {
    $chemin = Join-Path $dossier $b.Fichier
    if (Test-Path $chemin) { Remove-Item $chemin }
    $cs = "Provider=$fournisseur;Data Source=$chemin;Jet OLEDB:Engine Type=$($b.Type)"
    $cat = New-Object -ComObject ADOX.Catalog
    $cat.Create($cs) | Out-Null
    $cat.ActiveConnection.Close()
    $cx = New-Object System.Data.OleDb.OleDbConnection("Provider=$fournisseur;Data Source=$chemin")
    $cx.Open()
    $n = 0
    foreach ($ligne in [IO.File]::ReadAllLines((Join-Path $Racine "sql\$($b.Sql)"), [Text.Encoding]::UTF8)) {
        if (-not $ligne.Trim()) { continue }
        $cmd = $cx.CreateCommand(); $cmd.CommandText = $ligne; [void]$cmd.ExecuteNonQuery(); $n++
    }
    $cx.Close()
    "$($b.Fichier) : $n instructions"
}
