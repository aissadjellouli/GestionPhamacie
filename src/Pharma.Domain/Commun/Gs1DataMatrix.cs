using System.Globalization;
namespace Pharma.Domain.Commun;

/// <summary>Donnée d'une boîte portée par un identifiant d'application GS1.</summary>
public enum ChampGs1 { Gtin, Peremption, Lot, Serie }

/// <summary>
/// Identifiant d'application GS1 lu dans un Data Matrix : code (2 à 4 chiffres), donnée portée, longueur fixe (null : longueur
/// variable, terminée par le séparateur GS ou la fin du code) et longueur maximale d'une donnée variable (null : sans limite).
/// </summary>
public sealed record Gs1Identifiant(string Code, ChampGs1 Champ, int? LongueurFixe, int? LongueurMax = null);

/// <summary>
/// Norme de lecture des Data Matrix (script 120, table parametre_gs1_ai) [À VÉRIFIER IANOR / GS1].
/// Par défaut : 01 GTIN (14), 17 péremption (6, AAMMJJ), 10 lot (variable), 21 série (variable), comme avant le script 120.
/// </summary>
public sealed class Gs1Norme
{
    public IReadOnlyList<Gs1Identifiant> Identifiants { get; }

    public Gs1Norme(IEnumerable<Gs1Identifiant> identifiants)
    {
        // Codes numériques de 2 à 4 chiffres, un seul par code ; une péremption se lit toujours sur 6 chiffres (AAMMJJ)
        Identifiants = identifiants
            .Where(i => i.Code.Length is >= 2 and <= 4 && i.Code.All(char.IsAsciiDigit))
            .Where(i => i.LongueurFixe is null or > 0 && i.LongueurMax is null or > 0)
            .Where(i => i.Champ != ChampGs1.Peremption || i.LongueurFixe == 6)
            .GroupBy(i => i.Code).Select(g => g.First())
            .OrderByDescending(i => i.Code.Length)
            .ToList();
    }

    public static Gs1Norme ParDefaut { get; } = new(
    [
        new("01", ChampGs1.Gtin, 14),
        new("17", ChampGs1.Peremption, 6),
        new("10", ChampGs1.Lot, null),
        new("21", ChampGs1.Serie, null)
    ]);

    private static Gs1Norme courante = ParDefaut;

    /// <summary>
    /// Norme utilisée par <see cref="Gs1DataMatrix.TryParse(string, out Gs1DataMatrix?)"/> : celle de la base, chargée par le serveur
    /// (tâche de sérialisation) ; la norme par défaut tant qu'elle n'est pas chargée ou si le paramétrage est vide.
    /// </summary>
    public static Gs1Norme Courante
    {
        get => Volatile.Read(ref courante);
        set => Volatile.Write(ref courante, value is { Identifiants.Count: > 0 } && value.Identifiants.Any(i => i.Champ == ChampGs1.Gtin) ? value : ParDefaut);
    }

    /// <summary>Identifiant qui commence à la position i (le plus long code d'abord), null s'il n'est pas paramétré.</summary>
    internal Gs1Identifiant? Trouver(string s, int i) =>
        Identifiants.FirstOrDefault(a => string.CompareOrdinal(s, i, a.Code, 0, a.Code.Length) == 0 && i + a.Code.Length <= s.Length);
}

/// <summary>Contenu d'un Data Matrix GS1 : GTIN (01), péremption (17), lot (10), série (21) ; identifiants paramétrables (Gs1Norme).</summary>
public sealed record Gs1DataMatrix(string Gtin, DateOnly? Peremption, string? Lot, string? NumeroSerie)
{
    private const char Gs = (char)29; // séparateur des champs de longueur variable

    /// <summary>Longueur maximale GS1 d'un n° de lot (AI 10) ou de série (AI 21), appliquée quand le paramétrage ne la donne pas.</summary>
    public const int LongueurMaxVariableGs1 = 20;

    public static bool TryParse(string brut, out Gs1DataMatrix? resultat) => TryParse(brut, Gs1Norme.Courante, out resultat);

