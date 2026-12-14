using System.Globalization;
using System.Text.RegularExpressions;

namespace Pharma.Outils;

/// <summary>Recherche des outils PostgreSQL installés (psql, pg_dump, pg_restore) : version la plus récente de « Program Files\PostgreSQL ».</summary>
public static class InstallationPostgres
{
    /// <summary>Dossier bin de la version la plus récente qui contient <paramref name="exeRequis"/>, ou null.</summary>
    public static string? Chercher(ISysteme systeme, string exeRequis)
    {
        var racine = Path.Combine(systeme.DossierProgramFiles, "PostgreSQL");
        if (!Directory.Exists(racine)) return null;
        return Directory.EnumerateDirectories(racine)
            .Where(d => File.Exists(Path.Combine(d, "bin", exeRequis)))
            .OrderByDescending(d => NumeroVersion(Path.GetFileName(d)))
            .Select(d => Path.Combine(d, "bin"))
            .FirstOrDefault();
    }

    /// <summary>
    /// « 16 », « 17.2 », « 9.6 » : version majeure d'abord, puis mineure (majeure × 1000 + mineure). Revue : « 9.6 » devenait 906 et passait
    /// devant « 18 », les outils prenaient alors un ancien PostgreSQL installé à côté.
    /// </summary>
    public static long NumeroVersion(string nom)
    {
        var parties = nom.Split('.');
        static long Nombre(string s) => long.TryParse(Regex.Replace(s, @"\D", ""), NumberStyles.None, CultureInfo.InvariantCulture, out var n) ? n : 0;
        return Nombre(parties[0]) * 1000 + (parties.Length > 1 ? Math.Min(Nombre(parties[1]), 999) : 0);
    }

    /// <summary>Dossier d'un programme trouvé dans le PATH, ou null.</summary>
    public static string? DansPath(ISysteme systeme, string exe) =>
        (systeme.Variable("PATH") ?? "").Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .FirstOrDefault(d => File.Exists(Path.Combine(d.Trim('"'), exe)))?.Trim('"');
}

/// <summary>Résultat d'un outil PostgreSQL : code, lignes de sortie normale (<see cref="Valeurs"/>) et d'erreur (<see cref="Messages"/>).</summary>
public sealed record SortiePg(int Code, IReadOnlyList<string> Valeurs, IReadOnlyList<string> Messages)
{
    public IReadOnlyList<string> Lignes => [.. Valeurs, .. Messages];
    public string Texte => string.Join("\n", Lignes);
}

/// <summary>
/// Fonctions communes aux commandes de base de données (port de scripts\mep\outils_mep.ps1). Aucun mot de passe en paramètre ni écrit sur
/// disque : un mot de passe saisi reste en mémoire du processus et part à psql / pg_dump par la variable PGPASSWORD du processus ENFANT seulement.
/// Si PGPASSWORD est déjà défini ou si un fichier pgpass.conf existe, rien n'est demandé.
/// </summary>
public sealed class OutilsPostgres(ContexteOutil contexte)
{
    /// <summary>
    /// Numéros de database\migration\officine jamais attribués (113, 119, 244, 245) ou RÉSERVÉS à un lot futur (213 : promotions Tracodex Qarib) (docs/base-de-donnees.md, « Numérotation »).
    /// Le lot qui crée le script 213 retire ce numéro de la liste (ici, outils_mep.ps1 et RevueBaseScriptsTests).
    /// </summary>
    public static readonly int[] NumerosNonAttribues = [113, 119, 213, 244, 245];

    private readonly Dictionary<string, string> _motsDePasse = new(StringComparer.Ordinal);
    private bool _simulation;
    private string _hote = "localhost";
    private int _port = 5432;
    public string Psql { get; private set; } = "";
    public string PgDump { get; private set; } = "";
    public string PgRestore { get; private set; } = "";

    public bool MotDePasseConnu(string compte) => _motsDePasse.ContainsKey(compte);
    public string MotDePasse(string compte) => _motsDePasse[compte];

    public void Initialiser(string pgBin, string hote, int port, bool simulation)
    {
        _simulation = simulation;
        _hote = hote;
        _port = port;
        if (string.IsNullOrEmpty(pgBin))
            pgBin = InstallationPostgres.Chercher(contexte.Systeme, "psql.exe") ?? InstallationPostgres.DansPath(contexte.Systeme, "psql.exe") ?? "";
        if (pgBin.Length == 0) throw new ExceptionOutil("PostgreSQL introuvable (C:\\Program Files\\PostgreSQL ou variable PATH). Préciser -PgBin.");
        Psql = Path.Combine(pgBin, "psql.exe");
        PgDump = Path.Combine(pgBin, "pg_dump.exe");
        PgRestore = Path.Combine(pgBin, "pg_restore.exe");
        foreach (var o in new[] { Psql, PgDump, PgRestore })
            if (!File.Exists(o)) throw new ExceptionOutil($"Outil introuvable : {o} (préciser -PgBin, dossier bin de PostgreSQL).");
        contexte.Ok($"PostgreSQL : {pgBin}");
    }

