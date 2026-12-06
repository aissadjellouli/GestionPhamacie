using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Notifications;
using Pharma.Application.Patients.Qarib;

namespace Pharma.Infrastructure.Patients.Qarib;

/// <summary>
/// Stock mis de côté pour une ordonnance Tracodex Qarib (table patient_stock_reserve, script 215). Une ligne par dossier et produit ;
/// « active » tant qu'elle n'est ni retirée (encaissement, VentesEcritureSql) ni annulée ; échue, elle ne compte plus (qarib_quantite_reservee).
/// </summary>
public sealed class StockReserveQaribSql(NpgsqlDataSource db, ILogger<StockReserveQaribSql>? log = null, IAlertesTitulaire? alertes = null) : IStockReserveQarib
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

    public async Task<IReadOnlyDictionary<long, int>> MettreDeCoteAsync(string dossierId, IReadOnlyList<LigneAMettreDeCote> lignes, DateTime expireLeUtc, CancellationToken ct = default)
    {
        var retenues = new Dictionary<long, int>();
        if (lignes.Count == 0) return retenues;
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Produits verrouillés (id croissant, même ordre que la vente) : le stock libre relu ici ne bouge plus jusqu'à l'écriture ; une vente au comptoir
        // ou un autre jugement sur la dernière boîte attend (revue du 2026-12-05). Jamais plus que le stock libre : la quantité est bornée, une ligne
        // sans aucune boîte libre n'est pas mise de côté. La mise de côté encore active du même dossier (rejugée) compte comme libre pour lui.
        var produits = lignes.Select(l => l.ProduitId).Distinct().Order().ToArray();
        await using (var cmd = new NpgsqlCommand("SELECT id FROM produit WHERE id = ANY($1) ORDER BY id FOR UPDATE", cx, tx))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = produits, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Rejugée (ordonnance reprise) : la mise de côté encore active est remplacée ; une ligne retirée ou annulée n'est jamais rouverte
        // Tout ou rien par produit ; RETURNING : ce qui est réellement mis de côté (une ligne retirée ou annulée n'est jamais rouverte)
        await using (var cmd = new NpgsqlCommand("""
            WITH l AS (
                SELECT l.produit, l.quantite,
                       qarib_stock_libre(l.produit) + COALESCE((SELECT r.quantite FROM patient_stock_reserve r WHERE r.dossier_id = $1 AND r.produit_id = l.produit
                                                                 AND r.etat = 'active' AND r.expire_le > now()), 0) AS libre
                FROM unnest($2::bigint[], $3::int[]) AS l(produit, quantite))
            INSERT INTO patient_stock_reserve (dossier_id, produit_id, quantite, expire_le)
            SELECT $1, l.produit, l.quantite, $4 FROM l WHERE l.quantite > 0 AND l.libre >= l.quantite
            ON CONFLICT (dossier_id, produit_id) DO UPDATE
                SET quantite = EXCLUDED.quantite, expire_le = EXCLUDED.expire_le, maj_le = now()
                WHERE patient_stock_reserve.etat = 'active'
            RETURNING produit_id, quantite
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(dossierId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.ProduitId).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.Quantite).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer });
            cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(expireLeUtc, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) retenues[r.GetInt64(0)] = r.GetInt32(1);
        }
        // Rejugée : un produit qui n'est plus mis de côté ne garde pas l'ancienne réservation active de ce dossier. Provisoire (pas encore reliée
        // au central) : supprimée, pour qu'un jugement suivant puisse la reprendre ; reliée au central : annulée (jamais rouverte)
        await using (var cmd = new NpgsqlCommand("""
            WITH retiree AS (
                DELETE FROM patient_stock_reserve
                WHERE dossier_id = $1 AND etat = 'active' AND reservation_id IS NULL AND NOT (produit_id = ANY($2)) RETURNING id)
            UPDATE patient_stock_reserve SET etat = 'annulee', maj_le = now()
            WHERE dossier_id = $1 AND etat = 'active' AND reservation_id IS NOT NULL AND NOT (produit_id = ANY($2))
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(dossierId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = retenues.Keys.ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return retenues;
    }

    public async Task<DateTime> HeureBaseUtcAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT now()");
        return DateTime.SpecifyKind(((DateTime)(await cmd.ExecuteScalarAsync(ct))!).ToUniversalTime(), DateTimeKind.Utc);
    }

    public async Task LibererNonTransmiseAsync(string dossierId, CancellationToken ct = default)
    {
        // Provisoire, jamais reliée à une réservation du central : supprimée, qu'elle soit encore active (le stock libre ne la compte plus contre son propre dossier)
        // ou déjà annulée par la relève (« annulee » sans réservation : jamais rouverte, elle empêcherait toute nouvelle mise de côté du dossier).
        // Une ligne reliée à une réservation, retirée ou annulée au central, n'est jamais touchée.
        await using var cmd = db.CreateCommand("DELETE FROM patient_stock_reserve WHERE dossier_id = $1 AND etat IN ('active', 'annulee') AND reservation_id IS NULL");
        cmd.Parameters.AddWithValue(dossierId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task LibererNonTransmiseSaufRecenteAsync(string dossierId, TimeSpan recente, CancellationToken ct = default)
    {
        // Comme LibererNonTransmiseAsync, mais une provisoire ACTIVE modifiée depuis moins de « recente » reste : le central peut encore traiter l'envoi de l'essai précédent,
        // le nouvel essai la met à jour (MettreDeCoteAsync remplace la ligne active). Une provisoire annulée par la relève est toujours supprimée.
        await using var cmd = db.CreateCommand("""
            DELETE FROM patient_stock_reserve
            WHERE dossier_id = $1 AND reservation_id IS NULL AND (etat = 'annulee' OR (etat = 'active' AND maj_le <= now() - $2))
            """);
        cmd.Parameters.AddWithValue(dossierId);
        cmd.Parameters.Add(new NpgsqlParameter { Value = recente, NpgsqlDbType = NpgsqlDbType.Interval });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> MiseDeCoteExisteAsync(string dossierId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT EXISTS (SELECT 1 FROM patient_stock_reserve WHERE dossier_id = $1)");
        cmd.Parameters.AddWithValue(dossierId);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<IReadOnlyCollection<long>> ProduitsReliesActifsAsync(string dossierId, CancellationToken ct = default)
    {
        var produits = new List<long>();
        await using var cmd = db.CreateCommand("SELECT produit_id FROM patient_stock_reserve WHERE dossier_id = $1 AND etat = 'active' AND reservation_id IS NOT NULL");
        cmd.Parameters.AddWithValue(dossierId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) produits.Add(r.GetInt64(0));
        return produits;
    }

    public async Task RaccourcirProvisoireAsync(string dossierId, DateTime expireLeUtc, CancellationToken ct = default)
    {
        // Seulement vers une date plus proche : jamais prolongée
        await using var cmd = db.CreateCommand("UPDATE patient_stock_reserve SET expire_le = $2, maj_le = now() WHERE dossier_id = $1 AND etat = 'active' AND reservation_id IS NULL AND expire_le > $2");
        cmd.Parameters.AddWithValue(dossierId);
        cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(expireLeUtc, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task MiroiterAsync(IReadOnlyList<ReservationAMiroiter> reservations, bool listeComplete, CancellationToken ct = default,
        Func<CancellationToken, Task<IReadOnlyDictionary<string, ReservationTerminee>?>>? terminees = null, DateTime? maintenantUtc = null, DateTime? lectureDebutUtc = null)
    {
        // Cause des fins lue AVANT la transaction : jamais d'appel au central pendant que des verrous sont tenus (caisse bloquée si le central est lent)
        IReadOnlyDictionary<string, ReservationTerminee>? causes = null;
        if (listeComplete && terminees is not null && await AnnulationAVenirAsync(reservations, ct))
        {
            try { causes = await terminees(ct); }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                // Sans la cause lue au central, l'heuristique classe les fins ; aucune donnée de patient dans la trace
                causes = null;
                log?.LogWarning(e, "Causes de fin des réservations Qarib non lues au central : classement par défaut ({Type})", e.GetType().Name);
            }
        }
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Statistiques (script 217) : réservations du central jamais encore notées « reservee » (une requête ; l'écriture revérifie sous verrou)
        var vues = await JournalQaribSql.DejaNoteesAsync(cx, tx, reservations.Where(r => r.Lignes.Count > 0).Select(r => r.ReservationId).Distinct().ToList(), ["reservee"], ct);
        var repriseRefusee = 0;   // lignes provisoires échues non reprises faute de stock (alerte après la transaction)
        foreach (var r in reservations)
        {
            if (r.Lignes.Count == 0) continue;
            var produitsReservation = r.Lignes.Select(l => l.ProduitId).ToArray();
            // Mise de côté provisoire ÉCHUE (délai incertain dépassé) du même dossier : elle ne comptait plus contre le stock libre, la rouvrir sans revérifier pourrait vendre deux fois
            // la dernière boîte. Produits verrouillés (id croissant, comme la vente) puis stock libre relu dans le même ordre d'écriture que MettreDeCoteAsync.
            var echues = new List<long>();
            await using (var pre = new NpgsqlCommand("""
                SELECT produit_id FROM patient_stock_reserve
                WHERE dossier_id = $1 AND etat = 'active' AND reservation_id IS NULL AND expire_le <= now() AND produit_id = ANY($2)
                """, cx, tx))
            {
                pre.Parameters.AddWithValue(r.DossierId);
                pre.Parameters.Add(new NpgsqlParameter { Value = produitsReservation, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
                await using var rd = await pre.ExecuteReaderAsync(ct);
                while (await rd.ReadAsync(ct)) echues.Add(rd.GetInt64(0));
            }
            if (echues.Count > 0)
            {
                await using var verrou = new NpgsqlCommand("SELECT id FROM produit WHERE id = ANY($1) ORDER BY id FOR UPDATE", cx, tx);
                verrou.Parameters.Add(new NpgsqlParameter { Value = echues.Order().ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
                await verrou.ExecuteNonQueryAsync(ct);
            }
            // Réservation du central (principale ou complément confirmé ici) : reliée par dossier + produit ; jamais rouverte si retirée ou annulée ;
            // une provisoire échue n'est reprise que si le stock libre couvre sa quantité
            var reliees = new HashSet<long>();
            await using (var cmd = new NpgsqlCommand("""
                INSERT INTO patient_stock_reserve (dossier_id, reservation_id, produit_id, quantite, expire_le)
                SELECT $1, $2, l.produit, l.quantite, $5 FROM unnest($3::bigint[], $4::int[]) AS l(produit, quantite)
                ON CONFLICT (dossier_id, produit_id) DO UPDATE
                    SET reservation_id = EXCLUDED.reservation_id, quantite = EXCLUDED.quantite, expire_le = EXCLUDED.expire_le, maj_le = now()
                    WHERE patient_stock_reserve.etat = 'active'
                      AND (patient_stock_reserve.reservation_id IS NOT NULL OR patient_stock_reserve.expire_le > now()
                           OR qarib_stock_libre(patient_stock_reserve.produit_id) >= EXCLUDED.quantite)
                RETURNING produit_id
                """, cx, tx))
            {
                cmd.Parameters.AddWithValue(r.DossierId);
                cmd.Parameters.AddWithValue(r.ReservationId);
                cmd.Parameters.Add(new NpgsqlParameter { Value = produitsReservation, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
                cmd.Parameters.Add(new NpgsqlParameter { Value = r.Lignes.Select(l => l.Quantite).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer });
                cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(r.ExpireLeUtc, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
                await using var rd = await cmd.ExecuteReaderAsync(ct);
                while (await rd.ReadAsync(ct)) reliees.Add(rd.GetInt64(0));
            }
            var refusees = echues.Where(p => !reliees.Contains(p)).ToArray();
            if (refusees.Length > 0)
            {
                // Non reprise : annulée (jamais rouverte), sinon chaque relève la présenterait de nouveau ; le titulaire est prévenu après la transaction
                await using var annule = new NpgsqlCommand("UPDATE patient_stock_reserve SET etat = 'annulee', maj_le = now() WHERE dossier_id = $1 AND etat = 'active' AND reservation_id IS NULL AND produit_id = ANY($2)", cx, tx);
                annule.Parameters.AddWithValue(r.DossierId);
                annule.Parameters.Add(new NpgsqlParameter { Value = refusees, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Bigint });
                await annule.ExecuteNonQueryAsync(ct);
                repriseRefusee += refusees.Length;
            }
            if (!vues.Contains(r.ReservationId) && !await JournalQaribSql.ADejaAsync(cx, tx, r.ReservationId, ["reservee"], ct))
                await JournalQaribSql.NoterAsync(cx, tx, log, r.DossierId, r.ReservationId, "reservee", null, null, null, null, r.MontantAnnonce, ct);
        }
        if (listeComplete)
        {
            // Toutes les réservations actives de l'officine sont connues : une mise de côté reliée à une réservation absente est annulée ici
            await using var cmd = new NpgsqlCommand("""
                UPDATE patient_stock_reserve SET etat = 'annulee', maj_le = now()
                WHERE etat = 'active'
                  AND (   (reservation_id IS NOT NULL AND NOT (reservation_id = ANY($1))
                           -- reliée (ou modifiée) après le début de la lecture de la liste : la liste lue ne pouvait pas la connaître
                           AND ($3::timestamptz IS NULL OR maj_le < $3))
                       -- pas encore reliée (central injoignable au jugement) : son dossier n'a plus de réservation active au central
                       -- et rien ne l'a modifiée depuis le délai d'un envoi incertain : le central peut encore traiter l'envoi d'un jugement
                       OR (reservation_id IS NULL AND NOT (dossier_id = ANY($2)) AND maj_le < now() - $4))
                RETURNING dossier_id, reservation_id, expire_le
                """, cx, tx);
            cmd.Parameters.Add(new NpgsqlParameter { Value = reservations.Select(r => r.ReservationId).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = reservations.Select(r => r.DossierId).Distinct().ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = lectureDebutUtc is { } debut ? DateTime.SpecifyKind(debut, DateTimeKind.Utc) : DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            cmd.Parameters.Add(new NpgsqlParameter { Value = RegleStockReserveQarib.DelaiProvisoireIncertain, NpgsqlDbType = NpgsqlDbType.Interval });
            var fins =new Dictionary<string, (string Dossier, DateTime Expire)>();
            await using (var rd = await cmd.ExecuteReaderAsync(ct))
                while (await rd.ReadAsync(ct))
                    if (!rd.IsDBNull(1)) fins.TryAdd(rd.GetString(1), (rd.GetString(0), DateTime.SpecifyKind(rd.GetDateTime(2), DateTimeKind.Utc)));
            // Statistiques : une fin par réservation (pas par produit), jamais deux fois ; la mise de côté jamais reliée n'a pas de réservation
            var deja = await JournalQaribSql.DejaNoteesAsync(cx, tx, fins.Keys.ToList(), ["annulee", "echue", "retiree"], ct);
            foreach (var (reservation, f) in fins)
            {
                if (deja.Contains(reservation) || await JournalQaribSql.ADejaAsync(cx, tx, reservation, ["annulee", "echue", "retiree"], ct)) continue;
                var fin = RegleStockReserveQarib.ClasserFin(f.Expire, maintenantUtc ?? DateTime.UtcNow, causes is not null && causes.TryGetValue(reservation, out var t) ? t : null);
                var montant = await JournalQaribSql.MontantAnnonceAsync(cx, tx, reservation, ct);
                await JournalQaribSql.NoterAsync(cx, tx, log, f.Dossier, reservation, fin.Evenement, null, fin.Auteur, fin.UtilisateurId, null, montant, ct, fin.SurvenuLeUtc);
            }
        }
        await tx.CommitAsync(ct);
        if (repriseRefusee > 0) await AlerterAsync(repriseRefusee);
    }

    /// <summary>Alerte au titulaire, jamais bloquante ni porteuse de donnée de patient ; un échec d'envoi est seulement tracé.</summary>
    private async Task AlerterAsync(int produits)
    {
        log?.LogWarning("Mise de côté Qarib provisoire échue non reprise faute de stock ({Produits} produit(s))", produits);
        if (alertes is null) return;
        try { await alertes.SurveillanceAsync(RegleStockReserveQarib.AlerteStockInsuffisant(produits), true, CancellationToken.None); }
        catch (Exception e) when (e is not OperationCanceledException) { log?.LogWarning(e, "Alerte Qarib (stock insuffisant à la liaison) non envoyée ({Type})", e.GetType().Name); }
    }

    /// <summary>Vrai si une mise de côté active reliée n'est plus dans la liste du central (une fin sera à noter) : évite d'appeler le central pour rien.</summary>
    private async Task<bool> AnnulationAVenirAsync(IReadOnlyList<ReservationAMiroiter> reservations, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand("SELECT EXISTS (SELECT 1 FROM patient_stock_reserve WHERE etat = 'active' AND reservation_id IS NOT NULL AND NOT (reservation_id = ANY($1)))");
        cmd.Parameters.Add(new NpgsqlParameter { Value = reservations.Select(r => r.ReservationId).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task AnnulerAsync(string reservationId, CancellationToken ct = default, long? utilisateurId = null)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        string? dossier = null;
        await using (var cmd = new NpgsqlCommand("UPDATE patient_stock_reserve SET etat = 'annulee', maj_le = now() WHERE reservation_id = $1 AND etat = 'active' RETURNING dossier_id", cx, tx))
        {
            cmd.Parameters.AddWithValue(reservationId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) dossier ??= r.GetString(0);
        }
        // Statistiques : annulation par l'employé, confirmée par le central (le miroir écrit les autres fins)
        if (dossier is not null && utilisateurId is { } employe && !await JournalQaribSql.ADejaAsync(cx, tx, reservationId, ["annulee", "echue", "retiree"], ct))
            await JournalQaribSql.NoterAsync(cx, tx, log, dossier, reservationId, "annulee", null, "employe", employe, null, await JournalQaribSql.MontantAnnonceAsync(cx, tx, reservationId, ct), ct);
        await tx.CommitAsync(ct);
    }
}
