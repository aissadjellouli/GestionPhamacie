using Pharma.Infrastructure.Reprise;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Reprise de données : serveurs de base de l'ancien logiciel reconnus parmi les services Windows du PC serveur (SQL Server, PostgreSQL,
/// MySQL, MariaDB, Firebird…), port lu dans la configuration du moteur, pilote ODBC choisi, et base de Pharma Officine jamais proposée.
/// Lignes de commande relevées sur des installations réelles des moteurs (chemins par défaut de leurs installateurs).
/// </summary>
public sealed class DetectionServeursRepriseTests
{
    private static readonly Dictionary<string, string> Fichiers = new(StringComparer.OrdinalIgnoreCase)
    {
        [@"C:\Program Files\PostgreSQL\18\data\postgresql.conf"] = "#port = 5432\nport = 5433\t\t\t\t# (change requires restart)\nmax_connections = 100\n",
        [@"C:\Program Files\PostgreSQL\16\data\postgresql.conf"] = "#port = 5432                            # (change requires restart)\n",
        [@"C:\Program Files\MariaDB 11.8\data\my.ini"] = "[client]\nport=3399\n[mysqld]\ndatadir=C:/Program Files/MariaDB 11.8/data\nport=3307\n",
        [@"C:\ProgramData\MySQL\MySQL Server 8.0\my.ini"] = "[mysqld]\n# port=9999\n",
        [@"C:\Program Files\Firebird\Firebird_5_0\firebird.conf"] = "#RemoteServicePort = 3050\nRemoteServicePort = 3051\n",
        [@"C:\Program Files\Firebird\Firebird_5_0\databases.conf"] =
            "employee.fdb = $(dir_sampleDb)/employee.fdb\nemployee = $(dir_sampleDb)/employee.fdb\nsecurity.db = $(dir_secDb)/security5.fdb\n{\n\tRemoteAccess = false\n}\n" +
            "medic = C:\\AncienLogiciel\\MedicFB\\MEDIC.FDB\n# ancienne = C:\\Vieux\\VIEUX.FDB\nstock = \"D:\\Donnees\\STOCK.FDB\"\n"
    };

    private static IReadOnlyList<ServeurDetecte> Reconnaitre(params ServiceWindows[] services) =>
        DetectionServeurs.Reconnaitre(services, f => Fichiers.GetValueOrDefault(f), i => i == "SQLEXPRESS" ? null : i == "COMPTA" ? 1450 : null);

    [Fact]
    public void Les_services_des_moteurs_courants_sont_reconnus_avec_leur_port_et_les_autres_ignores()
    {
        var trouves = Reconnaitre(
            new("postgresql-x64-18", "\"C:\\Program Files\\PostgreSQL\\18\\bin\\pg_ctl.exe\" runservice -N \"postgresql-x64-18\" -D \"C:\\Program Files\\PostgreSQL\\18\\data\" -w", 2),
            new("MariaDB", "\"C:\\Program Files\\MariaDB 11.8\\bin\\mysqld.exe\" \"--defaults-file=C:\\Program Files\\MariaDB 11.8\\data\\my.ini\" \"MariaDB\"", 2),
            new("MSSQL$SQLEXPRESS", "\"C:\\Program Files\\Microsoft SQL Server\\MSSQL17.SQLEXPRESS\\MSSQL\\Binn\\sqlservr.exe\" -sSQLEXPRESS", 2),
            new("FirebirdServerDefaultInstance", "\"C:\\Program Files\\Firebird\\Firebird_5_0\\firebird.exe\" -s DefaultInstance", 2),
            new("FirebirdGuardianDefaultInstance", "\"C:\\Program Files\\Firebird\\Firebird_5_0\\fbguard.exe\" -s DefaultInstance", 2),
            new("SQLAgent$SQLEXPRESS", "\"C:\\Program Files\\Microsoft SQL Server\\MSSQL17.SQLEXPRESS\\MSSQL\\Binn\\SQLAGENT.EXE\" -i SQLEXPRESS", 3),
            new("Spooler", @"C:\Windows\System32\spoolsv.exe", 2),
            new("Tracodex API", "\"C:\\Program Files\\Tracodex\\Api\\Tracodex.Api.exe\"", 2));

        Assert.Equal(["FirebirdServerDefaultInstance", "MariaDB", "MSSQL$SQLEXPRESS", "postgresql-x64-18"], trouves.Select(t => t.Service));
        var pg = trouves.Single(t => t.Moteur == MoteurBase.PostgreSql);
        Assert.Equal(("localhost", 5433), (pg.Adresse, pg.Port));
        var maria = trouves.Single(t => t.Moteur == MoteurBase.MariaDb);
        Assert.Equal(3307, maria.Port);    // section [mysqld], pas [client]
        var sql = trouves.Single(t => t.Moteur == MoteurBase.SqlServer);
        Assert.Equal((@"localhost\SQLEXPRESS", (int?)null), (sql.Adresse, sql.Port));
        var fb = trouves.Single(t => t.Moteur == MoteurBase.Firebird);
        Assert.Equal(3051, fb.Port);
        Assert.Equal([@"C:\AncienLogiciel\MedicFB\MEDIC.FDB", @"D:\Donnees\STOCK.FDB"], fb.FichiersBases);
    }