    public static bool TryParse(string brut, Gs1Norme norme, out Gs1DataMatrix? resultat)
    {
        resultat = null;
        var s = brut.StartsWith("]d2", StringComparison.Ordinal) ? brut[3..] : brut; // préfixe du scanner
        s = s.TrimStart(Gs);
        string? gtin = null, lot = null, serie = null;
        DateOnly? peremption = null;
        var i = 0;
        var ignores = new List<string>();
        var nonLues = false;

        while (i < s.Length)   // un caractère isolé en fin de code n'est pas un identifiant : code illisible
        {
            if (norme.Trouver(s, i) is not { } ai)
            {
                // Identifiant d'application non géré par la norme : ignoré sans rendre le code illisible (données en plus, 2026-12-13)
                var lu = Gs1TableAi.Ignorer(s, ref i, norme, ChampsLus());
                if (lu.Illisible) return false;
                if (lu.Code is { } code) ignores.Add(code);
                if (lu.Ambigu) nonLues = true;
                if (lu.Arret) break;
                continue;
            }
            i += ai.Code.Length;
            string valeur;
            if (ai.LongueurFixe is { } n)
            {
                if (i + n > s.Length) return false;
                valeur = s.Substring(i, n);
                i += n;
                // Séparateur GS superflu après un champ de longueur fixe (certaines douchettes) : ignoré (revue)
                if (i < s.Length && s[i] == Gs) i++;
            }
            else
            {
                valeur = LireVariable(s, ref i);
                // Lot (10) et série (21) : 20 caractères au plus selon GS1, même si le paramétrage ne le précise pas (revue : un GS perdu
                // faisait avaler la série par le lot, sans erreur)
                var max = ai.LongueurMax ?? (ai.Champ is ChampGs1.Lot or ChampGs1.Serie ? LongueurMaxVariableGs1 : null);
                if (max is { } m && valeur.Length > m) return false;
            }
            switch (ai.Champ)
            {
                case ChampGs1.Gtin: gtin = valeur; break;
                case ChampGs1.Peremption:
                    peremption = LireDate(valeur);
                    if (peremption is null) return false;   // date impossible (mois 13, jour 31 d'un mois de 30 jours, signe…) : code illisible
                    break;
                case ChampGs1.Lot: lot = valeur; break;
                case ChampGs1.Serie: serie = valeur; break;
            }
        }

        if (gtin is null) return false;
        resultat = new Gs1DataMatrix(gtin, peremption, lot, serie)
        {
            IdentifiantsIgnores = ignores.Count > 0 ? string.Join(",", ignores) : null,
            DonneesNonLues = nonLues
        };
        return true;

        // Données de la boîte déjà lues : un identifiant inconnu qui pourrait cacher l'une des autres rend la lecture ambiguë
        HashSet<ChampGs1> ChampsLus()
        {
            var lus = new HashSet<ChampGs1>();
            if (gtin is not null) lus.Add(ChampGs1.Gtin);
            if (peremption is not null) lus.Add(ChampGs1.Peremption);
            if (lot is not null) lus.Add(ChampGs1.Lot);
            if (serie is not null) lus.Add(ChampGs1.Serie);
            return lus;
        }
    }

    /// <summary>
    /// Codes des identifiants d'application présents mais non lus (ex. « 240,91 »), séparés par une virgule ; null s'il n'y en a pas.
    /// Leurs valeurs ne sont jamais reprises comme données de la boîte.
    /// </summary>
    public string? IdentifiantsIgnores { get; init; }

    /// <summary>
    /// Vrai si une partie du code n'a pas pu être lue avec certitude (identifiant inconnu de longueur variable sans séparateur GS qui
    /// pourrait contenir un lot, une série ou une péremption, préfixe hors table GS1, donnée inconnue tronquée) : « données en plus non
    /// lues ». Seules les données sûres sont rendues.
    /// </summary>
    public bool DonneesNonLues { get; init; }

