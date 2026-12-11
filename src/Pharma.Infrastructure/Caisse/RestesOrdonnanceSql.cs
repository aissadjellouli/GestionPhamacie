using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;
using Pharma.Infrastructure.Lecture;

namespace Pharma.Infrastructure.Caisse;

/// <summary>Restes d'ordonnance (script 231) : lectures, clôture ; création et délivrance dans la transaction de la vente (VentesEcritureSql).</summary>
public sealed class RestesOrdonnanceSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null) : IRestesOrdonnance
{
    private static NpgsqlParameter P(object? valeur, NpgsqlDbType type) => new() { Value = valeur ?? DBNull.Value, NpgsqlDbType = type };
    private static string? Like(string? t) => t?.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    private const string Colonnes = """
        r.id, r.patient_id, trim(concat_ws(' ', pa.nom, pa.prenom)), r.produit_id, p.nom_commercial, r.quantite_prescrite, r.quantite_delivree,
        r.statut, r.cree_le, r.ordonnance_id, o.date_prescription, o.numero, o.medecin_id, m.nom, m.wilaya, r.vente_id, v.numero,
        r.motif_cloture, r.cloture_le, (SELECT max(d.le) FROM reste_ordonnance_delivrance d WHERE d.reste_id = r.id)
        """;
    private const string Jointures = """
        FROM reste_ordonnance r
        JOIN patient pa ON pa.id = r.patient_id
        JOIN produit p ON p.id = r.produit_id
        JOIN ordonnance o ON o.id = r.ordonnance_id
        LEFT JOIN medecin m ON m.id = o.medecin_id
        JOIN vente v ON v.id = r.vente_id
        """;

    private static ResteOrdonnance Lire(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetInt64(3), r.GetString(4),
        r.GetInt32(5), r.GetInt32(6), r.GetString(7), r.GetDateTime(8), r.GetInt64(9), r.GetFieldValue<DateOnly>(10),
        r.IsDBNull(11) ? null : r.GetString(11), r.IsDBNull(12) ? null : r.GetInt64(12), r.IsDBNull(13) ? null : r.GetString(13),
        r.IsDBNull(14) ? null : r.GetString(14), r.GetInt64(15), r.GetString(16), r.IsDBNull(17) ? null : r.GetString(17),
        r.IsDBNull(18) ? null : r.GetDateTime(18), r.IsDBNull(19) ? null : r.GetDateTime(19));

