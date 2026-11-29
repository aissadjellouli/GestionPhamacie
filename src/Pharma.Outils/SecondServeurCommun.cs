using System.Globalization;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Pharma.Outils;

/// <summary>
/// Fonctions communes aux commandes du 2e serveur (port de scripts\second-serveur\commun.ps1, qui n'existe plus). Tout appel de programme
/// passe par <see cref="ILanceurProcessus"/> avec une liste d'arguments ; un mot de passe ne passe que par l'environnement du processus enfant.
/// </summary>
public static class OutilsSecondServeur
{
    public static readonly UTF8Encoding Utf8SansSignature = new(false);

    /// <summary>« Tracodex » sous le dossier parent ; l'ancien « PharmaOfficine » n'est gardé que s'il existe seul (PC de développement).</summary>
    public static string DossierProduit(string parent, string sous = "")
    {
        var nouveau = Path.Combine(parent, "Tracodex");
        var ancien = Path.Combine(parent, "PharmaOfficine");
        var racine = !Path.Exists(nouveau) && Path.Exists(ancien) ? ancien : nouveau;
        return sous.Length > 0 ? Path.Combine(racine, sous) : racine;
    }

    /// <summary>Dossier bin de PostgreSQL : celui donné, sinon la version la plus récente installée.</summary>
    public static string PgBin(ContexteOutil c, string pgBin) =>
        pgBin.Length > 0 ? pgBin
            : InstallationPostgres.Chercher(c.Systeme, "psql.exe") ?? throw new ExceptionOutil("PostgreSQL introuvable dans C:\\Program Files\\PostgreSQL (préciser -PgBin).");

    public static void ControlerIp(string adresse, string message)
    {
        if (!IPAddress.TryParse(adresse, out _)) throw new ExceptionOutil(message);
    }

    public static readonly Regex NomSimple = new("^[a-z_][a-z0-9_]*$", RegexOptions.CultureInvariant);

    public static void Etape(ContexteOutil c, string mode, string texte) => c.Sortie.EcrireLigne(mode + texte);

    public static string Mode(bool essai) => essai ? "[ESSAI : rien n'est modifié] " : "";

    public static string NomOrdinateur(ContexteOutil c) => c.Systeme.Variable("COMPUTERNAME") ?? Environment.MachineName;

    /// <summary>Normalise une ligne de configuration PostgreSQL : sans commentaire, espaces réduits à un seul.</summary>
    public static string NormaliserLigne(string ligne) => Regex.Replace(ligne.Split('#')[0], @"\s+", " ").Trim();

    // ---- Nom de la copie pour la réplication synchrone ---------------------------------------------------------------------

    /// <summary>
    /// « pg_basebackup -R » n'écrit pas application_name dans primary_conninfo : sans lui, le principal (synchronous_standby_names = 'second_serveur')
    /// ne voit jamais la copie comme synchrone. Ajouté à postgresql.auto.conf du dossier de données de la copie AVANT son démarrage, sans signature
    /// UTF-8 ; déjà présent : rien n'est modifié. Rend « ajouté » ou « déjà présent ».
    /// </summary>
    public static string PoserNomCopieSynchrone(string dossierDonnees, string nom = "second_serveur")
    {
        var fichier = Path.Combine(dossierDonnees, "postgresql.auto.conf");
        if (!File.Exists(fichier)) throw new ExceptionOutil($"postgresql.auto.conf introuvable dans {dossierDonnees} (copie créée avec pg_basebackup -R attendue).");
        var lignes = File.ReadAllLines(fichier);
        var trouve = false;
        for (var i = 0; i < lignes.Length; i++)
        {
            var m = Regex.Match(lignes[i], @"^\s*primary_conninfo\s*=\s*'(.*)'\s*$");
            if (!m.Success) continue;
            trouve = true;
            if (Regex.IsMatch(m.Groups[1].Value, @"(^|\s)application_name=")) return "déjà présent";
            lignes[i] = $"primary_conninfo = '{m.Groups[1].Value} application_name={nom}'";
        }
        if (!trouve) throw new ExceptionOutil($"primary_conninfo absent de {fichier} : la copie n'a pas été créée avec pg_basebackup -R.");
        File.WriteAllLines(fichier, lignes, Utf8SansSignature);
        return "ajouté";
    }

    // ---- Empreinte de la clé des jetons ------------------------------------------------------------------------------------

