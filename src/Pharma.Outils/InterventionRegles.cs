using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Xml.Linq;

namespace Pharma.Outils;

/// <summary>
/// Règles de l'intervention d'un tiers sur le PC serveur (lot « export », 2026-12-13) : compte Windows temporaire, durée, niveau de droits,
/// mot de passe, état local. Tout ce qui se teste sans élever les droits est ici ; les commandes sont dans <c>Intervention.cs</c>.
/// </summary>
public static class RegleIntervention
{
    /// <summary>Nom FIXE du compte Windows d'intervention (jamais celui d'une personne : le nom de l'intervenant est dans la base).</summary>
    public const string CompteWindows = "TracodexIntervention";
    public const int DureeDefautHeures = 4;
    public const int DureeMinHeures = 1;
    public const int DureeMaxHeures = 72;
    public const string TacheSecours = "Tracodex fermeture de l'intervention";
    /// <summary>Type de message de la file des notifications utilisé pour le rapport (type « surveillance » : destinataires du contrôle interne).</summary>
    public const string TypeMessage = "surveillance";
    public const string PrefixeApplication = "Tracodex.Outil";

    public const string NiveauStandard = "standard";
    public const string NiveauAdministrateur = "administrateur";

    public static int Duree(ArgumentsOutil a)
    {
        var h = a.Entier("DureeHeures", DureeDefautHeures);
        if (h < DureeMinHeures || h > DureeMaxHeures)
            throw new ExceptionOutil($"-DureeHeures : de {DureeMinHeures} à {DureeMaxHeures} heures (4 par défaut). Au-delà, ouvrir une nouvelle intervention après la fermeture de la première.");
        return h;
    }

    /// <summary>Niveau de droits du compte : OBLIGATOIRE et explicite (« standard » ou « administrateur »), jamais supposé.</summary>
    public static bool Administrateur(ArgumentsOutil a)
    {
        var n = a.Obligatoire("Niveau").Trim().ToLowerInvariant();
        return n switch
        {
            NiveauStandard => false,
            NiveauAdministrateur => true,
            _ => throw new ExceptionOutil("-Niveau : « standard » ou « administrateur » (à décider avec l'intervenant, jamais supposé)."),
        };
    }

    /// <summary>Texte libre sur une seule ligne, sans guillemet (il part dans une ligne de tâche planifiée et dans un fichier d'état).</summary>
    public static string Ligne(ArgumentsOutil a, string nom, bool obligatoire, int max = 200)
    {
        var t = obligatoire ? a.Obligatoire(nom) : a.Texte(nom);
        t = t.Trim();
        if (t.Length == 0) return "";
        if (t.Length > max) throw new ExceptionOutil($"-{nom} : {max} caractères au plus.");
        if (t.Any(ch => char.IsControl(ch) || ch == '"')) throw new ExceptionOutil($"-{nom} : une seule ligne, sans guillemet.");
        return t;
    }

    /// <summary>
    /// Mot de passe aléatoire fort (20 caractères, générateur cryptographique) : majuscules, minuscules, chiffres et symboles, sans caractères
    /// ambigus. Affiché UNE fois à l'écran par la commande ; jamais écrit (ni disque, ni base, ni journal).
    /// </summary>
    public static string GenererMotDePasse()
    {
        const string maj = "ABCDEFGHJKLMNPQRSTUVWXYZ", min = "abcdefghijkmnpqrstuvwxyz", chiffres = "23456789", symboles = "!#$%&*+-=?@";
        var tous = maj + min + chiffres + symboles;
        var caracteres = new List<char>();
        foreach (var classe in new[] { maj, min, chiffres, symboles })
            for (var i = 0; i < 3; i++) caracteres.Add(classe[RandomNumberGenerator.GetInt32(classe.Length)]);
        while (caracteres.Count < 20) caracteres.Add(tous[RandomNumberGenerator.GetInt32(tous.Length)]);
        for (var i = caracteres.Count - 1; i > 0; i--)
        {
            var j = RandomNumberGenerator.GetInt32(i + 1);
            (caracteres[i], caracteres[j]) = (caracteres[j], caracteres[i]);
        }
        return new string([.. caracteres]);
    }