    [Fact]
    public void Sans_reglage_le_port_par_defaut_du_moteur_est_retenu_et_un_service_desactive_est_signale()
    {
        var trouves = Reconnaitre(
            new("postgresql-x64-16", "\"C:\\Program Files\\PostgreSQL\\16\\bin\\pg_ctl.exe\" runservice -N \"postgresql-x64-16\" -D \"C:\\Program Files\\PostgreSQL\\16\\data\" -w", 4),
            new("MySQL80", "\"C:\\Program Files\\MySQL\\MySQL Server 8.0\\bin\\mysqld.exe\" --defaults-file=\"C:\\ProgramData\\MySQL\\MySQL Server 8.0\\my.ini\" MySQL80", 2),
            new("MSSQLSERVER", "\"C:\\Program Files\\Microsoft SQL Server\\MSSQL16.MSSQLSERVER\\MSSQL\\Binn\\sqlservr.exe\" -sMSSQLSERVER", 2),
            new("MSSQL$COMPTA", "\"C:\\Program Files\\Microsoft SQL Server\\MSSQL16.COMPTA\\MSSQL\\Binn\\sqlservr.exe\" -sCOMPTA", 2));

        var pg = trouves.Single(t => t.Moteur == MoteurBase.PostgreSql);
        Assert.Equal(5432, pg.Port);
        Assert.True(pg.Desactive);
        var mysql = trouves.Single(t => t.Moteur == MoteurBase.MySql);
        Assert.Equal(3306, mysql.Port);
        Assert.Equal("localhost", trouves.Single(t => t.Service == "MSSQLSERVER").Adresse);
        Assert.Equal(1450, trouves.Single(t => t.Service == "MSSQL$COMPTA").Port);
    }

    [Fact]
    public void Les_moteurs_sans_pilote_courant_sont_seulement_signales_avec_ce_qu_il_faut_installer()
    {
        var trouves = Reconnaitre(new("OracleServiceXE", @"C:\app\oracle\product\21c\dbhomeXE\bin\ORACLE.EXE XE", 2),
            new("SQLANYs_Pharma", @"C:\Program Files\SQL Anywhere 17\Bin64\dbsrv17.exe -hvSQLANYs_Pharma", 2),
            new("psqlWGE", @"C:\Program Files (x86)\Actian\PSQL\bin\w3dbsmgr.exe", 2),
            new("HFSQL", @"C:\Program Files\PC SOFT\HFSQL\manta64.exe", 2));

        Assert.Equal([MoteurBase.Hfsql, MoteurBase.Oracle, MoteurBase.SqlAnywhere, MoteurBase.Pervasive], trouves.Select(t => t.Moteur).Order());
        Assert.All(trouves.Where(t => t.Moteur != MoteurBase.Hfsql), t => Assert.False(t.Lisible));
        Assert.All(trouves, t => Assert.False(string.IsNullOrWhiteSpace(t.Remarque)));
    }