    /// <summary>
    /// Empreinte de la clé des jetons (Jwt__Cle) ou de la clé entre serveurs : 16 caractères hexadécimaux, identique à celle de l'API
    /// (Tracodex.Api.exe --empreinte-jeton et écran « 2e serveur »). HKDF-SHA256 (sel de 32 octets nuls, un seul bloc d'expansion), puis
    /// HMAC du libellé « empreinte-jeton » : jamais un hachage brut de la clé. La clé n'est jamais affichée ni journalisée.
    /// </summary>
    public static string EmpreinteJeton(string cle)
    {
        var utf8 = Encoding.UTF8;
        var prk = HMACSHA256.HashData(new byte[32], utf8.GetBytes(cle));
        byte[] info = [.. utf8.GetBytes("pharmaofficine/empreinte-jeton/v1"), (byte)1];
        var okm = HMACSHA256.HashData(prk, info);
        var mac = HMACSHA256.HashData(okm, utf8.GetBytes("empreinte-jeton"));
        return Convert.ToHexStringLower(mac.AsSpan(0, 8));
    }

    /// <summary>Clé des jetons du principal : saisie masquée, 64 caractères au moins, empreinte comparée à celle du principal ; différente, l'installation s'arrête.</summary>
    public static string LireCleJetonsControlee(ContexteOutil c, string empreintePrincipal)
    {
        if (!Regex.IsMatch(empreintePrincipal, "^[0-9a-f]{16}$")) throw new ExceptionOutil("Empreinte du principal invalide : 16 caractères hexadécimaux en minuscules (Tracodex.Api.exe --empreinte-jeton sur le principal).");
        var cle = c.Saisie.DemanderSecret("Clé des jetons du principal (Jwt__Cle, 64 caractères au moins ; la saisie n'est pas affichée)");
        if (cle.Length < 64) throw new ExceptionOutil("Clé des jetons trop courte (64 caractères au moins) : installation arrêtée.");
        var locale = EmpreinteJeton(cle);
        if (locale != empreintePrincipal)
            throw new ExceptionOutil($"Clé des jetons DIFFÉRENTE de celle du principal (empreinte saisie {locale}, principal {empreintePrincipal}) : ressaisir la clé exacte du coffre. Installation arrêtée.");
        c.Sortie.EcrireLigne($"Clé des jetons identique à celle du principal (empreinte {locale}).");
        return cle;
    }

    /// <summary>Clé entre serveurs (InterServeurs__Cle) : même contrôle, et elle doit être DIFFÉRENTE de la clé des jetons.</summary>
    public static string LireCleInterServeursControlee(ContexteOutil c, string empreintePrincipal, string cleJetons)
    {
        if (!Regex.IsMatch(empreintePrincipal, "^[0-9a-f]{16}$")) throw new ExceptionOutil("Empreinte de la clé entre serveurs du principal invalide : 16 caractères hexadécimaux en minuscules (Tracodex.Api.exe --empreinte-jeton sur le principal, seconde ligne).");
        var cle = c.Saisie.DemanderSecret("Clé entre serveurs du principal (InterServeurs__Cle, 64 caractères au moins ; la saisie n'est pas affichée)");
        if (cle.Length < 64) throw new ExceptionOutil("Clé entre serveurs trop courte (64 caractères au moins) : installation arrêtée.");
        if (string.Equals(cle, cleJetons, StringComparison.Ordinal)) throw new ExceptionOutil("La clé entre serveurs doit être DIFFÉRENTE de la clé des jetons : installation arrêtée.");
        var locale = EmpreinteJeton(cle);
        if (locale != empreintePrincipal)
            throw new ExceptionOutil($"Clé entre serveurs DIFFÉRENTE de celle du principal (empreinte saisie {locale}, principal {empreintePrincipal}) : ressaisir la clé exacte du coffre. Installation arrêtée.");
        c.Sortie.EcrireLigne($"Clé entre serveurs identique à celle du principal (empreinte {locale}).");
        return cle;
    }

    /// <summary>Enregistre un secret dans le fichier protégé des secrets : la valeur passe par l'entrée standard de l'API (ni variable, ni argument).</summary>
    public static async Task<int> DefinirSecretAsync(ContexteOutil c, string exeApi, string nomSecret, string valeur, string compteService, CancellationToken ct)
    {
        var arguments = new List<string> { "--definir-secret", nomSecret };
        if (compteService.Length > 0) arguments.AddRange(["--compte-service", compteService]);
        var r = await c.Lanceur.LancerAsync(new DemandeProcessus(exeApi, arguments) { Entree = valeur + Environment.NewLine, Afficher = true }, ct);
        return r.Code;
    }

    // ---- Dossier de données et services PostgreSQL ---------------------------------------------------------------------------

    /// <summary>Premier service dont le nom commence par « postgresql », ou null.</summary>
    public static async Task<string?> ServicePostgresAsync(ContexteOutil c, CancellationToken ct) =>
        (await ServicesWindows.ListerAsync(c, "postgresql", ct)).FirstOrDefault();

    /// <summary>data_directory lu dans la ligne de commande du service (« -D "..." » ou « -D chemin »).</summary>
    public static async Task<string> DossierDonneesDuServiceAsync(ContexteOutil c, string service, CancellationToken ct)
    {
        var chemin = await ServicesWindows.CheminBinaireAsync(c, service, ct) ?? "";
        var m = Regex.Match(chemin, "-D\\s+\"(?<d>[^\"]+)\"");
        if (m.Success) return m.Groups["d"].Value;
        m = Regex.Match(chemin, @"-D\s+(?<d>\S+)");
        return m.Success ? m.Groups["d"].Value : "";
    }