    /// <summary>Le compte du titulaire désigne-t-il l'un des membres du groupe Administrateurs (« PC\titulaire », « titulaire » ou « DOMAINE\titulaire »).</summary>
    public static bool MembreCorrespond(string membre, string compteTitulaire)
    {
        static string Court(string s) => s.Contains('\\') ? s[(s.LastIndexOf('\\') + 1)..] : s;
        var m = membre.Trim();
        var t = compteTitulaire.Trim();
        if (t.Length == 0) return false;
        if (t.Contains('\\')) return m.Equals(t, StringComparison.OrdinalIgnoreCase);
        return Court(m).Equals(t, StringComparison.OrdinalIgnoreCase);
    }
}

/// <summary>État local de l'intervention en cours (fichier du dossier d'état, droits : SYSTEM et Administrateurs). Jamais de mot de passe.</summary>
public sealed record EtatIntervention(
    long Id, string Compte, DateTimeOffset Ouverte, DateTimeOffset FinPrevue, bool? Administrateur, string Intervenant, string Societe, string Motif,
    string OuvertePar, long? Reference, string DossierDonneesPostgres, string Hote, int Port, string Base, string CompteBase, string PgBin,
    IReadOnlyDictionary<string, int> AuditAvant, DateTimeOffset? WindowsFermeLe)
{
    private const string Format = "yyyy-MM-ddTHH:mm:sszzz";
    private static string Date(DateTimeOffset d) => d.ToString(Format, CultureInfo.InvariantCulture);

    public string Serialiser()
    {
        var sb = new StringBuilder();
        void L(string cle, string? valeur) => sb.Append(cle).Append('=').Append(valeur ?? "").Append('\n');
        L("id", Id.ToString(CultureInfo.InvariantCulture));
        L("compte", Compte);
        L("ouverte", Date(Ouverte));
        L("fin_prevue", Date(FinPrevue));
        L("niveau", Administrateur is null ? "inconnu" : Administrateur.Value ? RegleIntervention.NiveauAdministrateur : RegleIntervention.NiveauStandard);
        L("intervenant", Intervenant);
        L("societe", Societe);
        L("motif", Motif);
        L("ouverte_par", OuvertePar);
        L("reference", Reference?.ToString(CultureInfo.InvariantCulture));
        L("dossier_donnees_pg", DossierDonneesPostgres);
        L("hote", Hote);
        L("port", Port.ToString(CultureInfo.InvariantCulture));
        L("base", Base);
        L("compte_base", CompteBase);
        L("pg_bin", PgBin);
        foreach (var (guid, valeur) in AuditAvant) L("audit_avant_" + guid, valeur.ToString(CultureInfo.InvariantCulture));
        L("windows_ferme_le", WindowsFermeLe is { } w ? Date(w) : null);
        return sb.ToString();
    }

    public static EtatIntervention Lire(string texte)
    {
        var d = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var ligne in texte.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var i = ligne.IndexOf('=', StringComparison.Ordinal);
            if (i > 0) d[ligne[..i]] = ligne[(i + 1)..];
        }
        string V(string cle) => d.GetValueOrDefault(cle, "");
        DateTimeOffset Dt(string cle) => DateTimeOffset.TryParse(V(cle), CultureInfo.InvariantCulture, DateTimeStyles.None, out var r) ? r
            : throw new ExceptionOutil($"État de l'intervention illisible (champ {cle}).");
        var audit = d.Where(kv => kv.Key.StartsWith("audit_avant_", StringComparison.Ordinal))
            .ToDictionary(kv => kv.Key["audit_avant_".Length..], kv => int.Parse(kv.Value, CultureInfo.InvariantCulture));
        return new EtatIntervention(
            long.TryParse(V("id"), NumberStyles.None, CultureInfo.InvariantCulture, out var id) ? id : 0, V("compte"), Dt("ouverte"), Dt("fin_prevue"),
            V("niveau") switch { RegleIntervention.NiveauAdministrateur => true, RegleIntervention.NiveauStandard => false, _ => null }, V("intervenant"), V("societe"), V("motif"), V("ouverte_par"),
            long.TryParse(V("reference"), NumberStyles.None, CultureInfo.InvariantCulture, out var r) ? r : null,
            V("dossier_donnees_pg"), V("hote"), int.TryParse(V("port"), NumberStyles.None, CultureInfo.InvariantCulture, out var p) ? p : 5432,
            V("base"), V("compte_base"), V("pg_bin"), audit,
            V("windows_ferme_le").Length > 0 ? Dt("windows_ferme_le") : null);
    }
}

