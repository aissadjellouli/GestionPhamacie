using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Patients.Qarib;

namespace Pharma.Infrastructure.Patients.Qarib;

/// <summary>
/// Refus d'une ordonnance Tracodex Qarib à la réception (table patient_refus_reception_locale, script 216). Le jour est celui du fuseau de la
/// base (celui de l'officine) ; la semaine est de 7 jours glissants.
/// </summary>
public sealed class RefusReceptionQaribSql(NpgsqlDataSource db, ILogger<RefusReceptionQaribSql>? log = null) : IRefusReceptionQaribDepot
{
    public async Task<(string Employe, int Jour, int Semaine, bool Effacee)> EnregistrerAsync(string dossierId, long utilisateurId, string? poste, string motif, string? commentaire,
        JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Un employé à la fois : deux refus simultanés du même employé (deux postes) sont comptés l'un après l'autre, l'alerte de seuil n'est jamais perdue
        await using (var verrou = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext('patient_refus_reception_locale'), $1)", cx, tx))
        {
            verrou.Parameters.AddWithValue(unchecked((int)utilisateurId));
            await verrou.ExecuteNonQueryAsync(ct);
        }
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO patient_refus_reception_locale (dossier_id, utilisateur_id, poste, motif, commentaire) VALUES ($1, $2, $3, $4, $5)
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(dossierId);
            cmd.Parameters.AddWithValue(utilisateurId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)(poste is { Length: > 0 } p ? p[..Math.Min(p.Length, 64)] : null) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.AddWithValue(motif);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)commentaire ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Statistiques (script 217) : motif de la liste seulement, jamais le commentaire libre
        await JournalQaribSql.NoterAsync(cx, tx, log, dossierId, null, "declinee", motif, "employe", utilisateurId, null, null, ct);
        // Photo effacée tout de suite : le dossier est parti à l'officine suivante, la ligne quitte la file de tous les postes
        int effacees;
        await using (var cmd = new NpgsqlCommand("""
            UPDATE patient_ordonnance_locale SET enveloppe = NULL, etat = 'effacee', efface_le = now(), pris_par = NULL, pris_le = NULL, prise_jusqua = NULL
            WHERE dossier_id = $1 AND enveloppe IS NOT NULL AND (pris_par IS NULL OR pris_par = $2)
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(dossierId);
            cmd.Parameters.AddWithValue(utilisateurId);
            effacees = await cmd.ExecuteNonQueryAsync(ct);
        }
        if (effacees == 1)
        {
            await using var cmd = new NpgsqlCommand("INSERT INTO patient_ordonnance_ouverture (dossier_id, utilisateur_id, action) VALUES ($1, $2, 'effacement')", cx, tx);
            cmd.Parameters.AddWithValue(dossierId);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details, journal.PermissionCode, ct);
        // Compte lu sous le verrou, refus compris : le refus qui franchit le seuil est toujours vu comme tel
        (string, int, int) compte;
        await using (var cmd = new NpgsqlCommand(Comptage, cx, tx))
        {
            cmd.Parameters.AddWithValue(utilisateurId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            compte = await r.ReadAsync(ct) ? (r.GetString(0), r.GetInt32(1), r.GetInt32(2)) : ("employé", 0, 0);
        }
        await tx.CommitAsync(ct);
        return (compte.Item1, compte.Item2, compte.Item3, effacees == 1);
    }

    private const string Comptage = """
        SELECT u.nom_complet,
               (SELECT count(*)::int FROM patient_refus_reception_locale r WHERE r.utilisateur_id = u.id AND r.refuse_le >= date_trunc('day', now())),
               (SELECT count(*)::int FROM patient_refus_reception_locale r WHERE r.utilisateur_id = u.id AND r.refuse_le > now() - interval '7 days')
        FROM utilisateur u WHERE u.id = $1
        """;

    public async Task<bool> RetenirPourRefusAsync(string dossierId, long utilisateurId, CancellationToken ct = default)
    {
        // L'état reste « à juger » : seule la retenue (10 minutes, filet : levée dès la réponse du central, sinon libérée par la relève) empêche un collègue de l'ouvrir pendant l'appel au central
        await using var cmd = db.CreateCommand("""
            UPDATE patient_ordonnance_locale SET pris_par = $2, pris_le = now(), prise_jusqua = now() + interval '10 minutes'
            WHERE dossier_id = $1 AND enveloppe IS NOT NULL AND etat = 'a_juger' AND (pris_par IS NULL OR pris_par = $2 OR prise_jusqua <= now())
            """);
        cmd.Parameters.AddWithValue(dossierId);
        cmd.Parameters.AddWithValue(utilisateurId);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task RendreApresRefusAsync(string dossierId, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            UPDATE patient_ordonnance_locale SET pris_par = NULL, pris_le = NULL, prise_jusqua = NULL
            WHERE dossier_id = $1 AND etat = 'a_juger' AND pris_par = $2
            """);
        cmd.Parameters.AddWithValue(dossierId);
        cmd.Parameters.AddWithValue(utilisateurId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<(string Employe, int Jour, int Semaine)> CompterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT u.nom_complet,
                   (SELECT count(*)::int FROM patient_refus_reception_locale r WHERE r.utilisateur_id = u.id AND r.refuse_le >= date_trunc('day', now())),
                   (SELECT count(*)::int FROM patient_refus_reception_locale r WHERE r.utilisateur_id = u.id AND r.refuse_le > now() - interval '7 days')
            FROM utilisateur u WHERE u.id = $1
            """);
        cmd.Parameters.AddWithValue(utilisateurId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? (r.GetString(0), r.GetInt32(1), r.GetInt32(2)) : ("employé", 0, 0);
    }

    public async Task<IReadOnlyList<SuiviRefusQarib>> SuiviAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT u.id, u.nom_complet,
                   count(*) FILTER (WHERE r.refuse_le >= date_trunc('day', now()))::int,
                   count(*) FILTER (WHERE r.refuse_le > now() - interval '7 days')::int,
                   count(*)::int,
                   (SELECT jsonb_object_agg(x.motif, x.n)::text FROM (SELECT y.motif, count(*)::int AS n FROM patient_refus_reception_locale y
                                                                 WHERE y.utilisateur_id = u.id AND y.refuse_le > now() - interval '30 days' GROUP BY y.motif) x)
            FROM patient_refus_reception_locale r
            JOIN utilisateur u ON u.id = r.utilisateur_id
            WHERE r.refuse_le > now() - interval '30 days'
            GROUP BY u.id, u.nom_complet
            ORDER BY count(*) FILTER (WHERE r.refuse_le > now() - interval '7 days') DESC, u.nom_complet
            """);
        var liste = new List<SuiviRefusQarib>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            var motifs = r.IsDBNull(5) ? new Dictionary<string, int>()
                : System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(r.GetString(5)) ?? [];
            liste.Add(new SuiviRefusQarib(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4), motifs));
        }
        return liste;
    }

    public async Task<Page<RefusReceptionQarib>> ListerAsync(DemandePage page, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        int total;
        await using (var c = new NpgsqlCommand("SELECT count(*)::int FROM patient_refus_reception_locale", cx)) total = (int)(await c.ExecuteScalarAsync(ct))!;
        var lignes = new List<RefusReceptionQarib>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT r.id, r.dossier_id, r.utilisateur_id, u.nom_complet, r.poste, r.motif, r.commentaire, r.refuse_le
            FROM patient_refus_reception_locale r JOIN utilisateur u ON u.id = r.utilisateur_id
            ORDER BY r.refuse_le DESC, r.id DESC LIMIT $1 OFFSET $2
            """, cx))
        {
            cmd.Parameters.AddWithValue(page.Taille);
            cmd.Parameters.AddWithValue(page.Decalage);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                lignes.Add(new RefusReceptionQarib(r.GetInt64(0), r.GetString(1), r.GetInt64(2), r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.GetString(5),
                    r.IsDBNull(6) ? null : r.GetString(6), r.GetDateTime(7)));
        }
        return new Page<RefusReceptionQarib>(lignes, total, page.Page, page.Taille);
    }
}