    public bool ConnexionSansSaisie()
    {
        if (!string.IsNullOrEmpty(contexte.Systeme.Variable("PGPASSWORD"))) return true;
        var fichier = contexte.Systeme.Variable("PGPASSFILE") is { Length: > 0 } f ? f : Path.Combine(contexte.Systeme.DossierAppData, "postgresql", "pgpass.conf");
        return File.Exists(fichier);
    }

    /// <summary>Demande (une fois) le mot de passe d'un compte PostgreSQL, sauf si pgpass.conf / PGPASSWORD le fournissent. En simulation : rien n'est demandé (faux).</summary>
    public bool DemanderMotDePasse(string compte, string? invite = null)
    {
        if (_motsDePasse.ContainsKey(compte)) return true;
        if (ConnexionSansSaisie()) return true;
        if (_simulation) return false;
        var clair = contexte.Saisie.DemanderSecret(invite ?? $"Mot de passe PostgreSQL du compte {compte}");
        if (clair.Length == 0) throw new ExceptionOutil($"Mot de passe vide pour le compte {compte}.");
        _motsDePasse[compte] = clair;
        return true;
    }

    public void RetenirMotDePasse(string compte, string clair) => _motsDePasse[compte] = clair;

    /// <summary>Lance un outil PostgreSQL ; le mot de passe du compte (s'il est connu) passe par PGPASSWORD, dans le processus enfant seulement.</summary>
    public async Task<SortiePg> LancerAsync(string outil, string? compte, IReadOnlyList<string> arguments, string? entree, CancellationToken ct)
    {
        var env = new Dictionary<string, string?>
        {
            // Marqueur de la mutualisation des réglages (script 141) : sans lui, une table imposée par le serveur central refuserait les scripts rejoués
            ["PGOPTIONS"] = "-c client_min_messages=warning -c pharma.reglage_central=on",
            ["PGCLIENTENCODING"] = "UTF8",
        };
        if (compte is not null && _motsDePasse.TryGetValue(compte, out var mdp)) env["PGPASSWORD"] = mdp;
        var r = await contexte.Lanceur.LancerAsync(new DemandeProcessus(outil, arguments) { Environnement = env, Entree = entree }, ct);
        return new SortiePg(r.Code, r.Sortie, r.Erreur.Where(l => l.Trim().Length > 0).ToList());
    }

    /// <summary>psql avec ON_ERROR_STOP. <paramref name="role"/> : « SET ROLE » exécuté dans la même session, avant -c / -f.</summary>
    public async Task<SortiePg> PsqlAsync(string compte, string baseNom, IEnumerable<string> arguments, CancellationToken ct,
        string? role = null, string? entree = null, bool tolerant = false)
    {
        var a = new List<string> { "-h", _hote, "-p", _port.ToString(CultureInfo.InvariantCulture), "-U", compte, "-d", baseNom, "-w", "-X", "-q", "-v", "ON_ERROR_STOP=1" };
        if (!string.IsNullOrEmpty(role)) a.AddRange(["-c", $"SET ROLE {role}"]);
        a.AddRange(arguments);
        var r = await LancerAsync(Psql, compte, a, entree, ct);
        if (r.Code != 0 && !tolerant) throw new ExceptionOutil($"psql a échoué (compte {compte}, base {baseNom}) :\n{r.Texte}");
        return r;
    }

    /// <summary>
    /// Revue n° 110 : valeurs passées en variables psql (« \set » sur l'entrée standard, :'nom' dans le SQL), jamais collées dans le texte
    /// de la requête (même schéma que basculer-pc-secours).
    /// </summary>
    public static string EntreeAvecVariables(string sql, IReadOnlyDictionary<string, string> variables) =>
        string.Join("\n", [.. variables.Select(kv => $"\\set {kv.Key} '" + kv.Value.Replace("\\", "\\\\").Replace("'", "''") + "'"), sql]);

    /// <summary>Valeur unique renvoyée par une requête paramétrée par des variables psql (:'nom'), nettoyée.</summary>
    public async Task<string> ScalaireAsync(string compte, string baseNom, string sql, IReadOnlyDictionary<string, string> variables, CancellationToken ct)
    {
        var r = await PsqlAsync(compte, baseNom, ["-tA", "-f", "-"], ct, entree: EntreeAvecVariables(sql, variables));
        return string.Join("\n", r.Valeurs.Where(v => v != "")).Trim();
    }