/// <summary>Une session PostgreSQL relevée par l'API (table connexion_base_externe) pendant l'intervention.</summary>
public sealed record ConnexionExterneRapport(DateTimeOffset DetecteeLe, string? Compte, string? Application, string? Adresse, bool OutilTracodex);

/// <summary>Un événement du journal Windows (Sécurité ou Système) : numéro, heure, champs nommés.</summary>
public sealed record EvenementWindows(DateTimeOffset Heure, int Id, IReadOnlyDictionary<string, string> Donnees)
{
    public string Champ(string nom) => Donnees.GetValueOrDefault(nom, "");
}

/// <summary>Audit Windows : sous-catégories de la stratégie d'audit touchées pendant l'intervention (identifiants fixes, indépendants de la langue).</summary>
public static class AuditIntervention
{
    public const string Ouverture = "{0CCE9215-69AE-11D9-BED3-505054503030}";   // Logon
    public const string Fermeture = "{0CCE9216-69AE-11D9-BED3-505054503030}";   // Logoff
    public const string FichiersSysteme = "{0CCE921D-69AE-11D9-BED3-505054503030}";   // File System
    public static readonly string[] SousCategories = [Ouverture, Fermeture, FichiersSysteme];

    /// <summary>Valeur de réglage d'une sous-catégorie : bit 1 = succès, bit 2 = échec (champ « Setting Value » de auditpol /backup).</summary>
    public static IReadOnlyDictionary<string, int> LireSauvegarde(string csv)
    {
        var resultat = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var lignes = csv.Replace("\r\n", "\n").Split('\n', StringSplitOptions.RemoveEmptyEntries);
        if (lignes.Length == 0) return resultat;
        var entete = lignes[0].Split(',');
        var iGuid = Array.FindIndex(entete, e => e.Trim().Equals("Subcategory GUID", StringComparison.OrdinalIgnoreCase));
        var iValeur = Array.FindIndex(entete, e => e.Trim().Equals("Setting Value", StringComparison.OrdinalIgnoreCase));
        if (iGuid < 0 || iValeur < 0) throw new ExceptionOutil("Sauvegarde de l'audit Windows illisible (colonnes « Subcategory GUID » et « Setting Value » absentes).");
        foreach (var ligne in lignes.Skip(1))
        {
            var c = ligne.Split(',');
            if (c.Length <= Math.Max(iGuid, iValeur)) continue;
            if (int.TryParse(c[iValeur].Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var v)) resultat[c[iGuid].Trim()] = v;
        }
        foreach (var g in SousCategories)
            if (!resultat.ContainsKey(g)) throw new ExceptionOutil($"Sous-catégorie d'audit {g} absente de la sauvegarde : audit non modifié.");
        return resultat;
    }

    /// <summary>Arguments d'auditpol pour mettre une sous-catégorie à la valeur voulue (bit 1 succès, bit 2 échec).</summary>
    public static IReadOnlyList<string> Arguments(string guid, int valeur) =>
        ["/set", $"/subcategory:{guid}", $"/success:{((valeur & 1) != 0 ? "enable" : "disable")}", $"/failure:{((valeur & 2) != 0 ? "enable" : "disable")}"];

    /// <summary>Réglage pendant l'intervention : ouvertures de session et accès aux fichiers en succès et échec, fermetures en succès ; jamais moins qu'avant.</summary>
    public static int Voulu(string guid, int avant) => avant | (guid == Fermeture ? 1 : 3);
}

/// <summary>Requêtes et lecture des journaux Windows (programme wevtutil, sortie XML) : testables sans Windows.</summary>
public static class JournauxIntervention
{
    private static readonly XNamespace Ns = "http://schemas.microsoft.com/win/2004/08/events/event";
    public static readonly int[] EvenementsSession = [4624, 4625, 4634, 4647, 4672, 4663];

    private static string Utc(DateTimeOffset d) => d.UtcDateTime.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    public static string ControlerCompte(string compte) =>
        Regex.IsMatch(compte, @"^[A-Za-z0-9_.-]{1,20}$") ? compte : throw new ExceptionOutil($"Nom de compte invalide : {compte}.");

