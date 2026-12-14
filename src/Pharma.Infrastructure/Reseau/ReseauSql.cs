using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Reseau;

namespace Pharma.Infrastructure.Reseau;

/// <summary>Réseau d'officines (script 178) : localisation (table pharmacie) et adhésions (table reseau_adhesion).</summary>
public sealed class ReseauSql(NpgsqlDataSource db) : IReseauDepot
{
    public async Task<ReglagesReseau> LireAsync(CancellationToken ct = default)
    {
        LocalisationPharmacie loc = new(null, null, null, null);
        await using (var cmd = db.CreateCommand("SELECT wilaya_code, commune, adresse, commune_id FROM pharmacie WHERE id = 1"))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            if (await r.ReadAsync(ct))
                loc = new LocalisationPharmacie(r.IsDBNull(0) ? null : r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1),
                    r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetInt32(3));

        var adhesions = new List<AdhesionReseau>();
        await using (var cmd = db.CreateCommand("""
            SELECT cercle, actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour, voir_tout_stock
            FROM reseau_adhesion ORDER BY array_position(ARRAY['groupe', 'sous_reseaux', 'zone'], cercle)
            """))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                adhesions.Add(new AdhesionReseau(r.GetString(0), r.GetBoolean(1), r.GetString(2), r.GetBoolean(3), r.GetBoolean(4),
                    r.IsDBNull(5) ? null : r.GetInt32(5), r.IsDBNull(6) ? null : r.GetInt32(6), r.IsDBNull(7) ? null : r.GetInt32(7), r.GetBoolean(8)));
        return new ReglagesReseau(loc, adhesions);
    }

    public async Task EnregistrerAsync(ReglagesReseau reglages, long utilisateurId, JournalDansTransaction? journal = null, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        var l = reglages.Localisation;
        await using (var cmd = new NpgsqlCommand(
            "UPDATE pharmacie SET wilaya_code = $1, commune = $2, adresse = $3, commune_id = $4 WHERE id = 1", cx, tx))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)l.WilayaCode ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)l.Commune ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)l.Adresse ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)l.CommuneId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
            await cmd.ExecuteNonQueryAsync(ct);
        }
        foreach (var a in reglages.Adhesions)
        {
            // Ligne réécrite seulement si elle change : rien ne part au serveur central pour un cercle inchangé
            await using var cmd = new NpgsqlCommand("""
                UPDATE reseau_adhesion SET actif = $2, niveau = $3, exclure_psychotropes = $4, exclure_sensibles = $5,
                       plafond_boites = $6, reserve_boites = $7, recherches_jour = $8, voir_tout_stock = $10, modifie_le = now(), modifie_par = $9
                WHERE cercle = $1
                  AND (actif, niveau, exclure_psychotropes, exclure_sensibles, plafond_boites, reserve_boites, recherches_jour, voir_tout_stock)
                      IS DISTINCT FROM ($2, $3, $4, $5, $6, $7, $8, $10)
                """, cx, tx);
            cmd.Parameters.AddWithValue(a.Cercle);
            cmd.Parameters.AddWithValue(a.Actif);
            cmd.Parameters.AddWithValue(a.Niveau);
            cmd.Parameters.AddWithValue(a.ExclurePsychotropes);
            cmd.Parameters.AddWithValue(a.ExclureSensibles);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.PlafondBoites ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.ReserveBoites ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.RecherchesJour ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
            cmd.Parameters.AddWithValue(utilisateurId);
            cmd.Parameters.AddWithValue(a.VoirToutStock);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Journal des actions dans la même transaction : pas de réglage sans trace, pas de trace sans réglage
        if (journal is not null)
            await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
                journal.PermissionCode, ct);
        await tx.CommitAsync(ct);
    }

    public async Task<ProduitReseau?> ProduitAsync(long produitId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT id, nom_commercial, num_enregistrement, code_barre FROM produit WHERE id = $1");
        cmd.Parameters.AddWithValue(produitId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new ProduitReseau(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3))
            : null;
    }

    private const string SelectionCommune = "SELECT c.id, c.nom, c.wilaya_code, d.nom, c.daira_a_confirmer FROM commune c LEFT JOIN daira d ON d.id = c.daira_id";

    public async Task<IReadOnlyList<CommuneReferentiel>> CommunesAsync(string wilaya, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(SelectionCommune + " WHERE c.wilaya_code = $1 ORDER BY c.nom");
        cmd.Parameters.AddWithValue(wilaya);
        var res = new List<CommuneReferentiel>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) res.Add(LireCommune(r));
        return res;
    }

    /// <summary>
    /// Lieux du référentiel (recherche en cascade, script central 067) : wilayas, puis daïras, puis communes dont le nom contient le texte,
    /// sans majuscules ni accents ; un nom qui commence par le texte passe d'abord. Identifiants identiques à ceux du central (script 180).
    /// </summary>
    public async Task<IReadOnlyList<LieuReferentiel>> LieuxAsync(string texte, int max, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            WITH t AS (SELECT lower(sans_accent($1)) AS m)
            SELECT x.type, x.id, x.libelle, x.detail, x.p_type, x.p_id, x.p_libelle FROM (
                SELECT 'wilaya' AS type, w.code AS id, w.code || ' · ' || w.nom AS libelle, NULL::text AS detail, 1 AS rang, lower(sans_accent(w.nom)) AS cle,
                       NULL::text AS p_type, NULL::text AS p_id, NULL::text AS p_libelle
                FROM wilaya w, t WHERE lower(sans_accent(w.nom)) LIKE '%' || t.m || '%' OR w.code = $1
                UNION ALL
                SELECT 'daira', d.id::text, 'Daïra de ' || d.nom, w.code || ' · ' || w.nom, 2, lower(sans_accent(d.nom)),
                       'wilaya', w.code, 'wilaya ' || w.code || ' · ' || w.nom
                FROM daira d JOIN wilaya w ON w.code = d.wilaya_code, t WHERE lower(sans_accent(d.nom)) LIKE '%' || t.m || '%'
                UNION ALL
                SELECT 'commune', c.id::text, c.nom, coalesce('daïra de ' || d.nom || ', ', '') || w.code || ' · ' || w.nom, 3, lower(sans_accent(c.nom)),
                       CASE WHEN d.id IS NOT NULL THEN 'daira' ELSE 'wilaya' END, coalesce(d.id::text, w.code),
                       CASE WHEN d.id IS NOT NULL THEN 'daïra de ' || d.nom ELSE 'wilaya ' || w.code || ' · ' || w.nom END
                FROM commune c JOIN wilaya w ON w.code = c.wilaya_code LEFT JOIN daira d ON d.id = c.daira_id, t
                WHERE lower(sans_accent(c.nom)) LIKE '%' || t.m || '%'
            ) x, t
            ORDER BY (x.cle LIKE t.m || '%') DESC, x.rang, x.cle, x.id
            LIMIT $2
            """);
        cmd.Parameters.AddWithValue(texte.Replace("%", "").Replace("_", ""));
        cmd.Parameters.AddWithValue(max);
        var res = new List<LieuReferentiel>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            res.Add(new LieuReferentiel(r.GetString(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5), r.IsDBNull(6) ? null : r.GetString(6)));
        return res;
    }

    public async Task<CommuneReferentiel?> CommuneAsync(int id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(SelectionCommune + " WHERE c.id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? LireCommune(r) : null;
    }

    private static CommuneReferentiel LireCommune(NpgsqlDataReader r) =>
        new(r.GetInt32(0), r.GetString(1), r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3), r.GetBoolean(4));

    public async Task<bool> WilayaConnueAsync(string code, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT EXISTS (SELECT 1 FROM wilaya WHERE code = $1)");
        cmd.Parameters.AddWithValue(code);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<string?> NomWilayaAsync(string code, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT nom FROM wilaya WHERE code = $1");
        cmd.Parameters.AddWithValue(code);
        return await cmd.ExecuteScalarAsync(ct) as string;
    }
}
