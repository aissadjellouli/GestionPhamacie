using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Pharma.Cloud.Web.Donnees;

/// <summary>Une ligne lue du fichier : champs normalisés (jamais devinés) ; Debut et Fin « AAAA-MM-JJTHH:MM » ou vides si illisibles ; Illisible : nombre de colonnes faux.</summary>
public sealed record LigneGardeImport(int Numero, string Pharmacie, string Commune, string Zone, string Type, string Debut, string Fin, bool Illisible);

public sealed record LectureImportGardes(IReadOnlyList<LigneGardeImport> Lignes, string? Refus);

/// <summary>
/// Lecture d'une liste officielle de pharmacies de garde (script central 064) : CSV, séparateur « ; » ou « , », UTF-8 avec ou sans BOM, une ligne
/// d'en-tête puis une ligne par garde, 2 000 lignes et 512 Ko au plus. Colonnes (ordre libre, accents et casse sans effet) :
/// pharmacie, commune, zone (commune ou wilaya), type (nuit, vendredi, férié ; « week-end » encore accepté), debut, fin (« 2026-12-04 20:00 », « 2026-12-04T20:00 » ou
/// « 04/12/2026 20:00 », heure d'Algérie). Rien n'est corrigé ni deviné : une valeur inconnue est transmise telle quelle à la base, qui la refuse
/// avec son motif ; seule la forme des dates et le nom des types sont normalisés.
/// </summary>
public static class ImportGardesCsv
{
    public const int OctetsMax = 512 * 1024;
    public const int LignesMax = 2000;
    public static readonly string[] Colonnes = ["pharmacie", "commune", "zone", "type", "debut", "fin"];

    public static readonly IReadOnlyDictionary<string, string> LibellesRefus = new Dictionary<string, string>
    {
        ["vide"] = "fichier vide (ligne d'en-tête puis une ligne par garde)",
        ["taille"] = "fichier trop gros (512 Ko au plus)",
        ["encodage"] = "fichier illisible : enregistrez-le en UTF-8",
        ["entete"] = "en-tête invalide : pharmacie ; commune ; zone ; type ; debut ; fin (séparateur « ; » ou « , »)",
        ["trop_de_lignes"] = "plus de 2 000 lignes",
    };

    public static LectureImportGardes Lire(byte[]? contenu)
    {
        if (contenu is null || contenu.Length == 0) return Refus("vide");
        if (contenu.Length > OctetsMax) return Refus("taille");
        string texte;
        try
        {
            var debut = contenu.Length >= 3 && contenu[0] == 0xEF && contenu[1] == 0xBB && contenu[2] == 0xBF ? 3 : 0;
            texte = new UTF8Encoding(false, true).GetString(contenu, debut, contenu.Length - debut);
        }
        catch (DecoderFallbackException)
        {
            return Refus("encodage");
        }
        var lignes = texte.Split('\n').Select(l => l.TrimEnd('\r')).ToArray();
        var iEntete = Array.FindIndex(lignes, l => l.Trim().Length > 0);
        if (iEntete < 0) return Refus("vide");
        var entete = lignes[iEntete];
        var separateur = entete.Contains(';') ? ';' : entete.Contains(',') ? ',' : '\0';
        if (separateur == '\0' || Champs(entete, separateur) is not { } noms) return Refus("entete");
        var colonnes = noms.Select(NomColonne).ToList();
        if (colonnes.Count != Colonnes.Length || Colonnes.Any(c => colonnes.Count(x => x == c) != 1)) return Refus("entete");

        var resultat = new List<LigneGardeImport>();
        for (var i = iEntete + 1; i < lignes.Length; i++)
        {
            if (lignes[i].Trim().Length == 0) continue;
            if (resultat.Count == LignesMax) return Refus("trop_de_lignes");
            var numero = resultat.Count + 1;
            var champs = Champs(lignes[i], separateur);
            if (champs is null || champs.Count != colonnes.Count)
            {
                resultat.Add(new LigneGardeImport(numero, "", "", "", "", "", "", true));
                continue;
            }
            string V(string c) => champs[colonnes.IndexOf(c)].Trim();
            resultat.Add(new LigneGardeImport(numero, V("pharmacie"), V("commune"), SansAccent(V("zone")).ToLowerInvariant(), Type(V("type")),
                Date(V("debut")), Date(V("fin")), false));
        }
        return resultat.Count == 0 ? Refus("vide") : new LectureImportGardes(resultat, null);
    }

    /// <summary>Tableau JSON envoyé à la base (script 064) : une ligne illisible est envoyée comme texte, la base la juge « format ».</summary>
    public static string Json(IEnumerable<LigneGardeImport> lignes) =>
        JsonSerializer.Serialize(lignes.Select(l => l.Illisible
            ? (object)"ligne illisible"
            : new Dictionary<string, string> { ["pharmacie"] = l.Pharmacie, ["commune"] = l.Commune, ["zone"] = l.Zone, ["type"] = l.Type, ["debut"] = l.Debut, ["fin"] = l.Fin }));

    /// <summary>Type de la liste de la base (nuit, week_end, ferie) ; une autre valeur est gardée en minuscules sans accent pour être refusée par la base.</summary>
    public static string Type(string brut)
    {
        var t = SansAccent(brut.Trim()).ToLowerInvariant().Replace("-", "_", StringComparison.Ordinal).Replace(" ", "_", StringComparison.Ordinal);
        return t switch { "vendredi" or "weekend" or "week_end" => "week_end", "ferie" or "jour_ferie" => "ferie", _ => t };
    }

    /// <summary>« AAAA-MM-JJTHH:MM » pour une date lisible dans l'un des trois formats ; texte vide sinon (la base refuse la période).</summary>
    public static string Date(string brut)
    {
        var t = brut.Trim();
        foreach (var format in new[] { "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm", "dd/MM/yyyy HH:mm", "yyyy-MM-dd HH:mm:ss", "yyyy-MM-ddTHH:mm:ss" })
            if (DateTime.TryParseExact(t, format, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d))
                return d.ToString("yyyy-MM-ddTHH:mm", CultureInfo.InvariantCulture);
        return "";
    }

    private static LectureImportGardes Refus(string cle) => new([], cle);

    private static string NomColonne(string nom) =>
        SansAccent(nom.Trim().Trim('"')).ToLowerInvariant().Replace("-", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal);

    private static string SansAccent(string s)
    {
        var sb = new StringBuilder();
        foreach (var c in s.Normalize(NormalizationForm.FormD))
            if (CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark) sb.Append(c);
        return sb.ToString().Normalize(NormalizationForm.FormC);
    }

    /// <summary>Champs d'une ligne ; guillemets doubles permis (séparateur et doublement de guillemet dans un champ) ; null si un guillemet reste ouvert.</summary>
    private static List<string>? Champs(string ligne, char separateur)
    {
        var champs = new List<string>();
        var courant = new StringBuilder();
        var entre = false;
        for (var i = 0; i < ligne.Length; i++)
        {
            var c = ligne[i];
            if (entre)
            {
                if (c == '"' && i + 1 < ligne.Length && ligne[i + 1] == '"') { courant.Append('"'); i++; }
                else if (c == '"') entre = false;
                else courant.Append(c);
            }
            else if (c == '"' && courant.Length == 0) entre = true;
            else if (c == separateur) { champs.Add(courant.ToString()); courant.Clear(); }
            else courant.Append(c);
        }
        if (entre) return null;
        champs.Add(courant.ToString());
        return champs;
    }
}
