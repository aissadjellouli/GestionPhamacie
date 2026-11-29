using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Synchronisation;

namespace Pharma.Infrastructure.Synchronisation;

/// <summary>
/// Lot RS3d (script local 183) : empreintes des référentiels géographiques envoyées au central, et application d'un ordre « referentiel »
/// (fonctions referentiel_empreintes et referentiel_appliquer de la base : mêmes contrôles qu'un script, une transaction, journal).
/// </summary>
public sealed class ReferentielsLocauxSql(NpgsqlDataSource db) : IReferentielsLocaux
{
    public async Task<string> EmpreintesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT referentiel_empreintes()::text");
        return (string)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<ChangementsReferentiels> AppliquerAsync(string donneesJson, bool appliquer, long? par, string auteurCentral, Guid ordre,
        CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        var liste = new List<ChangementReferentiel>();
        try
        {
            await using var cmd = new NpgsqlCommand("SELECT referentiel, ajouts, corrections, retraits, gardees FROM referentiel_appliquer($1, $2)", cnx, tx);
            cmd.Parameters.Add(new NpgsqlParameter { Value = donneesJson, NpgsqlDbType = NpgsqlDbType.Jsonb });
            cmd.Parameters.AddWithValue(appliquer);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                liste.Add(new ChangementReferentiel(r.GetString(0), r.GetFieldValue<string[]>(1), r.GetFieldValue<string[]>(2),
                    r.GetFieldValue<string[]>(3), r.GetFieldValue<string[]>(4)));
        }
        catch (PostgresException e) when (e.SqlState is PostgresErrorCodes.InvalidParameterValue or PostgresErrorCodes.InvalidTextRepresentation
                                              or PostgresErrorCodes.ForeignKeyViolation or PostgresErrorCodes.NotNullViolation or PostgresErrorCodes.CheckViolation)
        {
            throw new OrdreInapplicableException($"Ordre de référentiel refusé par la base : {e.MessageText}");
        }
        var changements = new ChangementsReferentiels(liste);
        if (appliquer)
        {
            await using var j = new NpgsqlCommand("""
                INSERT INTO journal_audit (utilisateur_id, action, table_cible, enregistrement_id, details)
                VALUES ($1, 'referentiels_mis_a_jour', 'commune', NULL, $2::jsonb)
                """, cnx, tx);
            j.Parameters.Add(new NpgsqlParameter { Value = (object?)par ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            j.Parameters.AddWithValue(System.Text.Json.JsonSerializer.Serialize(new Dictionary<string, object?>
            {
                ["referentiels"] = liste.Select(c => new { referentiel = c.Referentiel, ajouts = c.Ajouts.Count, corrections = c.Corrections.Count,
                    retraits = c.Retraits, gardees = c.Gardees.Count }),
                ["source"] = "ordre du serveur central", ["auteur_central"] = auteurCentral, ["ordre"] = ordre
            }));
            await j.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return changements;
    }
}
