using System.Text.Json;
using Npgsql;
using NpgsqlTypes;

namespace Pharma.Cloud.Api.Reglages;

/// <summary>
/// Réglage de l'éditeur descendu aux officines (script central 135, élément « reglage_editeur », format editeur-v1) : langue du ticket
/// (français par défaut, arabe seulement par l'éditeur) et droit de timbre (cases « factures payées en espèces » et « tickets payés en
/// espèces », désactivées par défaut ; barème réglable). Commande de console :
///   --reglage-editeur [--officine &lt;code&gt;]                                   affiche la valeur en vigueur
///   --reglage-editeur [--officine &lt;code&gt;] --auteur &lt;nom&gt; [--langue-ticket fr|ar|global] [--timbre-factures oui|non|global]
///                     [--timbre-tickets oui|non|global] [--bareme &lt;fichier.json&gt;|global]
/// Sans --officine : toutes les officines (« global » refusé). Avec --officine : « global » rend la valeur de toutes les officines ;
/// une option absente garde la valeur propre à l'officine. Chaque changement est noté au journal de sécurité (reglage_editeur).
/// </summary>
public static class ReglageEditeurAdministration
{
    public const string Commande = "--reglage-editeur";

    /// <summary>Valeur d'une option : absente (inchangée), « global » (valeur de toutes les officines) ou valeur propre.</summary>
    public readonly record struct Choix<T>(bool Donne, bool Global, T? Valeur);

    public sealed record Demande(Guid? Officine, string? Auteur, Choix<string> Langue, Choix<bool> Factures, Choix<bool> Tickets, Choix<string> Bareme)
    {
        public bool Lecture => !Langue.Donne && !Factures.Donne && !Tickets.Donne && !Bareme.Donne;
    }

    /// <summary>Lit les arguments ; lève ArgumentException si une valeur est illisible (rien n'est écrit).</summary>
    public static Demande Lire(string[] args, Guid? officine)
    {
        var langue = Option(args, "--langue-ticket") switch
        {
            null => default,
            "global" => new Choix<string>(true, true, null),
            "fr" or "ar" => new Choix<string>(true, false, Option(args, "--langue-ticket")),
            _ => throw new ArgumentException("Langue du ticket : fr, ar ou global.")
        };
        var factures = Booleen(args, "--timbre-factures");
        var tickets = Booleen(args, "--timbre-tickets");
        var bareme = Option(args, "--bareme") switch
        {
            null => default,
            "global" => new Choix<string>(true, true, null),
            var chemin => new Choix<string>(true, false, LireBareme(chemin))
        };
        var d = new Demande(officine, Option(args, "--auteur"), langue, factures, tickets, bareme);
        if (officine is null && (langue.Global || factures.Global || tickets.Global || bareme.Global))
            throw new ArgumentException("« global » ne vaut que pour une officine (--officine <code>).");
        if (!d.Lecture && string.IsNullOrWhiteSpace(d.Auteur))
            throw new ArgumentException("Auteur attendu : --auteur <nom> (noté au journal de sécurité).");
        return d;
    }

    private static Choix<bool> Booleen(string[] args, string nom) => Option(args, nom) switch
    {
        null => default,
        "global" => new Choix<bool>(true, true, false),
        "oui" => new Choix<bool>(true, false, true),
        "non" => new Choix<bool>(true, false, false),
        _ => throw new ArgumentException($"{nom} : oui, non ou global.")
    };

    /// <summary>Barème lu d'un fichier JSON (objet) ; la base contrôle le contenu (seuil, tranche, minimum, paliers).</summary>
    public static string LireBareme(string chemin)
    {
        if (!File.Exists(chemin)) throw new ArgumentException($"Fichier du barème introuvable : {chemin}");
        var texte = File.ReadAllText(chemin);
        if (texte.Length > 4000) throw new ArgumentException("Barème trop long (4 000 caractères au plus).");
        try
        {
            using var doc = JsonDocument.Parse(texte);
            if (doc.RootElement.ValueKind != JsonValueKind.Object) throw new ArgumentException("Barème : objet JSON attendu.");
        }
        catch (JsonException)
        {
            throw new ArgumentException("Barème : JSON illisible.");
        }
        return texte;
    }