    /// <summary>Droits du compte du service PostgreSQL sur le nouveau dossier de données (sauf LocalSystem).</summary>
    public static async Task DonnerDroitsAuServiceAsync(ContexteOutil c, string service, string dossierDonnees, CancellationToken ct)
    {
        var compte = await ServicesWindows.CompteAsync(c, service, ct);
        if (!string.IsNullOrEmpty(compte) && compte != "LocalSystem")
            await c.Lanceur.LancerAsync(new DemandeProcessus("icacls.exe", [dossierDonnees, "/grant", $"{compte}:(OI)(CI)F", "/T", "/Q"]), ct);
    }

    /// <summary>Copie de base : pg_basebackup depuis le principal, slot, -R. Le mot de passe passe par PGPASSWORD (processus enfant seulement).</summary>
    public static async Task<int> BaseBackupAsync(ContexteOutil c, string pgBin, string hote, int port, string role, string dossier, string slot, string motDePasse, CancellationToken ct)
    {
        var r = await c.Lanceur.LancerAsync(new DemandeProcessus(Path.Combine(pgBin, "pg_basebackup.exe"),
            ["-h", hote, "-p", port.ToString(CultureInfo.InvariantCulture), "-U", role, "-D", dossier, "-S", slot, "-X", "stream", "-R", "-P", "-w"])
        { Environnement = new Dictionary<string, string?> { ["PGPASSWORD"] = motDePasse }, Afficher = true }, ct);
        return r.Code;
    }

    /// <summary>Version majeure de pg_basebackup (« 16 »), chaîne vide si la commande échoue.</summary>
    public static async Task<string> VersionBaseBackupAsync(ContexteOutil c, string pgBin, CancellationToken ct)
    {
        var r = await c.Lanceur.LancerAsync(new DemandeProcessus(Path.Combine(pgBin, "pg_basebackup.exe"), ["--version"]), ct);
        var ligne = r.Sortie.FirstOrDefault(l => l.Trim().Length > 0) ?? "";
        return Regex.Replace(ligne, @"\D+(\d+).*", "$1");
    }

    public static string Horodatage(ContexteOutil c) => c.Systeme.Maintenant().ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
}

/// <summary>
/// psql sous un compte, par l'entrée standard : les valeurs sont posées par « \set nom 'valeur' » avant le SQL (jamais « -v » sur la ligne de
/// commande, où un guillemet ou le mot de passe seraient visibles ou déformés) ; dans le SQL, :'nom' pour un texte. Résultat brut, une ligne par
/// enregistrement, colonnes séparées par « | ».
/// </summary>
public sealed class PsqlSecond(ContexteOutil c, string pgBin, string hote, int port, string utilisateur, string baseNom, string motDePasse)
{
    public async Task<IReadOnlyList<string>> LignesAsync(string sql, IReadOnlyDictionary<string, string>? variables, CancellationToken ct, params string[] aMasquer)
    {
        var poses = (variables ?? new Dictionary<string, string>())
            .Select(kv => $"\\set {kv.Key} '" + kv.Value.Replace("\\", "\\\\").Replace("'", "''") + "'");
        var r = await c.Lanceur.LancerAsync(new DemandeProcessus(Path.Combine(pgBin, "psql.exe"),
            ["-h", hote, "-p", port.ToString(CultureInfo.InvariantCulture), "-U", utilisateur, "-d", baseNom, "-v", "ON_ERROR_STOP=1", "-qtA", "-w", "-f", "-"])
        {
            Environnement = new Dictionary<string, string?> { ["PGPASSWORD"] = motDePasse, ["PGCLIENTENCODING"] = "UTF8" },
            Entree = string.Join("\n", [.. poses, sql]),
        }, ct);
        if (r.Code != 0)
        {
            // Les messages de psql peuvent citer la requête : jamais une ligne qui contient un secret
            foreach (var l in r.Erreur.Where(l => l.Trim().Length > 0))
                c.Sortie.EcrireErreur(aMasquer.Any(s => s.Length > 0 && l.Contains(s, StringComparison.Ordinal)) ? "(ligne masquée : elle contient une valeur secrète)" : l);
            throw new ExceptionOutil($"Échec de psql sur {hote} ({baseNom}).");
        }
        return r.Sortie;
    }

    /// <summary>Valeur unique : lignes jointes, sans espace autour.</summary>
    public async Task<string> ValeurAsync(string sql, CancellationToken ct, IReadOnlyDictionary<string, string>? variables = null, params string[] aMasquer) =>
        string.Join("\n", await LignesAsync(sql, variables, ct, aMasquer)).Trim();
}
