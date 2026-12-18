using System.Net.Sockets;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace Pharma.Infrastructure.Reprise;

/// <summary>Moteurs de base reconnus parmi les services Windows du PC serveur.</summary>
public enum MoteurBase { SqlServer, PostgreSql, MariaDb, MySql, Firebird, InterBase, Hfsql, Oracle, SqlAnywhere, Pervasive }

/// <summary>Service Windows tel que lu dans le registre : nom, ligne de commande (ImagePath) et mode de démarrage (2 auto, 3 manuel, 4 désactivé).</summary>
public sealed record ServiceWindows(string Nom, string? LigneCommande, int Demarrage);

/// <summary>
/// Serveur de base trouvé. Adresse : ce qu'on écrit dans « Serveur » (.\INSTANCE pour SQL Server, localhost sinon) ; Port : null si inconnu ou
/// celui par défaut d'une instance SQL Server ; MotsClesPilote : noms de pilotes ODBC qui conviennent, du préféré au moins bon ;
/// FichiersBases : bases déclarées par le serveur lui-même (alias Firebird), vide sinon ; Lisible : faux pour les moteurs seulement signalés.
/// </summary>
public sealed record ServeurDetecte(MoteurBase Moteur, string Service, string Libelle, string Adresse, int? Port, IReadOnlyList<string> MotsClesPilote,
    bool Desactive, IReadOnlyList<string> FichiersBases, bool Lisible, string? Remarque = null);

/// <summary>
/// Reconnaissance des serveurs de base installés d'après les services Windows (lecture seule : noms, lignes de commande, fichiers de
/// configuration des moteurs). Aucun accès au réseau, aucune connexion : la lecture des fichiers et du registre de SQL Server est passée
/// en paramètre, ce qui la rend vérifiable hors Windows.
/// </summary>
public static partial class DetectionServeurs
{
    /// <param name="lireFichier">Contenu d'un fichier de configuration (null : absent ou illisible).</param>
    /// <param name="portSqlServer">Port TCP fixe d'une instance SQL Server (registre), null si dynamique ou inconnu.</param>
    public static IReadOnlyList<ServeurDetecte> Reconnaitre(IEnumerable<ServiceWindows> services, Func<string, string?> lireFichier,
        Func<string, int?> portSqlServer)
    {
        var trouves = new List<ServeurDetecte>();
        foreach (var s in services.OrderBy(s => s.Nom, StringComparer.OrdinalIgnoreCase))
        {
            var d = Reconnaitre(s, lireFichier, portSqlServer);
            if (d is not null) trouves.Add(d);
        }
        return trouves;
    }

