using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.SecondServeur;

namespace Pharma.Infrastructure.SecondServeur;

/// <summary>
/// bascule_rapport (script 189) : ajout seul. La construction du rapport est faite par la fonction bascule_rapport_creer (lit la décision,
/// les compteurs sautés et la dernière vente) ; source sans verrou de lecture seule, comme les décisions de bascule.
/// </summary>
public sealed class RapportsBasculeSql(NpgsqlDataSource source) : IRapportsBasculeDepot
{
    private const string Colonnes = """
        id, cas, panne_le, promu_le, timeline_avant, timeline_apres, postes_connus, postes_signalants, signalements_authentifies,
        derniere_donnee_recue, ecart_secondes, derniere_vente_numero, derniere_vente_le, sauts::text, a_faire::text, cree_le
        """;

    public async Task<RapportDeBascule?> CreerAsync(DateTime decideLeUtc, string cas, int postesConnus, int postesSignalants, int signalementsAuthentifies, CancellationToken ct = default)
    {
        await using var cmd = source.CreateCommand("""
            SELECT bascule_rapport_creer((SELECT id FROM bascule_decision WHERE decidee_le = $1 AND cas = $2), $3, $4, $5)
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(decideLeUtc, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        cmd.Parameters.Add(new NpgsqlParameter { Value = cas, NpgsqlDbType = NpgsqlDbType.Varchar });
        cmd.Parameters.Add(new NpgsqlParameter { Value = postesConnus, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.Add(new NpgsqlParameter { Value = postesSignalants, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.Add(new NpgsqlParameter { Value = signalementsAuthentifies, NpgsqlDbType = NpgsqlDbType.Integer });
        return await cmd.ExecuteScalarAsync(ct) is long id ? await LireAsync(id, ct) : null;
    }

    public async Task<Page<RapportDeBascule>> PageAsync(DateOnly? du, DateOnly? au, DemandePage page, CancellationToken ct = default)
    {
        // Période sur le jour de la promotion à l'heure d'Alger (UTC+1 toute l'année)
        const string filtre = """
            WHERE ($1::date IS NULL OR (promu_le AT TIME ZONE 'Africa/Algiers')::date >= $1)
              AND ($2::date IS NULL OR (promu_le AT TIME ZONE 'Africa/Algiers')::date <= $2)
            """;
        await using var compte = source.CreateCommand($"SELECT count(*) FROM bascule_rapport {filtre}");
        compte.Parameters.Add(new NpgsqlParameter { Value = (object?)du ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        compte.Parameters.Add(new NpgsqlParameter { Value = (object?)au ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        var total = (int)(long)(await compte.ExecuteScalarAsync(ct))!;

        var derniere = Math.Max(1, (total + page.Taille - 1) / page.Taille);
        var numero = Math.Min(page.Page, derniere);
        await using var cmd = source.CreateCommand($"SELECT {Colonnes} FROM bascule_rapport {filtre} ORDER BY promu_le DESC, id DESC LIMIT $3 OFFSET $4");
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)du ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)au ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = page.Taille, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (numero - 1) * page.Taille, NpgsqlDbType = NpgsqlDbType.Integer });
        var lignes = new List<RapportDeBascule>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) lignes.Add(Lire(r));
        return new Page<RapportDeBascule>(lignes, total, numero, page.Taille);
    }

    public async Task<RapportDeBascule?> LireAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = source.CreateCommand($"SELECT {Colonnes} FROM bascule_rapport WHERE id = $1");
        cmd.Parameters.Add(new NpgsqlParameter { Value = id, NpgsqlDbType = NpgsqlDbType.Bigint });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Lire(r) : null;
    }

    private static DateTime Utc(DateTime d) => DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private static RapportDeBascule Lire(NpgsqlDataReader r)
    {
        var sauts = new List<SautRapport>();
        using (var doc = JsonDocument.Parse(r.GetString(13)))
            foreach (var e in doc.RootElement.EnumerateArray())
                sauts.Add(new SautRapport(e.GetProperty("compteur").GetString() ?? "", e.TryGetProperty("detail", out var d) && d.ValueKind == JsonValueKind.String ? d.GetString() : null,
                    e.GetProperty("du").GetInt64(), e.GetProperty("au").GetInt64()));
        string[] aFaire;
        using (var doc = JsonDocument.Parse(r.GetString(14)))
            aFaire = doc.RootElement.EnumerateArray().Select(x => x.GetString() ?? "").ToArray();
        return new RapportDeBascule(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : Utc(r.GetDateTime(2)), Utc(r.GetDateTime(3)),
            r.IsDBNull(4) ? null : r.GetInt32(4), r.IsDBNull(5) ? null : r.GetInt32(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8),
            r.IsDBNull(9) ? null : Utc(r.GetDateTime(9)), r.IsDBNull(10) ? null : r.GetInt32(10), r.IsDBNull(11) ? null : r.GetString(11),
            r.IsDBNull(12) ? null : Utc(r.GetDateTime(12)), sauts, aFaire, Utc(r.GetDateTime(15)));
    }
}