    /// <summary>
    /// Alerte affichée quand <see cref="DonneesNonLues"/> est vrai, à la réception, à la caisse et à l'inventaire (même texte partout,
    /// 2026-12-14) ; non bloquante. Copie côté poste : Pharma.Shared LectureDataMatrix.AlerteDonneesNonLues (test d'égalité).
    /// </summary>
    public const string AlerteDonneesNonLues = "Données en plus non lues : vérifiez le lot, la série et la péremption sur la boîte.";

    /// <summary>Vrai si le code est un Data Matrix lisible dont une partie n'a pas pu être lue avec certitude (norme courante).</summary>
    public static bool DonneesNonLuesDans(string? brut) =>
        !string.IsNullOrWhiteSpace(brut) && TryParse(brut.Trim(), out var dm) && dm is { DonneesNonLues: true };

    /// <summary>Message de refus complété de l'alerte « données en plus non lues » quand le code scanné en a (sinon inchangé).</summary>
    public static string AvecAlerte(string message, bool donneesNonLues) =>
        donneesNonLues ? $"{message} {AlerteDonneesNonLues}" : message;

    private static string LireVariable(string s, ref int i)
    {
        var fin = s.IndexOf(Gs, i);
        if (fin < 0) fin = s.Length;
        var valeur = s[i..fin];
        i = Math.Min(fin + 1, s.Length);
        return valeur;
    }

    // AAMMJJ ; un jour 00 signifie le dernier jour du mois
    private static DateOnly? LireDate(string aammjj)
    {
        const NumberStyles chiffres = NumberStyles.None;   // ni signe ni espace : seuls les chiffres comptent
        if (aammjj.Length != 6 ||
            !int.TryParse(aammjj[..2], chiffres, CultureInfo.InvariantCulture, out var aa) ||
            !int.TryParse(aammjj[2..4], chiffres, CultureInfo.InvariantCulture, out var mm) ||
            !int.TryParse(aammjj[4..6], chiffres, CultureInfo.InvariantCulture, out var jj) || mm is < 1 or > 12)
            return null;
        var annee = 2000 + aa;
        var jour = jj == 0 ? DateTime.DaysInMonth(annee, mm) : jj;
        return jour <= DateTime.DaysInMonth(annee, mm) ? new DateOnly(annee, mm, jour) : null;
    }
}

/// <summary>
/// Table GS1 servant à sauter proprement un identifiant d'application (AI) que la norme ne lit pas (2026-12-13).
/// Sources : GS1 General Specifications (table des AI à longueur prédéfinie, sans séparateur) et dictionnaire de syntaxe GS1
/// (gs1-syntax-dictionary) pour la longueur des codes par préfixe et les longueurs maximales.
/// </summary>
internal static class Gs1TableAi
{
    private const char Gs = (char)29;

    /// <summary>Résultat : Code de l'AI sauté ; Illisible : syntaxe cassée ; Arret : lecture arrêtée ; Ambigu : données en plus non lues.</summary>
    internal readonly record struct Saut(string? Code, bool Illisible, bool Arret, bool Ambigu);

    // Longueur du code de l'AI (2, 3 ou 4 chiffres) selon ses deux premiers chiffres ; préfixe absent : aucun AI GS1 attribué
    private static readonly Dictionary<string, int> LongueurCode = Construire(
        (2, ["00", "01", "02", "03", "10", "11", "12", "13", "15", "16", "17", "20", "21", "22", "30", "37", "90", "91", "92", "93",
             "94", "95", "96", "97", "98", "99"]),
        (3, ["23", "24", "25", "40", "41", "42", "71"]),
        (4, ["31", "32", "33", "34", "35", "36", "39", "43", "70", "72", "80", "81", "82"]));