    [Fact]
    public void Les_sources_proposees_donnent_le_pilote_installe_le_serveur_et_le_port_mais_jamais_de_chaine_sans_pilote()
    {
        var trouves = Reconnaitre(
            new("postgresql-x64-18", "\"C:\\Program Files\\PostgreSQL\\18\\bin\\pg_ctl.exe\" runservice -N \"postgresql-x64-18\" -D \"C:\\Program Files\\PostgreSQL\\18\\data\" -w", 2),
            new("MariaDB", "\"C:\\Program Files\\MariaDB 11.8\\bin\\mysqld.exe\" \"--defaults-file=C:\\Program Files\\MariaDB 11.8\\data\\my.ini\" \"MariaDB\"", 2),
            new("MSSQL$SQLEXPRESS", "\"C:\\Program Files\\Microsoft SQL Server\\MSSQL17.SQLEXPRESS\\MSSQL\\Binn\\sqlservr.exe\" -sSQLEXPRESS", 2),
            new("FirebirdServerDefaultInstance", "\"C:\\Program Files\\Firebird\\Firebird_5_0\\firebird.exe\" -s DefaultInstance", 2));
        string[] pilotes = ["SQL Server", "ODBC Driver 17 for SQL Server", "PostgreSQL ANSI(x64)", "PostgreSQL Unicode(x64)", "MySQL ODBC 9.5 ANSI Driver",
            "MySQL ODBC 9.5 Unicode Driver", "Firebird/InterBase(r) driver"];

        var sources = SourceOdbc.SourcesServeurs(trouves, pilotes, p => p is null ? null : p == 5433).ToList();

        Assert.All(sources, s => Assert.Equal("serveur", s.Origine));
        var pg = sources.Single(s => s.Libelle.Contains("PostgreSQL"));
        Assert.Equal("Driver={PostgreSQL Unicode(x64)};Server=localhost;Port=5433;", pg.ChaineConnexion);
        Assert.Contains("répond sur le port 5433", pg.Remarque);
        var sql = sources.Single(s => s.Libelle.Contains("SQL Server"));
        Assert.Equal(@"Driver={ODBC Driver 17 for SQL Server};Server=localhost\SQLEXPRESS;", sql.ChaineConnexion);   // le pilote récent avant l'ancien
        Assert.Contains("SQL Server Browser", sql.Remarque);
        var maria = sources.Single(s => s.Libelle.Contains("MariaDB"));
        Assert.Equal("Driver={MySQL ODBC 9.5 Unicode Driver};Server=localhost;Port=3307;", maria.ChaineConnexion);
        Assert.Contains("ne répond pas", maria.Remarque);
        Assert.Equal(@"Driver={Firebird/InterBase(r) driver};Dbname=C:\AncienLogiciel\MedicFB\MEDIC.FDB;",
            sources.Single(s => s.Emplacement == @"C:\AncienLogiciel\MedicFB\MEDIC.FDB").ChaineConnexion);

        Assert.Equal(@"Driver={ODBC Driver 18 for SQL Server};Server=localhost\SQLEXPRESS;TrustServerCertificate=yes;",
            SourceOdbc.ChaineServeur("ODBC Driver 18 for SQL Server", MoteurBase.SqlServer, @"localhost\SQLEXPRESS"));

        var sansPilote = SourceOdbc.SourcesServeurs(trouves, ["SQL Server"], _ => true).Single(s => s.Libelle.Contains("PostgreSQL"));
        Assert.Null(sansPilote.ChaineConnexion);
        Assert.Contains("psqlODBC", sansPilote.Remarque);
    }

    [Theory]
    [InlineData("\"C:\\a b\\x.exe\" -D \"C:\\d e\"", "-D", "C:\\d e")]
    [InlineData("C:\\pg\\bin\\pg_ctl.exe runservice -D C:\\pg\\data -w", "-D", "C:\\pg\\data")]
    [InlineData("C:\\pg\\bin\\pg_ctl.exe runservice -w", "-D", null)]
    public void Les_options_courtes_sont_lues_avec_ou_sans_guillemets(string ligne, string option, string? attendu) =>
        Assert.Equal(attendu, DetectionServeurs.Option(ligne, option));

    [Theory]
    [InlineData("\"C:\\m\\mysqld.exe\" \"--defaults-file=C:\\a b\\my.ini\" \"MariaDB\"", "C:\\a b\\my.ini")]
    [InlineData("\"C:\\m\\mysqld.exe\" --defaults-file=\"C:\\a b\\my.ini\" MySQL80", "C:\\a b\\my.ini")]
    [InlineData("C:\\m\\mysqld.exe --defaults-file=C:\\m\\my.ini MySQL", "C:\\m\\my.ini")]
    [InlineData("C:\\m\\mysqld.exe MySQL", null)]
    public void Le_fichier_de_reglages_de_MySQL_ou_MariaDB_est_lu_quelle_que_soit_la_place_des_guillemets(string ligne, string? attendu) =>
        Assert.Equal(attendu, DetectionServeurs.OptionLongue(ligne, "--defaults-file"));

    [Fact]
    public void La_base_de_Pharma_Officine_ne_peut_pas_etre_lue_comme_ancienne_base_ni_proposee()
    {
        // Contrôle de source : la garde est dans l'ouverture de connexion, la liste des bases écarte la même base
        var code = File.ReadAllText(Path.Combine(ScriptsRejouablesTests.RacineDepot(), "src", "Pharma.Infrastructure", "Reprise", "SourceOdbc.cs"));
        Assert.Contains("SELECT current_database()", code);
        Assert.Contains("!string.Equals(b, basePharmaOfficine, StringComparison.OrdinalIgnoreCase)", code);
        var di = File.ReadAllText(Path.Combine(ScriptsRejouablesTests.RacineDepot(), "src", "Pharma.Infrastructure", "DependencyInjection.cs"));
        Assert.Contains("new Reprise.SourceOdbc(new NpgsqlConnectionStringBuilder(options.ChaineConnexion).Database)", di);
    }
}