    public static ServeurDetecte? Reconnaitre(ServiceWindows s, Func<string, string?> lireFichier, Func<string, int?> portSqlServer)
    {
        var nom = s.Nom;
        bool Commence(string p) => nom.StartsWith(p, StringComparison.OrdinalIgnoreCase);
        var off = s.Demarrage == 4;
        var exe = Executable(s.LigneCommande);

        // SQL Server : MSSQLSERVER (instance par défaut) ou MSSQL$<instance> ; pas l'agent, ni Reporting, ni Analysis
        if (nom.Equals("MSSQLSERVER", StringComparison.OrdinalIgnoreCase) || Commence("MSSQL$"))
        {
            var instance = nom.Contains('$') ? nom[(nom.IndexOf('$') + 1)..] : null;
            var adresse = instance is null ? "localhost" : $@"localhost\{instance}";
            var port = portSqlServer(instance ?? "MSSQLSERVER");
            return new(MoteurBase.SqlServer, nom, instance is null ? "SQL Server (instance par défaut)" : $"SQL Server (instance {instance})",
                adresse, port, ["ODBC Driver 18 for SQL Server", "ODBC Driver 17 for SQL Server", "SQL Server Native Client", "SQL Server"], off, [], true);
        }
        if (Commence("postgresql"))
        {
            var dossierDonnees = Option(s.LigneCommande, "-D");
            var port = dossierDonnees is null ? null : Parametre(lireFichier(Path.Combine(dossierDonnees, "postgresql.conf")), "port");
            return new(MoteurBase.PostgreSql, nom, $"PostgreSQL ({nom})", "localhost", port ?? 5432, ["PostgreSQL Unicode(x64)", "PostgreSQL Unicode", "PostgreSQL"],
                off, [], true);
        }
        if (exe is not null && (exe.EndsWith("mysqld.exe", StringComparison.OrdinalIgnoreCase) || exe.EndsWith("mariadbd.exe", StringComparison.OrdinalIgnoreCase))
            || Commence("MariaDB") || Commence("MySQL"))
        {
            var mariaDb = nom.Contains("MariaDB", StringComparison.OrdinalIgnoreCase) || (exe ?? "").Contains("MariaDB", StringComparison.OrdinalIgnoreCase)
                || (exe ?? "").EndsWith("mariadbd.exe", StringComparison.OrdinalIgnoreCase);
            var ini = OptionLongue(s.LigneCommande, "--defaults-file");
            var port = ini is null ? null : ParametreSection(lireFichier(ini), "mysqld", "port");
            return new(mariaDb ? MoteurBase.MariaDb : MoteurBase.MySql, nom, $"{(mariaDb ? "MariaDB" : "MySQL")} ({nom})", "localhost", port ?? 3306,
                mariaDb ? ["MariaDB ODBC", "MySQL ODBC 9", "MySQL ODBC 8", "MySQL ODBC"] : ["MySQL ODBC 9", "MySQL ODBC 8", "MySQL ODBC", "MariaDB ODBC"], off, [], true);
        }
        if (Commence("FirebirdServer") || Commence("FirebirdGuardian") || Commence("Firebird") || Commence("InterBase"))
        {
            // Le gardien (Guardian) relance le serveur : un seul des deux suffit, celui du serveur
            if (Commence("FirebirdGuardian")) return null;
            var interbase = Commence("InterBase");
            var dossier = exe is null ? null : Path.GetDirectoryName(exe);
            var port = dossier is null ? null : Parametre(lireFichier(Path.Combine(dossier, interbase ? "ibconfig" : "firebird.conf")), "RemoteServicePort");
            var bases = dossier is null || interbase ? [] : AliasFirebird(lireFichier(Path.Combine(dossier, "databases.conf")) ?? lireFichier(Path.Combine(dossier, "aliases.conf")));
            return new(interbase ? MoteurBase.InterBase : MoteurBase.Firebird, nom, interbase ? $"InterBase ({nom})" : $"Firebird ({nom})", "localhost", port ?? 3050,
                interbase ? ["InterBase"] : ["Firebird", "InterBase"], off, bases, true,
                "Une base Firebird est un fichier .fdb : choisissez-la ci-dessous, ou indiquez son dossier dans « Dossier de l’ancien logiciel »");
        }
        if (Commence("HFSQL") || Commence("Manta"))
            return new(MoteurBase.Hfsql, nom, $"HFSQL client/serveur ({nom})", "localhost", 4900, ["HFSQL"], off, [], true,
                "Pilote ODBC HFSQL fourni par PC SOFT ; utilisateur et mot de passe de l’ancien logiciel");
        if (Commence("OracleService"))
            return new(MoteurBase.Oracle, nom, $"Oracle (base {nom["OracleService".Length..]})", "localhost", 1521, ["Oracle in", "Oracle"], off, [], false,
                "Base Oracle : installer le client Oracle 64 bits (pilote ODBC), puis déclarer une source ODBC");
        if (Commence("SQLANY") || Commence("SQL Anywhere") || Commence("ASANY"))
            return new(MoteurBase.SqlAnywhere, nom, $"SQL Anywhere ({nom})", "localhost", 2638, ["SQL Anywhere"], off, [], false,
                "Base SQL Anywhere (Sybase) : déclarer une source ODBC avec le pilote SQL Anywhere fourni avec l’ancien logiciel");
        if (Commence("psqlWGE") || Commence("Pervasive") || Commence("Actian"))
            return new(MoteurBase.Pervasive, nom, $"Pervasive / Actian Zen ({nom})", "localhost", 1583, ["Pervasive", "Actian"], off, [], false,
                "Base Pervasive (Btrieve) : déclarer une source ODBC avec le pilote Pervasive ou Actian Zen");
        return null;
    }

