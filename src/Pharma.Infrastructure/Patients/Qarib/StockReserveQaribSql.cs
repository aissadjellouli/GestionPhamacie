using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Patients.Qarib;

namespace Pharma.Infrastructure.Patients.Qarib;

/// <summary>
/// Stock mis de côté pour une ordonnance Tracodex Qarib (table patient_stock_reserve, script 215). Une ligne par dossier et produit ;
/// « active » tant qu'elle n'est ni retirée (encaissement, VentesEcritureSql) ni annulée ; échue, elle ne compte plus (qarib_quantite_reservee).
/// </summary>
public sealed class StockReserveQaribSql(NpgsqlDataSource db) : IStockReserveQarib
{
    public async Task<IReadOnlyDictionary<long, int>> StockLibreAsync(IReadOnlyCollection<long> produits, CancellationToken ct = default)
    {
        var resultat = new Dictionary<long, int>();
        if (produits.Count == 0) return resultat;
        await using var cmd = db.CreateCommand("SELECT p, qarib_stock_libre(p) FROM unnest($1::bigint[]) AS p");
        cmd.Parameters.Add(new NpgsqlParameter { Value = produits.Distinct().ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) resultat[r.GetInt64(0)] = Math.Max(0, r.GetInt32(1));
        return resultat;
    }

    public async Task MettreDeCoteAsync(string dossierId, IReadOnlyList<LigneAMettreDeCote> lignes, DateTime expireLeUtc, CancellationToken ct = default)
    {
        if (lignes.Count == 0) return;
        // Rejugée (ordonnance reprise) : la mise de côté encore active est remplacée ; une ligne retirée ou annulée n'est jamais rouverte
        await using var cmd = db.CreateCommand("""
            INSERT INTO patient_stock_reserve (dossier_id, produit_id, quantite, expire_le)
            SELECT $1, l.produit, l.quantite, $4 FROM unnest($2::bigint[], $3::int[]) AS l(produit, quantite)
            ON CONFLICT (dossier_id, produit_id) DO UPDATE
                SET quantite = EXCLUDED.quantite, expire_le = EXCLUDED.expire_le, maj_le = now()
                WHERE patient_stock_reserve.etat = 'active'
            """);
        cmd.Parameters.AddWithValue(dossierId);
        cmd.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.ProduitId).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
        cmd.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.Quantite).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer });
        cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(expireLeUtc, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task MiroiterAsync(IReadOnlyList<ReservationAMiroiter> reservations, bool listeComplete, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        foreach (var r in reservations)
        {
            if (r.Lignes.Count == 0) continue;
            // Réservation du central (principale ou complément confirmé ici) : reliée par dossier + produit ; jamais rouverte si retirée ou annulée
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO patient_stock_reserve (dossier_id, reservation_id, produit_id, quantite, expire_le)
                SELECT $1, $2, l.produit, l.quantite, $5 FROM unnest($3::bigint[], $4::int[]) AS l(produit, quantite)
                ON CONFLICT (dossier_id, produit_id) DO UPDATE
                    SET reservation_id = EXCLUDED.reservation_id, quantite = EXCLUDED.quantite, expire_le = EXCLUDED.expire_le, maj_le = now()
                    WHERE patient_stock_reserve.etat = 'active'
                """, cx, tx);
            cmd.Parameters.AddWithValue(r.DossierId);
            cmd.Parameters.AddWithValue(r.ReservationId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = r.Lignes.Select(l => l.ProduitId).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = r.Lignes.Select(l => l.Quantite).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer });
            cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(r.ExpireLeUtc, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
            await cmd.ExecuteNonQueryAsync(ct);
        }
        if (listeComplete)
        {
            // Toutes les réservations actives de l'officine sont connues : une mise de côté reliée à une réservation absente est annulée ici
            await using var cmd = new NpgsqlCommand("""
                UPDATE patient_stock_reserve SET etat = 'annulee', maj_le = now()
                WHERE etat = 'active'
                  AND (   (reservation_id IS NOT NULL AND NOT (reservation_id = ANY($1)))
                       -- pas encore reliée (central injoignable au jugement) : son dossier n'a plus de réservation active au central
                       OR (reservation_id IS NULL AND NOT (dossier_id = ANY($2)) AND cree_le < now() - interval '2 minutes'))
                """, cx, tx);
            cmd.Parameters.Add(new NpgsqlParameter { Value = reservations.Select(r => r.ReservationId).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = reservations.Select(r => r.DossierId).Distinct().ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task AnnulerAsync(string reservationId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("UPDATE patient_stock_reserve SET etat = 'annulee', maj_le = now() WHERE reservation_id = $1 AND etat = 'active'");
        cmd.Parameters.AddWithValue(reservationId);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
