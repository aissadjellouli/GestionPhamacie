using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Sauvegardes;

namespace Pharma.Infrastructure.Sauvegardes;

/// <summary>Clé PUBLIQUE de restauration et essais de restauration (script 251).</summary>
public sealed class CleSauvegardeSql(NpgsqlDataSource db) : ICleSauvegardeDepot
{
    public async Task<CleSauvegardeActive?> ActiveAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT c.id, c.empreinte, c.cle_publique, c.creee_le, u.nom_complet, c.copie_centrale_le, c.copies_confirmees_le
            FROM cle_sauvegarde c LEFT JOIN utilisateur u ON u.id = c.creee_par
            WHERE c.retiree_le IS NULL
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new CleSauvegardeActive(r.GetInt64(0), r.GetString(1), r.GetFieldValue<byte[]>(2), r.GetDateTime(3), r.IsDBNull(4) ? null : r.GetString(4),
            r.IsDBNull(5) ? null : r.GetDateTime(5), r.IsDBNull(6) ? null : r.GetDateTime(6));
    }

    public async Task<long> EnregistrerAsync(byte[] clePublique, string empreinte, long titulaireId, Application.Commun.JournalDansTransaction journal,
        CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await using (var retirer = new NpgsqlCommand("UPDATE cle_sauvegarde SET retiree_le = now(), retiree_par = $1 WHERE retiree_le IS NULL", cnx, tx))
        {
            retirer.Parameters.AddWithValue(titulaireId);
            await retirer.ExecuteNonQueryAsync(ct);
        }
        long id;
        await using (var ajouter = new NpgsqlCommand("INSERT INTO cle_sauvegarde (empreinte, cle_publique, creee_par) VALUES ($1, $2, $3) RETURNING id", cnx, tx))
        {
            ajouter.Parameters.AddWithValue(empreinte);
            ajouter.Parameters.AddWithValue(clePublique);
            ajouter.Parameters.AddWithValue(titulaireId);
            id = (long)(await ajouter.ExecuteScalarAsync(ct))!;
        }
        // Journal dans la même transaction : la clé n'entre en service que si sa création est tracée
        await Securite.JournalSql.EcrireAsync(cnx, tx, titulaireId, journal.Action, journal.TableCible, id, journal.Details, journal.PermissionCode, ct);
        await tx.CommitAsync(ct);
        return id;
    }

    public Task NoterCopieCentraleAsync(long id, DateTime utc, CancellationToken ct = default) =>
        PoserDateAsync("UPDATE cle_sauvegarde SET copie_centrale_le = $2 WHERE id = $1 AND copie_centrale_le IS NULL", id, utc, ct);

    public Task NoterCopiesConfirmeesAsync(long id, DateTime utc, CancellationToken ct = default) =>
        PoserDateAsync("UPDATE cle_sauvegarde SET copies_confirmees_le = $2 WHERE id = $1 AND copies_confirmees_le IS NULL", id, utc, ct);

    private async Task PoserDateAsync(string sql, long id, DateTime utc, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<long> NoterEssaiAsync(NouvelEssaiRestauration e, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO essai_restauration (fait_par, emplacement, fichier, chiffree, empreinte_cle, secret_utilise, reussi, message)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8) RETURNING id
            """);
        cmd.Parameters.AddWithValue(e.FaitPar);
        cmd.Parameters.AddWithValue(e.Emplacement);
        cmd.Parameters.AddWithValue(e.Fichier.Length > 260 ? e.Fichier[..260] : e.Fichier);
        cmd.Parameters.AddWithValue(e.Chiffree);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.EmpreinteCle ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)e.SecretUtilise ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.AddWithValue(e.Reussi);
        cmd.Parameters.AddWithValue(e.Message);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<(EssaiRestauration? Dernier, DateTime? DernierReussi)> EssaisAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT e.id, e.fait_le, u.nom_complet, e.emplacement, e.fichier, e.chiffree, e.secret_utilise, e.reussi, e.message,
                   (SELECT max(fait_le) FROM essai_restauration WHERE reussi)
            FROM essai_restauration e LEFT JOIN utilisateur u ON u.id = e.fait_par
            ORDER BY e.fait_le DESC, e.id DESC LIMIT 1
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return (null, null);
        return (new EssaiRestauration(r.GetInt64(0), r.GetDateTime(1), r.IsDBNull(2) ? null : r.GetString(2), r.GetString(3), r.GetString(4), r.GetBoolean(5),
            r.IsDBNull(6) ? null : r.GetString(6), r.GetBoolean(7), r.GetString(8)), r.IsDBNull(9) ? null : r.GetDateTime(9));
    }

    public async Task<DateTime?> PremiereSauvegardeReussieAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT min(coalesce(fin, debut)) FROM journal_sauvegarde WHERE statut = 'reussie'");
        return await cmd.ExecuteScalarAsync(ct) is DateTime d ? d : null;
    }

    public async Task<(DateTime? NonChiffree, DateTime? Essai)> DernieresAlertesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT derniere_alerte_non_chiffree, derniere_alerte_essai_restauration FROM parametre_sauvegarde WHERE id = 1");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return (null, null);
        return (r.IsDBNull(0) ? null : r.GetDateTime(0), r.IsDBNull(1) ? null : r.GetDateTime(1));
    }

    public Task NoterAlerteNonChiffreeAsync(DateTime utc, CancellationToken ct = default) =>
        AlerteAsync("UPDATE parametre_sauvegarde SET derniere_alerte_non_chiffree = $1 WHERE id = 1", utc, ct);

    public Task NoterAlerteEssaiAsync(DateTime utc, CancellationToken ct = default) =>
        AlerteAsync("UPDATE parametre_sauvegarde SET derniere_alerte_essai_restauration = $1 WHERE id = 1", utc, ct);

    private async Task AlerteAsync(string sql, DateTime utc, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue(DateTime.SpecifyKind(utc, DateTimeKind.Utc));
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