    // AI à longueur prédéfinie (jamais suivis du séparateur GS) : longueur de la donnée, d'après les deux premiers chiffres.
    // 04, 14, 18, 19 : réservés par GS1 dans cette table, sans AI attribué aujourd'hui (préfixe hors table ci-dessus : arrêt prudent).
    private static readonly Dictionary<string, int> LongueurPredefinie = new()
    {
        ["00"] = 18, ["01"] = 14, ["02"] = 14, ["03"] = 14,
        ["11"] = 6, ["12"] = 6, ["13"] = 6, ["15"] = 6, ["16"] = 6, ["17"] = 6, ["20"] = 2,
        ["31"] = 6, ["32"] = 6, ["33"] = 6, ["34"] = 6, ["35"] = 6, ["36"] = 6, ["41"] = 13
    };

    // Longueur maximale GS1 de la donnée de quelques AI de longueur variable fréquents sur les boîtes ; au-delà, un séparateur a été
    // perdu et une donnée connue a pu être avalée
    private static readonly Dictionary<string, int> LongueurMaxVariable = new()
    {
        ["10"] = 20, ["21"] = 20, ["22"] = 20, ["240"] = 30, ["241"] = 30, ["250"] = 30, ["251"] = 30, ["254"] = 20,
        ["710"] = 20, ["711"] = 20, ["712"] = 20, ["713"] = 20, ["714"] = 20, ["715"] = 20, ["716"] = 20, ["717"] = 20,
        ["90"] = 30, ["91"] = 90, ["92"] = 90, ["93"] = 90, ["94"] = 90, ["95"] = 90, ["96"] = 90, ["97"] = 90, ["98"] = 90, ["99"] = 90
    };

    private static Dictionary<string, int> Construire(params (int Longueur, string[] Prefixes)[] groupes) =>
        groupes.SelectMany(g => g.Prefixes.Select(p => (p, g.Longueur))).ToDictionary(x => x.p, x => x.Longueur);

    private static bool Chiffres(string s, int debut, int longueur)
    {
        for (var k = debut; k < debut + longueur; k++) if (!char.IsAsciiDigit(s[k])) return false;
        return true;
    }

    /// <summary>
    /// Saute l'AI non géré qui commence en i. Un reste trop court pour être un AI, ou un AI qui n'est pas fait de chiffres, rend le code
    /// illisible (comme avant). Un préfixe sans AI GS1 ou une donnée prédéfinie tronquée arrête la lecture : on garde ce qui est sûr.
    /// </summary>
    internal static Saut Ignorer(string s, ref int i, Gs1Norme norme, IReadOnlySet<ChampGs1> champsLus)
    {
        if (i + 2 > s.Length || !Chiffres(s, i, 2)) return new(null, true, true, false);
        if (!LongueurCode.TryGetValue(s.Substring(i, 2), out var longueurCode)) return new(null, false, true, true);
        if (i + longueurCode > s.Length || !Chiffres(s, i, longueurCode)) return new(null, true, true, false);
        var code = s.Substring(i, longueurCode);
        var debut = i + longueurCode;

        if (LongueurPredefinie.TryGetValue(code[..2], out var n))
        {
            if (debut + n > s.Length || !Chiffres(s, debut, n)) return new(code, false, true, true);
            i = debut + n;
            if (i < s.Length && s[i] == Gs) i++;   // séparateur superflu toléré, comme pour les champs lus
            return new(code, false, false, false);
        }

        // Longueur variable : jusqu'au séparateur GS ou la fin du code
        var fin = s.IndexOf(Gs, debut);
        var parGs = fin >= 0;
        if (!parGs) fin = s.Length;
        var donnee = s[debut..fin];
        i = parGs ? fin + 1 : s.Length;
        var tropLong = LongueurMaxVariable.TryGetValue(code, out var max) && donnee.Length > max;
        // Sans séparateur, la donnée court jusqu'à la fin : si elle peut cacher un AI lu par la norme et pas encore trouvé, lecture ambiguë
        var cacheUnChamp = !parGs && Enumerable.Range(0, donnee.Length)
            .Any(k => norme.Trouver(donnee, k) is { } connu && !champsLus.Contains(connu.Champ));
        return new(code, false, false, tropLong || cacheUnChamp);
    }
}