    public static async Task<int> ExecuterAsync(NpgsqlDataSource db, string[] args, Guid? officine)
    {
        var d = Lire(args, officine);
        if (!d.Lecture)
        {
            // Pour une officine, une option absente garde la valeur propre déjà réglée (la fonction SQL remplace la ligne entière)
            (string? langue, bool? factures, bool? tickets, string? bareme) actuel = default;
            if (d.Officine is { } o)
            {
                await using var lire = db.CreateCommand(
                    "SELECT langue_ticket, timbre_factures, timbre_tickets, timbre_bareme::text FROM cloud_reglage_editeur WHERE officine_id = $1");
                lire.Parameters.AddWithValue(o);
                await using var r = await lire.ExecuteReaderAsync();
                if (await r.ReadAsync())
                    actuel = (r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetBoolean(1),
                              r.IsDBNull(2) ? null : r.GetBoolean(2), r.IsDBNull(3) ? null : r.GetString(3));
            }
            var langue = d.Langue.Donne ? (d.Langue.Global ? null : d.Langue.Valeur) : actuel.langue;
            var factures = d.Factures.Donne ? (d.Factures.Global ? null : d.Factures.Valeur) : actuel.factures;
            var tickets = d.Tickets.Donne ? (d.Tickets.Global ? null : d.Tickets.Valeur) : actuel.tickets;
            var bareme = d.Bareme.Donne ? (d.Bareme.Global ? null : d.Bareme.Valeur) : actuel.bareme;
            await using var cmd = db.CreateCommand("SELECT cloud_reglage_editeur_regler($1, $2, $3, $4, $5::jsonb, $6)");
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)d.Officine ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)langue ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)factures ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)tickets ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)bareme ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = d.Auteur!.Trim(), NpgsqlDbType = NpgsqlDbType.Text });
            await cmd.ExecuteNonQueryAsync();
        }
        await using (var effectif = db.CreateCommand("SELECT cloud_reglage_editeur_effectif($1)::text"))
        {
            effectif.Parameters.Add(new NpgsqlParameter { Value = (object?)d.Officine ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Uuid });
            var json = (string?)await effectif.ExecuteScalarAsync() ?? "{}";
            Console.WriteLine(Decrire(json, d.Officine));
        }
        if (!d.Lecture) Console.WriteLine("Changement noté au journal de sécurité ; il descend aux officines au prochain échange.");
        return 0;
    }

    /// <summary>Texte lisible de la valeur en vigueur (editeur-v1).</summary>
    public static string Decrire(string json, Guid? officine)
    {
        using var doc = JsonDocument.Parse(json);
        var e = doc.RootElement;
        var langue = e.TryGetProperty("langue_ticket", out var l) && l.GetString() == "ar" ? "arabe" : "français";
        var t = e.TryGetProperty("droit_timbre", out var dt) ? dt : default;
        bool Case(string nom) => t.ValueKind == JsonValueKind.Object && t.TryGetProperty(nom, out var v) && v.ValueKind == JsonValueKind.True;
        static string OuiNon(bool b) => b ? "activé" : "désactivé";
        var bareme = t.ValueKind == JsonValueKind.Object && t.TryGetProperty("bareme", out var b) ? b.GetRawText() : "(barème par défaut)";
        return $"Réglage de l'éditeur ({(officine is null ? "toutes les officines" : $"officine {officine}")}) : langue du ticket {langue} ; "
             + $"droit de timbre sur les factures payées en espèces {OuiNon(Case("factures"))}, sur les tickets payés en espèces {OuiNon(Case("tickets"))} ; "
             + $"barème {bareme}.";
    }

    private static string? Option(string[] args, string nom)
    {
        var i = Array.IndexOf(args, nom);
        return i >= 0 && i + 1 < args.Length ? args[i + 1] : null;
    }
}