    public async Task<ResteOrdonnance?> ResteAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {Colonnes} {Jointures} WHERE r.id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Lire(r) : null;
    }

    public async Task<IReadOnlyList<ResteOrdonnance>> OuvertsPatientAsync(long patientId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {Colonnes} {Jointures} WHERE r.patient_id = $1 AND r.statut = 'ouvert' ORDER BY r.cree_le, r.id LIMIT 50");
        cmd.Parameters.AddWithValue(patientId);
        var liste = new List<ResteOrdonnance>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(Lire(r));
        return liste;
    }

    public async Task<Page<ResteOrdonnance>> RestesAsync(FiltreRestesOrdonnance f, DemandePage page, CancellationToken ct = default)
    {
        // Ouverts d'abord (les plus anciens en tête), puis les autres, les plus récents d'abord
        await using var cmd = db.CreateCommand($"""
            SELECT {Colonnes}, {PaginationSql.Total} {Jointures}
            WHERE CASE $1::text WHEN 'ouverts' THEN r.statut = 'ouvert' WHEN 'delivres' THEN r.statut = 'delivre'
                                WHEN 'clos' THEN r.statut = 'clos' ELSE true END
              AND ($2::bigint IS NULL OR r.patient_id = $2)
              AND ($3::text IS NULL OR sans_accent(pa.nom || ' ' || coalesce(pa.prenom, '')) ILIKE '%' || sans_accent($3) || '%' ESCAPE '\')
              AND ($4::text IS NULL OR sans_accent(p.nom_commercial) ILIKE '%' || sans_accent($4) || '%' ESCAPE '\')
            ORDER BY (r.statut = 'ouvert') DESC, CASE WHEN r.statut = 'ouvert' THEN r.cree_le END, r.cree_le DESC, r.id DESC
            {PaginationSql.Limite(5)}
            """);
        cmd.Parameters.Add(P(f.Etat, NpgsqlDbType.Text));
        cmd.Parameters.Add(P(f.PatientId, NpgsqlDbType.Bigint));
        cmd.Parameters.Add(P(Like(f.Patient), NpgsqlDbType.Text));
        cmd.Parameters.Add(P(Like(f.Produit), NpgsqlDbType.Text));
        PaginationSql.Parametres(cmd, page);
        return await PaginationSql.LireAsync(cmd, page, 20, Lire, ct);
    }

    public async Task CloreAsync(long id, string motif, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("SELECT statut FROM reste_ordonnance WHERE id = $1 FOR UPDATE", cx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            if (await cmd.ExecuteScalarAsync(ct) is not string statut) throw new RegleMetierException("Reste d'ordonnance introuvable.", "restes_patient");
            if (statut != RegleResteOrdonnance.Ouvert) throw new RegleMetierException("Ce reste d'ordonnance vient d'être délivré ou clos : rechargez la liste.", "restes_patient");
        }
        await using (var cmd = new NpgsqlCommand(
            "UPDATE reste_ordonnance SET statut = 'clos', motif_cloture = $2, cloture_le = now(), cloture_par = $3 WHERE id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(motif);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Dans la transaction de la vente : restes créés (ordonnance de la vente, boîtes délivrées maintenant) et restes délivrés (relus sous
    /// verrou : toujours ouverts, même patient, au plus ce qui reste).
    /// </summary>
    internal static async Task EcrireAsync(NpgsqlConnection cx, NpgsqlTransaction tx, RestesAEcrire restes, long venteId, long? ordonnanceId,
        long utilisateurId, CancellationToken ct)
    {
        foreach (var c in restes.Creations)
        {
            if (ordonnanceId is not { } o) throw new RegleMetierException("Reste d'ordonnance : l'ordonnance de la vente manque.", "ordonnance");
            long id;
            await using (var cmd = new NpgsqlCommand("""
                INSERT INTO reste_ordonnance (patient_id, ordonnance_id, produit_id, quantite_prescrite, quantite_delivree, vente_id, cree_par)
                VALUES ($1, $2, $3, $4, $5, $6, $7) RETURNING id
                """, cx, tx))
            {
                cmd.Parameters.AddWithValue(restes.PatientId);
                cmd.Parameters.AddWithValue(o);
                cmd.Parameters.AddWithValue(c.ProduitId);
                cmd.Parameters.AddWithValue(c.Prescrit);
                cmd.Parameters.AddWithValue(c.Delivre);
                cmd.Parameters.AddWithValue(venteId);
                cmd.Parameters.AddWithValue(utilisateurId);
                id = (long)(await cmd.ExecuteScalarAsync(ct))!;
            }
            await DelivranceAsync(cx, tx, id, venteId, c.Delivre, utilisateurId, ct);
        }
        foreach (var d in restes.Delivrances.OrderBy(d => d.ResteId))
        {
            string statut;
            int prescrit, deja;
            await using (var cmd = new NpgsqlCommand(
                "SELECT patient_id, statut, quantite_prescrite, quantite_delivree FROM reste_ordonnance WHERE id = $1 FOR UPDATE", cx, tx))
            {
                cmd.Parameters.AddWithValue(d.ResteId);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct) || r.GetInt64(0) != restes.PatientId)
                    throw new RegleMetierException($"{d.Produit} : reste d'ordonnance introuvable pour ce patient.", "restes_patient");
                (statut, prescrit, deja) = (r.GetString(1), r.GetInt32(2), r.GetInt32(3));
            }
            RegleResteOrdonnance.VerifierDelivrance(d.Produit, statut, prescrit, deja, d.Quantite);
            await DelivranceAsync(cx, tx, d.ResteId, venteId, d.Quantite, utilisateurId, ct);
            await using (var cmd = new NpgsqlCommand("UPDATE reste_ordonnance SET quantite_delivree = $2, statut = $3 WHERE id = $1", cx, tx))
            {
                cmd.Parameters.AddWithValue(d.ResteId);
                cmd.Parameters.AddWithValue(deja + d.Quantite);
                cmd.Parameters.AddWithValue(RegleResteOrdonnance.StatutApres(prescrit, deja, d.Quantite));
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }
    }

    private static async Task DelivranceAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long resteId, long venteId, int quantite, long utilisateurId,
        CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("INSERT INTO reste_ordonnance_delivrance (reste_id, vente_id, quantite, par) VALUES ($1, $2, $3, $4)", cx, tx);
        cmd.Parameters.AddWithValue(resteId);
        cmd.Parameters.AddWithValue(venteId);
        cmd.Parameters.AddWithValue(quantite);
        cmd.Parameters.AddWithValue(utilisateurId);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
