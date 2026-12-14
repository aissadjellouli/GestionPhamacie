using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Fiscal;

namespace Pharma.Infrastructure.Fiscal;

/// <summary>Réglage du droit de timbre (script 247) : parametre_droit_timbre (choix du titulaire) et reglage_central « reglage_editeur ».</summary>
public sealed class DroitTimbreSql(NpgsqlDataSource db) : IDroitTimbreDepot
{
    public async Task<ReglageDroitTimbre> LireAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT r.factures, r.tickets, p.factures_especes, p.tickets_especes,
                   coalesce(CASE WHEN jsonb_typeof(e.valeur -> 'droit_timbre' -> 'factures') = 'boolean' THEN (e.valeur -> 'droit_timbre' ->> 'factures')::boolean END, false),
                   coalesce(CASE WHEN jsonb_typeof(e.valeur -> 'droit_timbre' -> 'tickets') = 'boolean' THEN (e.valeur -> 'droit_timbre' ->> 'tickets')::boolean END, false)
            FROM droit_timbre_reglage() r
            LEFT JOIN parametre_droit_timbre p ON p.id = 1
            LEFT JOIN reglage_central e ON e.cle = 'reglage_editeur'
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new ReglageDroitTimbre(r.GetBoolean(0), r.GetBoolean(1), r.IsDBNull(2) ? null : r.GetBoolean(2), r.IsDBNull(3) ? null : r.GetBoolean(3),
            r.GetBoolean(4), r.GetBoolean(5));
    }

    public async Task EnregistrerAsync(bool? factures, bool? tickets, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO parametre_droit_timbre (id, factures_especes, tickets_especes, modifie_le, modifie_par) VALUES (1, $1, $2, now(), $3)
            ON CONFLICT (id) DO UPDATE SET factures_especes = EXCLUDED.factures_especes, tickets_especes = EXCLUDED.tickets_especes,
                modifie_le = EXCLUDED.modifie_le, modifie_par = EXCLUDED.modifie_par
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)factures ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)tickets ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.AddWithValue(utilisateurId);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