    /// <summary>Journal Sécurité : sessions, privilèges et accès aux fichiers du compte, dans la fenêtre de l'intervention.</summary>
    public static string RequeteSecurite(string compte, DateTimeOffset debut, DateTimeOffset fin)
    {
        compte = ControlerCompte(compte);
        var ids = string.Join(" or ", EvenementsSession.Select(i => $"EventID={i.ToString(CultureInfo.InvariantCulture)}"));
        return $"*[System[({ids}) and TimeCreated[@SystemTime>='{Utc(debut)}' and @SystemTime<='{Utc(fin)}']] and EventData[Data[@Name='TargetUserName']='{compte}' or Data[@Name='SubjectUserName']='{compte}']]";
    }

    /// <summary>Journal Sécurité : effacement du journal (événement 1102) dans la fenêtre : un journal effacé pendant l'intervention est signalé.</summary>
    public static string RequeteEffacement(DateTimeOffset debut, DateTimeOffset fin) =>
        $"*[System[(EventID=1102) and TimeCreated[@SystemTime>='{Utc(debut)}' and @SystemTime<='{Utc(fin)}']]]";

    /// <summary>Journal Système : changements d'état (7036), arrêts imprévus (7034, 7031) et changements de démarrage (7040) des services.</summary>
    public static string RequeteServices(DateTimeOffset debut, DateTimeOffset fin) =>
        $"*[System[Provider[@Name='Service Control Manager'] and (EventID=7036 or EventID=7034 or EventID=7031 or EventID=7040 or EventID=7045) and TimeCreated[@SystemTime>='{Utc(debut)}' and @SystemTime<='{Utc(fin)}']]]";

    public static IReadOnlyList<string> ArgumentsRequete(string journal, string requete) => ["qe", journal, "/q:" + requete, "/f:xml", "/e:Evenements"];

    public static IReadOnlyList<EvenementWindows> Analyser(string xml)
    {
        if (string.IsNullOrWhiteSpace(xml)) return [];
        var texte = xml.TrimStart();
        if (!texte.StartsWith("<Evenements", StringComparison.Ordinal)) texte = "<Evenements>" + texte + "</Evenements>";
        XDocument doc;
        try { doc = XDocument.Parse(texte); }
        catch (System.Xml.XmlException) { throw new ExceptionOutil("Journal Windows illisible (sortie de wevtutil non conforme)."); }
        var liste = new List<EvenementWindows>();
        foreach (var e in doc.Descendants(Ns + "Event"))
        {
            var sys = e.Element(Ns + "System");
            if (sys is null || !int.TryParse((string?)sys.Element(Ns + "EventID"), NumberStyles.None, CultureInfo.InvariantCulture, out var id)) continue;
            if (!DateTimeOffset.TryParse((string?)sys.Element(Ns + "TimeCreated")?.Attribute("SystemTime"), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var heure)) continue;
            var donnees = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var d in e.Element(Ns + "EventData")?.Elements(Ns + "Data") ?? [])
                if ((string?)d.Attribute("Name") is { Length: > 0 } nom) donnees[nom] = d.Value;
            liste.Add(new EvenementWindows(heure, id, donnees));
        }
        return [.. liste.OrderBy(x => x.Heure)];
    }
}

/// <summary>Texte du rapport remis au titulaire à la fermeture de l'intervention.</summary>
public static class RapportIntervention
{
    private const int LimiteAcces = 40;

    public static string TypeSession(string code) => code switch
    {
        "2" => "interactive (au clavier)",
        "3" => "réseau",
        "4" => "tâche planifiée",
        "5" => "service",
        "7" => "déverrouillage",
        "8" => "réseau (mot de passe en clair)",
        "9" => "nouvelles informations d'identification",
        "10" => "Bureau à distance",
        "11" => "informations en cache",
        _ => "type " + code,
    };

