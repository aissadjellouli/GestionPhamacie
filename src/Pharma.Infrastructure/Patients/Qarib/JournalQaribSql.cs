using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;

namespace Pharma.Infrastructure.Patients.Qarib;

/// <summary>
/// Écriture du journal des événements Tracodex Qarib (script 217, patient_qarib_evenement) pour les statistiques, DANS la transaction de l'action métier.
/// Une erreur d'écriture ne bloque jamais l'action : l'appel est entouré d'un savepoint, l'erreur est tracée au journal technique (type d'événement et
/// code SQL seulement : ni dossier, ni employé, ni motif) et l'action continue. Aucune donnée du patient n'est transmise : la base ne garde que l'empreinte
/// salée du dossier et de la réservation.
/// </summary>
public static class JournalQaribSql
{
    private const string Savepoint = "qarib_stat";

    /// <summary>Écrit l'événement ; renvoie faux (et trace) s'il a été refusé. Ne lève jamais d'erreur de base, sauf annulation demandée.</summary>
    public static async Task<bool> NoterAsync(NpgsqlConnection cx, NpgsqlTransaction tx, ILogger? log, string dossierId, string? reservationId, string evenement,
        string? motif, string? auteur, long? utilisateurId, long? venteId, decimal? montant, CancellationToken ct, DateTime? survenuLeUtc = null)
    {
        await tx.SaveAsync(Savepoint, ct);
        try
        {
            await using var cmd = new NpgsqlCommand("SELECT patient_qarib_evenement_noter($1, $2, $3, $4, $5, $6, $7, $8, COALESCE($9, now()))", cx, tx);
            cmd.Parameters.AddWithValue(dossierId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)reservationId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.AddWithValue(evenement);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)motif ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)auteur ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)utilisateurId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)venteId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)montant ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Numeric });
            cmd.Parameters.Add(new NpgsqlParameter { Value = survenuLeUtc is { } le ? DateTime.SpecifyKind(le, DateTimeKind.Utc) : DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            await cmd.ExecuteNonQueryAsync(ct);
            await tx.ReleaseAsync(Savepoint, ct);
            return true;
        }
        catch (PostgresException e)
        {
            await tx.RollbackAsync(Savepoint, ct);
            log?.LogWarning("Qarib : événement statistique « {Evenement} » non écrit (code SQL {CodeSql}), l'action continue", evenement, e.SqlState);
            return false;
        }
    }

    /// <summary>Vrai si le journal a déjà un événement de ce type pour cette réservation (verrou de la réservation jusqu'à la fin de la transaction). Erreur de base : vrai (on n'écrit rien).</summary>
    public static async Task<bool> ADejaAsync(NpgsqlConnection cx, NpgsqlTransaction tx, string reservationId, string[] evenements, CancellationToken ct)
    {
        await tx.SaveAsync(Savepoint, ct);
        try
        {
            await using (var verrou = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtextextended($1, 0)), patient_qarib_sel_assurer()", cx, tx))
            {
                verrou.Parameters.AddWithValue(reservationId);
                await verrou.ExecuteNonQueryAsync(ct);
            }
            await using var cmd = new NpgsqlCommand(
                "SELECT EXISTS (SELECT 1 FROM patient_qarib_evenement WHERE reservation_cle = patient_qarib_empreinte($1) AND evenement = ANY($2))", cx, tx);
            cmd.Parameters.AddWithValue(reservationId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = evenements, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
            var r = (bool)(await cmd.ExecuteScalarAsync(ct))!;
            await tx.ReleaseAsync(Savepoint, ct);
            return r;
        }
        catch (PostgresException)
        {
            await tx.RollbackAsync(Savepoint, ct);
            return true;
        }
    }

    /// <summary>Montant annoncé de l'événement « reservee » de cette réservation, s'il existe (sel déjà créé par ADejaAsync).</summary>
    public static async Task<decimal?> MontantAnnonceAsync(NpgsqlConnection cx, NpgsqlTransaction tx, string reservationId, CancellationToken ct)
    {
        await tx.SaveAsync(Savepoint, ct);
        try
        {
            await using var cmd = new NpgsqlCommand(
                "SELECT montant_annonce FROM patient_qarib_evenement WHERE reservation_cle = patient_qarib_empreinte($1) AND evenement = 'reservee' ORDER BY id LIMIT 1", cx, tx);
            cmd.Parameters.AddWithValue(reservationId);
            var r = await cmd.ExecuteScalarAsync(ct) is decimal d ? d : (decimal?)null;
            await tx.ReleaseAsync(Savepoint, ct);
            return r;
        }
        catch (PostgresException)
        {
            await tx.RollbackAsync(Savepoint, ct);
            return null;
        }
    }

    /// <summary>Parmi ces réservations, celles qui ont déjà un événement de l'un de ces types (une seule requête). Erreur de base : toutes (on n'écrit rien).</summary>
    public static async Task<HashSet<string>> DejaNoteesAsync(NpgsqlConnection cx, NpgsqlTransaction tx, IReadOnlyCollection<string> reservations, string[] evenements, CancellationToken ct)
    {
        var deja = new HashSet<string>();
        if (reservations.Count == 0) return deja;
        await tx.SaveAsync(Savepoint, ct);
        try
        {
            await using (var sel = new NpgsqlCommand("SELECT patient_qarib_sel_assurer()", cx, tx)) await sel.ExecuteNonQueryAsync(ct);
            await using var cmd = new NpgsqlCommand("""
                SELECT x FROM unnest($1::text[]) AS x
                WHERE EXISTS (SELECT 1 FROM patient_qarib_evenement e WHERE e.reservation_cle = patient_qarib_empreinte(x) AND e.evenement = ANY($2))
                """, cx, tx);
            cmd.Parameters.Add(new NpgsqlParameter { Value = reservations.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = evenements, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
            await using (var r = await cmd.ExecuteReaderAsync(ct))
                while (await r.ReadAsync(ct)) deja.Add(r.GetString(0));
            await tx.ReleaseAsync(Savepoint, ct);
            return deja;
        }
        catch (PostgresException)
        {
            await tx.RollbackAsync(Savepoint, ct);
            return [.. reservations];
        }
    }
}