    /// <summary>Chemin de l'exécutable d'une ligne de commande de service (entre guillemets ou jusqu'à « .exe »).</summary>
    public static string? Executable(string? ligne)
    {
        if (string.IsNullOrWhiteSpace(ligne)) return null;
        var l = ligne.Trim();
        if (l.StartsWith('"')) { var fin = l.IndexOf('"', 1); return fin > 1 ? l[1..fin] : null; }
        var i = l.IndexOf(".exe", StringComparison.OrdinalIgnoreCase);
        return i > 0 ? l[..(i + 4)] : l.Split(' ')[0];
    }

    /// <summary>Valeur d'une option courte (« -D "C:\…" » ou « -D C:\… »).</summary>
    public static string? Option(string? ligne, string option)
    {
        if (ligne is null) return null;
        var m = Regex.Match(ligne, $@"(?:^|\s){Regex.Escape(option)}\s+(?:""(?<v>[^""]+)""|(?<v>\S+))");
        return m.Success ? m.Groups["v"].Value : null;
    }

    /// <summary>Valeur d'une option longue (« --defaults-file=… », guillemets autour de l'option entière ou de sa valeur).</summary>
    public static string? OptionLongue(string? ligne, string option)
    {
        if (ligne is null) return null;
        var o = Regex.Escape(option);
        // « "--defaults-file=C:\a b\my.ini" » (option entière entre guillemets), « --defaults-file="C:\a b\my.ini" » ou sans espace
        var m = Regex.Match(ligne, $@"""{o}=(?<v>[^""]+)""|{o}=""(?<v>[^""]+)""|{o}=(?<v>[^""\s]+)");
        return m.Success ? m.Groups["v"].Value : null;
    }

    /// <summary>Paramètre entier « nom = valeur » d'un fichier de configuration (lignes commentées par # ignorées) ; le dernier l'emporte.</summary>
    public static int? Parametre(string? texte, string nom)
    {
        if (texte is null) return null;
        int? v = null;
        foreach (var brute in texte.Split('\n'))
        {
            var ligne = brute.Split('#')[0].Trim();
            var m = Regex.Match(ligne, $@"^{Regex.Escape(nom)}\s*=\s*'?(\d+)'?\s*$", RegexOptions.IgnoreCase);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var n)) v = n;
        }
        return v;
    }

    /// <summary>Paramètre entier d'une section d'un fichier .ini (my.ini : [mysqld] port=3306).</summary>
    public static int? ParametreSection(string? texte, string section, string nom)
    {
        if (texte is null) return null;
        string? courante = null;
        int? v = null;
        foreach (var brute in texte.Split('\n'))
        {
            var ligne = brute.Split('#', ';')[0].Trim();
            if (ligne.StartsWith('[') && ligne.EndsWith(']')) { courante = ligne[1..^1].Trim(); continue; }
            if (!string.Equals(courante, section, StringComparison.OrdinalIgnoreCase)) continue;
            var m = Regex.Match(ligne, $@"^{Regex.Escape(nom)}\s*=\s*(\d+)$", RegexOptions.IgnoreCase);
            if (m.Success && int.TryParse(m.Groups[1].Value, out var n)) v = n;
        }
        return v;
    }

    /// <summary>
    /// Fichiers déclarés dans databases.conf (Firebird 3 et suivants) ou aliases.conf : « alias = C:\…\BASE.FDB », lignes et blocs de
    /// réglages ignorés. Les bases du moteur lui-même (security*.fdb, employee.fdb d'exemple) sont écartées.
    /// </summary>
    public static IReadOnlyList<string> AliasFirebird(string? texte)
    {
        if (texte is null) return [];
        var fichiers = new List<string>();
        var profondeur = 0;
        foreach (var brute in texte.Split('\n'))
        {
            var ligne = brute.Split('#')[0].Trim();
            if (ligne.StartsWith('{')) { profondeur++; continue; }
            if (ligne.StartsWith('}')) { profondeur = Math.Max(0, profondeur - 1); continue; }
            if (profondeur > 0) continue;
            var m = Regex.Match(ligne, @"^[^=]+=\s*(?<v>.+?)\s*$");
            if (!m.Success) continue;
            var chemin = m.Groups["v"].Value.Trim('"');
            if (chemin.StartsWith('$')) continue;           // $(dir_secDb)/security5.fdb… : base du moteur
            var f = Path.GetFileName(chemin.Replace('/', '\\').Split('\\')[^1]);
            if (f.StartsWith("security", StringComparison.OrdinalIgnoreCase) || f.Equals("employee.fdb", StringComparison.OrdinalIgnoreCase)) continue;
            if (!fichiers.Contains(chemin, StringComparer.OrdinalIgnoreCase)) fichiers.Add(chemin);
        }
        return fichiers;
    }

    /// <summary>
    /// Pilote ODBC installé qui convient au serveur (premier mot-clé trouvé), null si aucun. À mot-clé égal, la version Unicode
    /// passe avant la version ANSI (accents des anciennes bases ; constaté : « MySQL ODBC 9.5 ANSI Driver » listé avant l'Unicode).
    /// </summary>
    public static string? Pilote(ServeurDetecte s, IReadOnlyList<string> installes)
    {
        foreach (var motCle in s.MotsClesPilote)
        {
            var possibles = installes.Where(p => p.Contains(motCle, StringComparison.OrdinalIgnoreCase)).ToList();
            if (possibles.Count > 0)
                return possibles.FirstOrDefault(p => p.Contains("Unicode", StringComparison.OrdinalIgnoreCase))
                    ?? possibles.FirstOrDefault(p => !p.Contains("ANSI", StringComparison.OrdinalIgnoreCase)) ?? possibles[0];
        }
        return null;
    }
}

/// <summary>Lecture, sous Windows, des services et de la configuration des moteurs (registre et fichiers), en lecture seule.</summary>
public static class ServeursInstalles
{
    public static IReadOnlyList<ServeurDetecte> Lire()
    {
        if (!OperatingSystem.IsWindows()) return [];
        var services = new List<ServiceWindows>();
        using (var racine = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services"))
        {
            foreach (var nom in racine?.GetSubKeyNames() ?? [])
            {
                try
                {
                    using var cle = racine!.OpenSubKey(nom);
                    if (cle?.GetValue("ImagePath") is not string ligne) continue;
                    services.Add(new ServiceWindows(nom, Environment.ExpandEnvironmentVariables(ligne), cle.GetValue("Start") is int d ? d : 3));
                }
                catch (System.Security.SecurityException) { }    // clé illisible pour le compte du service : ignorée
            }
        }
        return DetectionServeurs.Reconnaitre(services, LireFichier, PortSqlServer);
    }

    private static string? LireFichier(string chemin)
    {
        try { return File.Exists(chemin) ? File.ReadAllText(chemin) : null; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return null; }
    }

    /// <summary>Port TCP fixe de l'instance (Tcp\IPAll\TcpPort), null s'il est dynamique : le service SQL Server Browser répond alors au nom de l'instance.</summary>
    private static int? PortSqlServer(string instance)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var noms = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Microsoft SQL Server\Instance Names\SQL");
            if (noms?.GetValue(instance) is not string id) return null;
            using var tcp = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Microsoft SQL Server\{id}\MSSQLServer\SuperSocketNetLib\Tcp\IPAll");
            return int.TryParse(tcp?.GetValue("TcpPort") as string, out var p) && p > 0 ? p : null;
        }
        catch (System.Security.SecurityException) { return null; }
    }

    /// <summary>Le port répond-il sur ce PC ? (connexion TCP locale, 1 seconde au plus ; null : port inconnu.)</summary>
    public static bool? Repond(int? port)
    {
        if (port is not { } p) return null;
        try
        {
            using var client = new TcpClient();
            return client.ConnectAsync("127.0.0.1", p).Wait(TimeSpan.FromSeconds(1)) && client.Connected;
        }
        catch (Exception e) when (e is SocketException or AggregateException) { return false; }
    }
}
