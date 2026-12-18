using System.Data;
using System.Data.Odbc;
using System.Globalization;
using System.Runtime.CompilerServices;
using Microsoft.Win32;
using Pharma.Application.Reprise;
using Pharma.Domain.Commun;
using Pharma.Domain.Reprise;

namespace Pharma.Infrastructure.Reprise;

/// <summary>
/// Ancienne base lue par ODBC (pilotes installés sur le PC serveur), en lecture seule : uniquement des SELECT,
/// construits avec des noms de tables et de colonnes relus dans la structure de la base (aucun texte saisi n'est exécuté).
/// Dossier de fichiers CSV : lu par <see cref="LecteurCsv"/> (tout en texte, encodage et séparateur détectés), même si la
/// chaîne désigne le pilote texte de Windows. Classeur .xlsx : lu par <see cref="LecteurExcel"/> (une feuille = une table).
/// Serveurs de base installés (services Windows) : proposés avec leur pilote, voir <see cref="DetectionServeurs"/>.
/// </summary>
/// <param name="basePharmaOfficine">Nom de la base PostgreSQL de Pharma Officine : jamais proposée, et refusée comme ancienne base.</param>
/// <param name="serveurs">Serveurs de base installés (par défaut : lus dans les services Windows).</param>
public sealed class SourceOdbc(string? basePharmaOfficine = null, Func<IReadOnlyList<ServeurDetecte>>? serveurs = null) : ISourceReprise
{
    private const int DelaiSecondes = 60;
    private const int TablesMax = 400;

    // ---- Sources disponibles ------------------------------------------------------

