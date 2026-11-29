using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Reseau;

namespace Pharma.Infrastructure.Reseau;

/// <summary>Exceptions de réglage par réseau (script 192, table reseau_exception) ; la table part au serveur central par la synchronisation.</summary>
public sealed class ReseauExceptionsSql(NpgsqlDataSource db) : IReseauExceptionsDepot
{
    public async Task<IReadOnlyList<ExceptionReseau>> ListerAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT reseau, actif, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour
            FROM reseau_exception ORDER BY reseau
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<ExceptionReseau>();
        while (await r.ReadAsync(ct))
            liste.Add(new ExceptionReseau(r.GetString(0), r.IsDBNull(1) ? null : r.GetBoolean(1), r.IsDBNull(2) ? null : r.GetBoolean(2),
                r.IsDBNull(3) ? null : r.GetBoolean(3), r.IsDBNull(4) ? null : r.GetInt32(4), r.IsDBNull(5) ? null : r.GetInt32(5),
                r.IsDBNull(6) ? null : r.GetInt32(6)));
        return liste;
    }

    public async Task EnregistrerAsync(ExceptionReseau e, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Ligne réécrite seulement si elle change : rien ne part au serveur central pour une exception inchangée
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO reseau_exception (reseau, actif, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour, modifie_le, modifie_par)
            VALUES ($1, $2, $3, $4, $5, $6, $7, now(), $8)
            ON CONFLICT (reseau) DO UPDATE SET actif = EXCLUDED.actif, exclure_psychotropes = EXCLUDED.exclure_psychotropes,
                exclure_sensibles = EXCLUDED.exclure_sensibles, plafond_boites = EXCLUDED.plafond_boites, reserve_boites = EXCLUDED.reserve_boites,
                recherches_jour = EXCLUDED.recherches_jour, modifie_le = now(), modifie_par = EXCLUDED.modifie_par
            WHERE (reseau_exception.actif, reseau_exception.exclure_psychotropes, reseau_exception.exclure_sensibles, reseau_exception.plafond_boites,
                   reseau_exception.reserve_boites, reseau_exception.recherches_jour)
                  IS DISTINCT FROM (EXCLUDED.actif, EXCLUDED.exclure_psychotropes, EXCLUDED.exclure_sensibles, EXCLUDED.plafond_boites,
                   EXCLUDED.reserve_boites, EXCLUDED.recherches_jour)
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(e.Reseau);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.Actif ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.ExclurePsychotropes ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.ExclureSensibles ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.PlafondBoites ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.ReserveBoites ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.RecherchesJour ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Journal des actions dans la même transaction : pas de réglage sans trace, pas de trace sans réglage
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct);
        await tx.CommitAsync(ct);
    }

    public async Task<bool> RetirerAsync(string reseau, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        int lignes;
        await using (var cmd = new NpgsqlCommand("DELETE FROM reseau_exception WHERE reseau = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(reseau);
            lignes = await cmd.ExecuteNonQueryAsync(ct);
        }
        if (lignes > 0)
            await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
                journal.PermissionCode, ct);
        await tx.CommitAsync(ct);
        return lignes > 0;
    }

    public async Task PurgerAsync(string reseau, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("DELETE FROM reseau_exception WHERE reseau = $1");
        cmd.Parameters.AddWithValue(reseau);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