    /// <summary>Valeur unique renvoyée par une requête (psql -tA), nettoyée.</summary>
    public async Task<string> ScalaireAsync(string compte, string baseNom, string sql, CancellationToken ct, string? role = null)
    {
        var r = await PsqlAsync(compte, baseNom, ["-tAc", sql], ct, role);
        return string.Join("\n", r.Valeurs.Where(v => v != "")).Trim();
    }

    public static void ControlerNomBase(string nom)
    {
        if (!Regex.IsMatch(nom, "^[a-z][a-z0-9_]{0,62}$"))
            throw new ExceptionOutil($"Nom de base invalide « {nom} » : minuscules, chiffres et _ seulement, 63 caractères au plus, première lettre alphabétique.");
    }

    /// <summary>Scripts numérotés « NNN_*.sql » (jamais « 101b », « 111b »… : ils se lancent à part), dans l'ordre des numéros.</summary>
    public static IReadOnlyList<FileInfo> ScriptsNumerotes(string dossier)
    {
        if (!Directory.Exists(dossier)) throw new ExceptionOutil($"Dossier de scripts introuvable : {dossier}");
        var liste = new DirectoryInfo(dossier).GetFiles("*.sql").Where(f => Regex.IsMatch(f.Name, @"^\d{3}_")).OrderBy(Numero).ToList();
        if (liste.Count == 0) throw new ExceptionOutil($"Aucun script numéroté (NNN_*.sql) dans {dossier}");
        return liste;
    }

    public static int Numero(FileInfo f) => int.Parse(f.Name[..3], CultureInfo.InvariantCulture);

    /// <summary>La suite numérotée doit être sans trou ni doublon, hors numéros non attribués.</summary>
    public static void ControlerSuiteSansTrou(IReadOnlyList<FileInfo> scripts, IReadOnlyCollection<int>? nonAttribues = null)
    {
        nonAttribues ??= NumerosNonAttribues;
        var numeros = scripts.Select(Numero).ToList();
        var doublons = numeros.GroupBy(n => n).Where(g => g.Count() > 1).Select(g => g.Key.ToString(CultureInfo.InvariantCulture)).ToList();
        if (doublons.Count > 0) throw new ExceptionOutil($"Suite des scripts : numéro(s) en double : {string.Join(", ", doublons)}.");
        var interdits = numeros.Where(nonAttribues.Contains).ToList();
        if (interdits.Count > 0)
            throw new ExceptionOutil($"Suite des scripts : le(s) numéro(s) {string.Join(", ", interdits)} figurent dans la liste des numéros non attribués (OutilsPostgres.NumerosNonAttribues) mais un script existe : mettre la liste à jour.");
        var manquants = Enumerable.Range(1, numeros.Max()).Where(n => !nonAttribues.Contains(n) && !numeros.Contains(n)).Select(n => n.ToString("000", CultureInfo.InvariantCulture)).ToList();
        if (manquants.Count > 0) throw new ExceptionOutil($"Suite des scripts interrompue : numéro(s) manquant(s) {string.Join(", ", manquants)} (ni script, ni numéro non attribué).");
    }

    /// <summary>L'en-tête d'un fichier d'init doit citer « 001 à NNN » avec NNN = dernier script numéroté.</summary>
    public static void ControlerEnteteInit(string fichier, string dernier)
    {
        if (!File.Exists(fichier)) throw new ExceptionOutil($"Fichier d'init introuvable : {fichier}");
        var debut = string.Join("\n", File.ReadLines(fichier).Take(80));
        if (!Regex.IsMatch(debut, "001 à " + Regex.Escape(dernier) + @"\b"))
            throw new ExceptionOutil($"L'en-tête de {Path.GetFileName(fichier)} ne cite pas « 001 à {dernier} » : l'init est en retard sur les scripts de database\\migration\\officine. Rien n'a été fait. Voir le développeur.");
    }

    /// <summary>Enveloppe des commandes de base : durée, message d'échec, code de retour 0 ou 1 (comme Invoke-Principal).</summary>
    public static async Task<int> PrincipalAsync(ContexteOutil contexte, Func<Task> corps)
    {
        var debut = contexte.Systeme.Maintenant();
        try
        {
            await corps();
            contexte.Sortie.EcrireLigne();
            contexte.Sortie.EcrireLigne(string.Format(CultureInfo.CurrentCulture, "Terminé en {0:N0} s.", (contexte.Systeme.Maintenant() - debut).TotalSeconds));
            return 0;
        }
        catch (ExceptionOutil e)
        {
            contexte.Sortie.EcrireLigne();
            contexte.Sortie.EcrireLigne("ÉCHEC : " + e.Message, CouleurSortie.Rouge);
            contexte.Sortie.EcrireLigne("Aucun mot de passe n'est conservé. Voir docs\\scripts-base-de-donnees.md, section « En cas d'échec ».", CouleurSortie.Rouge);
            return 1;
        }
    }
}
