using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Patients;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Patients;

/// <summary>Anonymisation des patients inactifs (script 248) : parametre_anonymisation et patients_inactifs_anonymiser().</summary>
public sealed class AnonymisationPatientsSql(NpgsqlDataSource db) : IAnonymisationPatients
{
    public async Task<ReglageAnonymisation> LireAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT active, annees, derniere_execution, dernier_nombre FROM parametre_anonymisation WHERE id = 1");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new ReglageAnonymisation(r.GetBoolean(0), r.GetInt16(1), r.IsDBNull(2) ? null : r.GetDateTime(2), r.IsDBNull(3) ? null : r.GetInt32(3))
            : new ReglageAnonymisation(false, RegleAnonymisation.AnneesMin, null, null);
    }

    public async Task EnregistrerAsync(bool active, int annees, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO parametre_anonymisation (id, active, annees, modifie_le, modifie_par) VALUES (1, $1, $2, now(), $3)
            ON CONFLICT (id) DO UPDATE SET active = EXCLUDED.active, annees = EXCLUDED.annees, modifie_le = EXCLUDED.modifie_le, modifie_par = EXCLUDED.modifie_par
            """);
        cmd.Parameters.AddWithValue(active);
        cmd.Parameters.AddWithValue((short)annees);
        cmd.Parameters.AddWithValue(utilisateurId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> ExecuterAsync(bool simulation, long? utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT patients_inactifs_anonymiser($1, $2)");
        cmd.Parameters.AddWithValue(simulation);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)utilisateurId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        try
        {
            return (int)(await cmd.ExecuteScalarAsync(ct))!;
        }
        catch (PostgresException e) when (e.SqlState == "P0001")
        {
            throw new RegleMetierException(e.MessageText);
        }
    }
}