    public Task<IReadOnlyList<SourceDisponible>> SourcesAsync(string? dossier, CancellationToken ct = default)
    {
        var sources = new List<SourceDisponible>();
        if (!OperatingSystem.IsWindows()) return Task.FromResult<IReadOnlyList<SourceDisponible>>(sources);

        // Sources ODBC déclarées (souvent créées par l'ancien logiciel à son installation)
        foreach (var (racine, portee) in new[] { (Registry.LocalMachine, "machine"), (Registry.CurrentUser, "utilisateur") })
        {
            using var cle = racine.OpenSubKey(@"SOFTWARE\ODBC\ODBC.INI\ODBC Data Sources");
            foreach (var nom in cle?.GetValueNames() ?? [])
                sources.Add(new SourceDisponible($"{nom} ({cle!.GetValue(nom)})", $"DSN={nom};", "dsn", $"Source ODBC déclarée ({portee})",
                    cle.GetValue(nom)?.ToString(), null, nom));
        }
        using (var cle32 = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\ODBC\ODBC.INI\ODBC Data Sources"))
            foreach (var nom in cle32?.GetValueNames() ?? [])
                if (!sources.Any(s => s.ChaineConnexion == $"DSN={nom};"))
                    sources.Add(new SourceDisponible($"{nom} ({cle32!.GetValue(nom)})", null, "dsn",
                        "Source ODBC 32 bits : le serveur (64 bits) ne peut pas l’utiliser ; déclarez-la aussi en 64 bits"));

        sources.AddRange(SourcesServeurs((serveurs ?? ServeursInstalles.Lire)(), PilotesInstalles(), ServeursInstalles.Repond));

        if (dossier is not null) sources.AddRange(FichiersDeBase(dossier));
        return Task.FromResult<IReadOnlyList<SourceDisponible>>(sources);
    }

    private static IEnumerable<SourceDisponible> FichiersDeBase(string dossier)
    {
        if (!Directory.Exists(dossier)) throw new RegleMetierException($"Dossier introuvable sur le PC serveur : {dossier}");
        var pilotes = PilotesInstalles();
        string? Pilote(string motCle) => pilotes.FirstOrDefault(p => p.Contains(motCle, StringComparison.OrdinalIgnoreCase));

        var options = new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 4, IgnoreInaccessible = true };
        var fichiers = Directory.EnumerateFiles(dossier, "*", options).Take(5000).ToList();
        var vus = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var f in fichiers)
        {
            var ext = Path.GetExtension(f).ToLowerInvariant();
            var rep = Path.GetDirectoryName(f)!;
            switch (ext)
            {
                case ".mdb" or ".accdb":
                    yield return Pilote("Access Driver") is { } a
                        ? new SourceDisponible($"Base Access : {f}", $"Driver={{{a}}};Dbq={f};", "fichier", "Saisissez le mot de passe si la base en a un", a, f)
                        : new SourceDisponible($"Base Access : {f}", null, "fichier", "Pilote ODBC Access absent du PC serveur");
                    break;
                case ".dbf" when vus.Add("dbf|" + rep):
                    yield return Pilote("dBASE") is { } d
                        ? new SourceDisponible($"Tables dBase (DBF) : {rep}", $"Driver={{{d}}};DefaultDir={rep};", "fichier", null, d, rep)
                        : new SourceDisponible($"Tables dBase (DBF) : {rep}", null, "fichier", "Pilote ODBC dBase absent du PC serveur");
                    break;
                case ".csv" or ".txt" or ".tab" when vus.Add("txt|" + rep):
                    yield return new SourceDisponible($"Fichiers texte (CSV) : {rep}", $"Driver={{{LecteurCsv.Moteur}}};Dbq={rep};", "fichier",
                        "Exports CSV : lus comme du texte ; encodage (UTF-8 ou ANSI) et séparateur détectés", LecteurCsv.Moteur, rep);
                    break;
                case ".xlsx":
                    // Lecteur intégré : aucun pilote à installer, une feuille par type de données
                    yield return new SourceDisponible($"Classeur Excel : {f}", $"Driver={{{LecteurExcel.Moteur}}};Dbq={f};", "fichier",
                        "Classeur .xlsx : une feuille par type de données, première ligne = noms de colonnes", LecteurExcel.Moteur, f);
                    break;
                case ".xls":
                    yield return Pilote("Excel Driver") is { } x
                        ? new SourceDisponible($"Classeur Excel : {f}", $"Driver={{{x}}};Dbq={f};", "fichier", null, x, f)
                        : new SourceDisponible($"Classeur Excel (ancien format .xls) : {f}", null, "fichier", "Enregistrez-le en .xlsx depuis Excel");
                    break;
                case ".fic" when vus.Add("hfsql|" + rep):
                    yield return new SourceDisponible($"Base HFSQL (WinDev) : {rep}", null, "fichier",
                        Pilote("HFSQL") is null ? "Pilote ODBC HFSQL à installer (fourni par PC SOFT), puis déclarer une source ODBC"
                                                : "Déclarez une source ODBC HFSQL vers ce dossier, puis choisissez-la dans la liste");
                    break;
                case ".fdb" or ".gdb":
                    yield return Pilote("Firebird") is { } fb
                        ? new SourceDisponible($"Base Firebird : {f}", $"Driver={{{fb}}};Dbname={f};", "fichier", "Saisissez l’utilisateur et le mot de passe (souvent SYSDBA)", fb, f)
                        : new SourceDisponible($"Base Firebird : {f}", null, "fichier", "Pilote ODBC Firebird absent du PC serveur");
                    break;
                case ".db" or ".sqlite" or ".sqlite3" or ".db3":
                    yield return Pilote("SQLite") is { } s
                        ? new SourceDisponible($"Base SQLite : {f}", $"Driver={{{s}}};Database={f};", "fichier", null, s, f)
                        : new SourceDisponible($"Base SQLite ? {f}", null, "fichier", "Pilote ODBC SQLite absent du PC serveur");
                    break;
            }
        }
    }

    /// <summary>
    /// Une source par serveur de base reconnu (une par fichier déclaré pour Firebird). Chaîne : pilote, serveur et port ; la base,
    /// l'utilisateur et le mot de passe restent à saisir. Null si le pilote ODBC 64 bits manque ou si le moteur est seulement signalé.
    /// </summary>
    public static IEnumerable<SourceDisponible> SourcesServeurs(IReadOnlyList<ServeurDetecte> serveurs, IReadOnlyList<string> pilotes, Func<int?, bool?> repond)
    {
        foreach (var s in serveurs)
        {
            var pilote = DetectionServeurs.Pilote(s, pilotes);
            var etat = s.Desactive ? "service désactivé"
                : repond(s.Port) switch
                {
                    true => $"répond sur le port {s.Port}",
                    false => $"ne répond pas sur le port {s.Port} (service arrêté ?)",
                    null => "port choisi au démarrage (service SQL Server Browser)"
                };
            var details = new List<string> { etat };
            if (s.Lisible) details.Add(pilote is null ? $"pilote ODBC 64 bits absent : installer {PiloteAInstaller(s.Moteur)}" : $"pilote « {pilote} »");
            if (s.Remarque is not null) details.Add(s.Remarque);

            if (s.Moteur is MoteurBase.Firebird or MoteurBase.InterBase)
            {
                foreach (var f in s.FichiersBases)
                    yield return new SourceDisponible($"Base {s.Libelle} : {f}", pilote is null ? null : $"Driver={{{pilote}}};Dbname={f};", "serveur",
                        string.Join(" ; ", details.Where(d => d != s.Remarque).Append("utilisateur et mot de passe : souvent SYSDBA")), pilote, f);
                yield return new SourceDisponible($"Serveur {s.Libelle}", null, "serveur", string.Join(" ; ", details), pilote);
                continue;
            }
            var emplacement = s.Moteur == MoteurBase.SqlServer
                ? (s.Port is { } p ? $"localhost,{p}" : s.Adresse)
                : $"{s.Adresse}:{s.Port}";
            if (s.Lisible && pilote is not null) details.Add("choisissez la base, puis saisissez l’utilisateur et le mot de passe");
            yield return new SourceDisponible($"Serveur {s.Libelle}", s.Lisible && pilote is not null ? ChaineServeur(pilote, s.Moteur, emplacement) : null,
                "serveur", string.Join(" ; ", details), pilote, emplacement);
        }
    }

    /// <summary>Chaîne d'un serveur : SQL Server prend « hôte,port » ou « hôte\instance » ; les autres moteurs un port à part.</summary>
    public static string ChaineServeur(string pilote, MoteurBase moteur, string emplacement)
    {
        // Pilote 18 : chiffrement obligatoire par défaut ; l'instance locale (SQL Express) n'a qu'un certificat auto-signé
        if (moteur == MoteurBase.SqlServer)
            return $"Driver={{{pilote}}};Server={emplacement};" + (pilote.Contains("Driver 18", StringComparison.OrdinalIgnoreCase) ? "TrustServerCertificate=yes;" : "");
        var i = emplacement.LastIndexOf(':');
        return i > 0 && int.TryParse(emplacement[(i + 1)..], out var port)
            ? $"Driver={{{pilote}}};Server={emplacement[..i]};Port={port};"
            : $"Driver={{{pilote}}};Server={emplacement};";
    }

    private static string PiloteAInstaller(MoteurBase m) => m switch
    {
        MoteurBase.SqlServer => "« ODBC Driver 18 for SQL Server » (Microsoft)",
        MoteurBase.PostgreSql => "psqlODBC 64 bits (postgresql.org)",
        MoteurBase.MariaDb => "MariaDB Connector/ODBC ou MySQL Connector/ODBC 64 bits",
        MoteurBase.MySql => "MySQL Connector/ODBC 64 bits",
        MoteurBase.Firebird => "le pilote ODBC Firebird 64 bits (firebirdsql.org)",
        MoteurBase.Hfsql => "le pilote ODBC HFSQL (PC SOFT)",
        _ => "le pilote ODBC 64 bits du moteur"
    };

    public IReadOnlyList<string> Pilotes() => PilotesInstalles().Append(LecteurCsv.Moteur).Append(LecteurExcel.Moteur).OrderBy(p => p).ToList();

    private static List<string> PilotesInstalles()
    {
        if (!OperatingSystem.IsWindows()) return [];
        using var cle = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\ODBC\ODBCINST.INI\ODBC Drivers");
        return cle?.GetValueNames().ToList() ?? [];
    }

    // ---- Connexion et structure ---------------------------------------------------

    public async Task<IReadOnlyList<string>> BasesAsync(string chaineConnexion, CancellationToken ct = default)
    {
        if (LecteurCsv.EstCsv(chaineConnexion, out _) || LecteurExcel.EstExcel(chaineConnexion, out _)) return [];
        // PostgreSQL sans base : le pilote prend le nom de l'utilisateur comme base (souvent absente) ; « postgres » existe toujours
        if (chaineConnexion.Contains("PostgreSQL", StringComparison.OrdinalIgnoreCase)
            && !chaineConnexion.Contains("Database=", StringComparison.OrdinalIgnoreCase))
            chaineConnexion = chaineConnexion.TrimEnd().TrimEnd(';') + ";Database=postgres;";
        await using var cnx = await Ouvrir(chaineConnexion, ct, verifierBasePropre: false);
        var produit = Produit(cnx);
        string? sql = produit switch
        {
            "sqlserver" => "SELECT name FROM sys.databases WHERE database_id > 4 ORDER BY name",
            "postgresql" => "SELECT datname FROM pg_database WHERE NOT datistemplate AND datallowconn AND datname <> 'postgres' ORDER BY datname",
            "mysql" => "SELECT schema_name FROM information_schema.schemata WHERE schema_name NOT IN ('information_schema', 'mysql', 'performance_schema', 'sys') ORDER BY schema_name",
            _ => null
        };
        if (sql is null) throw new RegleMetierException("Ce moteur ne donne pas la liste de ses bases : saisissez le nom de la base (ou choisissez le fichier).");
        var bases = new List<string>();
        try
        {
            await using var cmd = Commande(cnx, sql);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) if (Texte(r, 0) is { } b) bases.Add(b);
        }
        catch (OdbcException e)
        {
            throw new RegleMetierException($"Liste des bases impossible : {e.Message.Split('\n')[0].Trim()}");
        }
        return produit == "postgresql" && basePharmaOfficine is not null
            ? bases.Where(b => !string.Equals(b, basePharmaOfficine, StringComparison.OrdinalIgnoreCase)).ToList()
            : bases;
    }

    /// <summary>Moteur derrière la connexion : sqlserver, postgresql, mysql (MariaDB compris), firebird ou autre.</summary>
    private static string Produit(OdbcConnection cnx)
    {
        string nom;
        try
        {
            using var info = cnx.GetSchema("DataSourceInformation");
            nom = info.Rows.Count > 0 ? info.Rows[0]["DataSourceProductName"]?.ToString() ?? "" : "";
        }
        catch (Exception e) when (e is OdbcException or ArgumentException or InvalidOperationException) { nom = ""; }
        nom += " " + cnx.Driver;
        bool A(string s) => nom.Contains(s, StringComparison.OrdinalIgnoreCase);
        if (A("SQL Server") || A("SQLSRV") || A("msodbcsql") || A("sqlncli")) return "sqlserver";
        if (A("PostgreSQL") || A("psqlodbc")) return "postgresql";
        if (A("MySQL") || A("MariaDB") || A("myodbc") || A("maodbc")) return "mysql";
        if (A("Firebird") || A("InterBase") || A("odbcfb")) return "firebird";
        return "autre";
    }

    public async Task<InfoSource> TesterAsync(string chaineConnexion, CancellationToken ct = default)
    {
        if (LecteurCsv.EstCsv(chaineConnexion, out var csv)) return LecteurCsv.Info(csv);
        if (LecteurExcel.EstExcel(chaineConnexion, out var xlsx)) return LecteurExcel.Info(xlsx);
        await using var cnx = await Ouvrir(chaineConnexion, ct);
        return new InfoSource(cnx.Driver, string.IsNullOrEmpty(cnx.ServerVersion) ? null : cnx.ServerVersion, 0);
    }

    public async Task<IReadOnlyList<TableSource>> ScannerAsync(string chaineConnexion, int exemples, CancellationToken ct = default)
    {
        if (LecteurCsv.EstCsv(chaineConnexion, out var csv)) return LecteurCsv.Scanner(csv, exemples);
        if (LecteurExcel.EstExcel(chaineConnexion, out var xlsx)) return LecteurExcel.Scanner(xlsx, exemples);
        await using var cnx = await Ouvrir(chaineConnexion, ct);
        var resultat = new List<TableSource>();
        foreach (var table in NomsDeTables(cnx).Take(TablesMax))
        {
            ct.ThrowIfCancellationRequested();
            var colonnes = Colonnes(cnx, table);
            if (colonnes.Count == 0) continue;
            var echantillon = colonnes.ToDictionary(c => c.Nom, _ => new List<string?>());
            try
            {
                await using var cmd = Commande(cnx, $"SELECT * FROM {Citer(cnx, table)}");
                await using var r = await cmd.ExecuteReaderAsync(ct);
                for (var n = 0; n < exemples && await r.ReadAsync(ct); n++)
                    for (var i = 0; i < r.FieldCount; i++)
                        if (echantillon.TryGetValue(r.GetName(i), out var liste)) liste.Add(Texte(r, i));
            }
            catch (OdbcException) { /* table illisible (droits, verrou) : listée sans exemples */ }
            resultat.Add(new TableSource(table, await Compter(cnx, table, ct),
                colonnes.Select(c => new ColonneSource(c.Nom, c.Type, echantillon[c.Nom])).ToList()));
        }
        return resultat;
    }

    /// <summary>Revue n° 70 : seuls les fichiers CSV rendent les nombres tels que l'ancien logiciel les a écrits (xlsx et ODBC : notation invariante).</summary>
    public bool NombresEnTexte(string chaineConnexion)
    {
        try { return LecteurCsv.EstCsv(chaineConnexion, out _); }
        catch (RegleMetierException) { return true; }   // chaîne CSV incomplète : la lecture le signalera elle-même
    }

    public async IAsyncEnumerable<string?[]> LireAsync(string chaineConnexion, string table, IReadOnlyList<string> colonnes,
        [EnumeratorCancellation] CancellationToken ct = default)
    {
        if (LecteurCsv.EstCsv(chaineConnexion, out var csv))
        {
            foreach (var l in LecteurCsv.Lire(csv, table, colonnes))
            {
                ct.ThrowIfCancellationRequested();
                yield return l;
            }
            yield break;
        }
        if (LecteurExcel.EstExcel(chaineConnexion, out var xlsx))
        {
            foreach (var l in LecteurExcel.Lire(xlsx, table, colonnes))
            {
                ct.ThrowIfCancellationRequested();
                yield return l;
            }
            yield break;
        }
        await using var cnx = await Ouvrir(chaineConnexion, ct);
        var vraieTable = NomsDeTables(cnx).FirstOrDefault(t => string.Equals(t, table, StringComparison.OrdinalIgnoreCase))
            ?? throw new RegleMetierException($"Table « {table} » introuvable dans l’ancienne base.");
        var connues = Colonnes(cnx, vraieTable);
        var vraies = colonnes.Select(c => connues.FirstOrDefault(k => string.Equals(k.Nom, c, StringComparison.OrdinalIgnoreCase)).Nom
            ?? throw new RegleMetierException($"Colonne « {c} » introuvable dans la table « {table} ».")).ToList();

        await using var cmd = Commande(cnx, $"SELECT {string.Join(", ", vraies.Select(c => Citer(cnx, c)))} FROM {Citer(cnx, vraieTable)}");
        cmd.CommandTimeout = 0;   // grosses tables : pas de délai
        await using var r = await cmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess, ct);
        while (await r.ReadAsync(ct))
        {
            var ligne = new string?[vraies.Count];
            for (var i = 0; i < vraies.Count; i++) ligne[i] = Texte(r, i);
            yield return ligne;
        }
    }

    private async Task<OdbcConnection> Ouvrir(string chaine, CancellationToken ct, bool verifierBasePropre = true)
    {
        var cnx = new OdbcConnection(chaine) { ConnectionTimeout = 20 };
        try
        {
            await cnx.OpenAsync(ct);
            if (verifierBasePropre && basePharmaOfficine is not null && Produit(cnx) == "postgresql")
            {
                await using var cmd = Commande(cnx, "SELECT current_database()");
                if (string.Equals(Convert.ToString(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture), basePharmaOfficine, StringComparison.OrdinalIgnoreCase))
                    throw new RegleMetierException("C’est la base de Pharma Officine elle-même : choisissez la base de l’ancien logiciel.");
            }
            return cnx;
        }
        catch (RegleMetierException)
        {
            await cnx.DisposeAsync();
            throw;
        }
        catch (Exception e) when (e is OdbcException or ArgumentException or InvalidOperationException)
        {
            await cnx.DisposeAsync();
            // Le message du pilote ne contient pas la chaîne de connexion (donc pas de mot de passe)
            throw new RegleMetierException($"Connexion impossible à l’ancienne base : {e.Message.Split('\n')[0].Trim()}");
        }
    }

    /// <summary>Vues du moteur lui-même (SQL Server, PostgreSQL, MySQL), jamais des données de l'ancien logiciel.</summary>
    private static readonly HashSet<string> SchemasSysteme = new(StringComparer.OrdinalIgnoreCase)
        { "sys", "INFORMATION_SCHEMA", "pg_catalog", "mysql", "performance_schema", "sys_schema" };

    private static List<string> NomsDeTables(OdbcConnection cnx)
    {
        using var schema = cnx.GetSchema("Tables");
        var noms = schema.Rows.Cast<DataRow>()
            .Where(r => r["TABLE_TYPE"]?.ToString() is "TABLE" or "VIEW")
            .Select(r => r["TABLE_NAME"]!.ToString()!).ToList();
        // « Tables » ne rend que les tables : les vues (clients ou grossistes tirés d'une table commune, par ex.) sont à part.
        // Constaté avec psqlODBC le 2026-12-18. Pilote sans cette liste : tables seules.
        try
        {
            using var vues = cnx.GetSchema("Views");
            var schemaCol = vues.Columns.Contains("TABLE_SCHEM") ? "TABLE_SCHEM" : null;
            noms.AddRange(vues.Rows.Cast<DataRow>()
                .Where(r => schemaCol is null || !SchemasSysteme.Contains(r[schemaCol]?.ToString() ?? ""))
                .Select(r => r["TABLE_NAME"]?.ToString()).OfType<string>());
        }
        catch (Exception e) when (e is OdbcException or ArgumentException or NotSupportedException) { }
        return noms
            .Where(n => !n.StartsWith("MSys", StringComparison.OrdinalIgnoreCase))
            .Distinct().OrderBy(n => n).ToList();
    }

    private static List<(string Nom, string Type)> Colonnes(OdbcConnection cnx, string table)
    {
        try
        {
            using var schema = cnx.GetSchema("Columns", [null, null, table, null]);
            return schema.Rows.Cast<DataRow>()
                .OrderBy(r => Convert.ToInt32(r["ORDINAL_POSITION"], CultureInfo.InvariantCulture))
                .Select(r => (r["COLUMN_NAME"]!.ToString()!, r["TYPE_NAME"]?.ToString() ?? ""))
                .ToList();
        }
        catch (OdbcException) { return []; }
    }

    private static async Task<long?> Compter(OdbcConnection cnx, string table, CancellationToken ct)
    {
        try
        {
            await using var cmd = Commande(cnx, $"SELECT COUNT(*) FROM {Citer(cnx, table)}");
            return Convert.ToInt64(await cmd.ExecuteScalarAsync(ct), CultureInfo.InvariantCulture);
        }
        catch (OdbcException) { return null; }
    }

    private static OdbcCommand Commande(OdbcConnection cnx, string sql) => new(sql, cnx) { CommandTimeout = DelaiSecondes };

    /// <summary>Nom entre délimiteurs du pilote (guillemets, crochets ou accents graves).</summary>
    private static string Citer(OdbcConnection cnx, string nom)
    {
        using var b = new OdbcCommandBuilder();
        return b.QuoteIdentifier(nom, cnx);
    }

    private static string? Texte(IDataRecord r, int i)
    {
        if (r.IsDBNull(i)) return null;
        return r.GetValue(i) switch
        {
            DateTime d => d.TimeOfDay == TimeSpan.Zero ? d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            IFormattable f => f.ToString(null, CultureInfo.InvariantCulture),
            byte[] => null,
            var v => v.ToString()
        };
    }
}