    private static string Heure(DateTimeOffset d) => d.ToLocalTime().ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);

    public static string Construire(EtatIntervention e, DateTimeOffset fermeeLe, bool automatique, IReadOnlyList<string> etapes,
        IReadOnlyList<EvenementWindows> securite, bool journalEfface, IReadOnlyList<EvenementWindows> services, IReadOnlyList<ConnexionExterneRapport> connexions,
        bool securiteIllisible = false)
    {
        var sb = new StringBuilder();
        void L(string t = "") => sb.Append(t).Append('\n');
        L($"RAPPORT D'INTERVENTION SUR LE PC SERVEUR n° {e.Id.ToString(CultureInfo.InvariantCulture)}");
        L();
        L($"Intervenant : {e.Intervenant}" + (e.Societe.Length > 0 ? $" ({e.Societe})" : ""));
        L($"Motif : {e.Motif}");
        if (e.Reference is { } r) L($"N° d'intervention du serveur central : {r.ToString(CultureInfo.InvariantCulture)}");
        L($"Ouverte par le compte Windows : {e.OuvertePar}");
        L($"Compte d'intervention : {e.Compte} (droits : {(e.Administrateur is null ? "non connus (état local absent)" : e.Administrateur.Value ? "ADMINISTRATEUR du PC" : "standard")})");
        L($"Ouverture : {Heure(e.Ouverte)} ; fin prévue : {Heure(e.FinPrevue)} ; fermeture : {Heure(fermeeLe)} ({(automatique ? "automatique à l'échéance" : "manuelle")}).");
        L();
        L("Fermeture du compte :");
        foreach (var s in etapes) L("  - " + s);
        L();

        L("Sessions Windows du compte (journal Sécurité) :");
        if (securiteIllisible) L("  Journal Sécurité illisible : à vérifier à la main dans l'Observateur d'événements.");
        var sessions = securite.Where(x => x.Id is 4624 or 4625 or 4634 or 4647 or 4672).ToList();
        if (sessions.Count == 0 && !securiteIllisible) L("  Aucune ouverture ni fermeture de session relevée.");
        foreach (var x in sessions)
        {
            var texte = x.Id switch
            {
                4624 => $"ouverture de session, {TypeSession(x.Champ("LogonType"))}" + (x.Champ("IpAddress") is { Length: > 1 } ip && ip != "-" ? $", depuis {ip}" : ""),
                4625 => "ÉCHEC d'ouverture de session" + (x.Champ("IpAddress") is { Length: > 1 } ip2 && ip2 != "-" ? $", depuis {ip2}" : ""),
                4634 or 4647 => "fermeture de session",
                _ => "droits spéciaux attribués à la session (compte administrateur)",
            };
            L($"  {Heure(x.Heure)}  {texte}");
        }
        L();

        L("Accès au dossier des données PostgreSQL (journal Sécurité) :");
        var acces = securite.Where(x => x.Id == 4663).ToList();
        if (acces.Count == 0 && !securiteIllisible) L("  Aucun accès relevé pour ce compte.");
        foreach (var x in acces.Take(LimiteAcces)) L($"  {Heure(x.Heure)}  {x.Champ("ObjectName")} (programme : {x.Champ("ProcessName")})");
        if (acces.Count > LimiteAcces) L($"  … et {(acces.Count - LimiteAcces).ToString(CultureInfo.InvariantCulture)} autres accès (journal Sécurité de Windows).");
        L();

        L("Service PostgreSQL et autres événements de service (journal Système) :");
        var pg = services.Where(x => x.Donnees.Values.Any(v => v.Contains("postgres", StringComparison.OrdinalIgnoreCase))).ToList();
        if (pg.Count == 0) L("  Aucun arrêt, démarrage ni changement du service PostgreSQL relevé.");
        foreach (var x in pg)
        {
            var nom = x.Champ("param1").Length > 0 ? x.Champ("param1") : x.Champ("ServiceName");
            var detail = x.Id switch
            {
                7036 => $"état « {x.Champ("param2")} »",
                7034 or 7031 => "arrêt imprévu",
                7040 => "mode de démarrage modifié",
                _ => "service installé",
            };
            L($"  {Heure(x.Heure)}  {nom} : {detail}");
        }
        L();

        L("Connexions à la base PostgreSQL par autre chose que l'API (relevées par l'API) :");
        if (connexions.Count == 0) L("  Aucune connexion relevée.");
        foreach (var c in connexions)
            L($"  {Heure(c.DetecteeLe)}  rôle {c.Compte ?? "?"}, application « {c.Application ?? "?"} »" + (c.Adresse is { Length: > 0 } a ? $", adresse {a}" : "")
              + (c.OutilTracodex ? " (outil Tracodex)" : ""));
        L();

        if (journalEfface) L("ATTENTION : le journal Sécurité de Windows a été EFFACÉ pendant l'intervention (événement 1102) : les relevés ci-dessus peuvent être incomplets.");
        L("Limites de ce rapport : il s'appuie sur les journaux de Windows et sur les connexions relevées par l'API ; un compte administrateur du PC peut effacer ou");
        L("modifier ces journaux, et une connexion locale très brève peut échapper au relevé périodique de l'API. Il n'est pas la preuve que rien d'autre n'a eu lieu.");
        return sb.ToString();
    }
}
