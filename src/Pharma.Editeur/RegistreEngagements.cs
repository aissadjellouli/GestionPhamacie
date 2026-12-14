using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace Pharma.Editeur;

/// <summary>Un engagement de l'éditeur délivré à une officine (conformité fiscale, docs/conformite-fiscale.md § 6.1 et F4).</summary>
public sealed record EngagementDelivre(int Rang, string Officine, string Agrement, string Version, DateOnly Date, string Signataire, string Precedente, string Empreinte);

/// <summary>Résultat du contrôle de la chaîne : intacte, ou premier rang en défaut avec son motif.</summary>
public sealed record VerificationRegistre(bool Intacte, int? RangEnDefaut, string? Motif, string EmpreinteDeTete);

/// <summary>
/// Registre des engagements de l'éditeur délivrés (officine, n° d'agrément, version, date, signataire), en fichier, une ligne JSON par engagement.
/// CHAÎNÉ PAR EMPREINTES : chaque ligne porte le SHA-256 de la précédente (« Precedente ») et le sien (« Empreinte », calculé sur ses champs et sur
/// la précédente) ; modifier, retirer ou intercaler une ligne rompt la chaîne, détectée par <see cref="Verifier"/>. Limite : la suppression de la DERNIÈRE
/// ligne laisse une chaîne intacte ; l'empreinte de tête (affichée à chaque ajout et à chaque contrôle) se note ailleurs (sauvegarde, dossier technique).
/// Fichier tenu par l'éditeur, jamais livré aux officines.
/// </summary>
public static class RegistreEngagements
{
    public static readonly string Origine = new('0', 64);
    private const int LongueurMax = 200;
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public static string Empreinte(int rang, string officine, string agrement, string version, DateOnly date, string signataire, string precedente)
    {
        // Séparateur U+001F : interdit dans les champs (contrôlé), donc jamais ambigu
        var texte = string.Join('\u001f', rang.ToString(CultureInfo.InvariantCulture), officine, agrement, version, date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture), signataire, precedente);
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(texte))).ToLowerInvariant();
    }

    private static string Champ(string nom, string? valeur)
    {
        var v = (valeur ?? "").Trim();
        if (v.Length == 0) throw new ArgumentException($"{nom} obligatoire.");
        if (v.Length > LongueurMax) throw new ArgumentException($"{nom} : {LongueurMax} caractères au plus.");
        if (v.Any(char.IsControl)) throw new ArgumentException($"{nom} : une seule ligne, sans caractère de contrôle.");
        return v;
    }

    /// <summary>Lit toutes les lignes (sans contrôler la chaîne). Une ligne illisible arrête avec son numéro.</summary>
    public static IReadOnlyList<EngagementDelivre> Lire(string fichier)
    {
        if (!File.Exists(fichier)) return [];
        var liste = new List<EngagementDelivre>();
        var n = 0;
        foreach (var ligne in File.ReadAllLines(fichier, Encoding.UTF8))
        {
            n++;
            if (ligne.Trim().Length == 0) continue;
            try { liste.Add(JsonSerializer.Deserialize<EngagementDelivre>(ligne, Options) ?? throw new JsonException("ligne vide")); }
            catch (JsonException) { throw new ArgumentException($"Registre illisible : ligne {n} du fichier {fichier}."); }
        }
        return liste;
    }

    /// <summary>Contrôle de la chaîne : rangs continus à partir de 1, chaque ligne rappelle l'empreinte de la précédente, chaque empreinte se recalcule.</summary>
    public static VerificationRegistre Verifier(IReadOnlyList<EngagementDelivre> lignes)
    {
        var precedente = Origine;
        for (var i = 0; i < lignes.Count; i++)
        {
            var e = lignes[i];
            var attendu = i + 1;
            if (e.Rang != attendu) return new VerificationRegistre(false, attendu, $"rang {e.Rang} au lieu de {attendu} (ligne retirée, ajoutée ou déplacée)", precedente);
            if (!string.Equals(e.Precedente, precedente, StringComparison.Ordinal)) return new VerificationRegistre(false, attendu, "la ligne ne rappelle pas l'empreinte de la précédente (chaînage rompu)", precedente);
            if (e.Officine.Any(char.IsControl) || e.Agrement.Any(char.IsControl) || e.Version.Any(char.IsControl) || e.Signataire.Any(char.IsControl))
                return new VerificationRegistre(false, attendu, "caractère de contrôle dans un champ", precedente);
            var recalculee = Empreinte(e.Rang, e.Officine, e.Agrement, e.Version, e.Date, e.Signataire, e.Precedente);
            if (!string.Equals(e.Empreinte, recalculee, StringComparison.Ordinal)) return new VerificationRegistre(false, attendu, "empreinte différente du contenu (ligne modifiée)", precedente);
            precedente = e.Empreinte;
        }
        return new VerificationRegistre(true, null, null, precedente);
    }

    /// <summary>
    /// Ajoute un engagement à la fin du registre (créé s'il n'existe pas). Un registre dont la chaîne est rompue n'est jamais complété. Le fichier est
    /// ouvert en exclusivité pendant la lecture, le contrôle et l'écriture : deux ajouts simultanés ne se croisent pas.
    /// </summary>
    public static EngagementDelivre Ajouter(string fichier, string officine, string agrement, string version, DateOnly date, string signataire)
    {
        officine = Champ("Officine", officine);
        agrement = Champ("N° d'agrément", agrement);
        version = Champ("Version", version);
        signataire = Champ("Signataire", signataire);
        var dossier = Path.GetDirectoryName(Path.GetFullPath(fichier));
        if (!string.IsNullOrEmpty(dossier)) Directory.CreateDirectory(dossier);

        using var flux = new FileStream(fichier, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.None);
        string contenu;
        using (var lecteur = new StreamReader(flux, Encoding.UTF8, detectEncodingFromByteOrderMarks: true, leaveOpen: true)) contenu = lecteur.ReadToEnd();
        var existantes = new List<EngagementDelivre>();
        var n = 0;
        foreach (var ligne in contenu.Replace("\r\n", "\n").Split('\n'))
        {
            n++;
            if (ligne.Trim().Length == 0) continue;
            try { existantes.Add(JsonSerializer.Deserialize<EngagementDelivre>(ligne, Options) ?? throw new JsonException("ligne vide")); }
            catch (JsonException) { throw new ArgumentException($"Registre illisible : ligne {n} du fichier {fichier} ; rien n'a été ajouté."); }
        }
        var controle = Verifier(existantes);
        if (!controle.Intacte) throw new ArgumentException($"Chaîne du registre rompue au rang {controle.RangEnDefaut} ({controle.Motif}) : rien n'a été ajouté. Restaurer le registre depuis sa sauvegarde.");

        var rang = existantes.Count + 1;
        var precedente = controle.EmpreinteDeTete;
        var nouvelle = new EngagementDelivre(rang, officine, agrement, version, date, signataire, precedente,
            Empreinte(rang, officine, agrement, version, date, signataire, precedente));
        flux.Seek(0, SeekOrigin.End);
        var octets = new UTF8Encoding(false).GetBytes(JsonSerializer.Serialize(nouvelle, Options) + "\n");
        flux.Write(octets);
        flux.Flush(flushToDisk: true);
        return nouvelle;
    }
}
