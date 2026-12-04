using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Caisse;
using Pharma.Application.Chifa;
using Pharma.Application.Commun;

namespace Pharma.Infrastructure.Chifa;

/// <summary>
/// Nomenclature CNAS (database/migration/officine/203_chifa_majoration_fae_nomenclature_cnas.sql et 204) : liste, indicateurs de majoration
/// validés par le titulaire, et indicateurs des produits d'une vente (code du volet, sinon v_produit_code_cnas).
/// </summary>
public sealed class NomenclatureCnasSql(NpgsqlDataSource db) : INomenclatureCnas, IIndicateursMajorationChifa
{
    // Nomenclature nationale du n° d'enregistrement rapproché (dernière version importée) : pays et laboratoire
    private const string Source = """
        FROM nomenclature_cnas n
        LEFT JOIN LATERAL (SELECT np.pays, np.laboratoire FROM nomenclature_produit np WHERE np.num_enregistrement = n.num_enregistrement
                           ORDER BY np.version_id DESC LIMIT 1) pn ON true
        """;

    /// <summary>
    /// Lien incertain (décision du titulaire du 2026-12-01) : fabriqué en Algérie d'après la nomenclature, absent des factures étudiées,
    /// rapproché seulement par DCI et marque ou par la marque : calculé, sans donnée en base.
    /// </summary>
    private const string Incertain = """
        (n.statut_deduit IS NULL AND n.niveau_correspondance IN ('dci_marque', 'marque')
         AND upper(btrim(COALESCE(pn.pays, ''))) IN ('ALGERIE', 'ALGÉRIE'))
        """;

    private static readonly string Colonnes = $"""
        n.code, n.nom_commercial, n.dosage, n.conditionnement, n.forme_longue, n.nom_dci, n.num_enregistrement, n.niveau_correspondance,
        pn.pays, pr.id, pr.nom_commercial, n.statut_deduit, n.majorable_20, n.exclu_majoration_10, n.a_valider, u.nom_complet, n.valide_le,
        pn.laboratoire, {Incertain},
        CASE WHEN {Incertain} THEN (SELECT string_agg(x.nom_commercial, ' ; ' ORDER BY x.nom_commercial)
                                   FROM (SELECT p.nom_commercial FROM produit p WHERE p.actif AND p.num_enregistrement = n.num_enregistrement
                                         ORDER BY p.nom_commercial LIMIT 3) x) END
        {Source}
        -- Produit reconnu par ce code, comme au scan d'un volet : association manuelle d'abord, sinon correspondance sûre
        LEFT JOIN LATERAL (SELECT p.id, p.nom_commercial
                           FROM (SELECT a.produit_id, 0 AS rang FROM chifa_code_produit a WHERE a.code = n.code
                                 UNION ALL SELECT v.produit_id, 1 FROM v_cnas_produit v WHERE v.code = n.code) x
                           JOIN produit p ON p.id = x.produit_id AND p.actif ORDER BY x.rang, p.id LIMIT 1) pr ON true
        LEFT JOIN utilisateur u ON u.id = n.valide_par
        """;

    private static readonly string Filtre = $"""
        ($1::text IS NULL OR n.code LIKE $1 || '%' OR n.nom_commercial ILIKE '%' || $1 || '%' OR COALESCE(n.nom_dci, '') ILIKE '%' || $1 || '%'
         OR COALESCE(n.num_enregistrement, '') ILIKE '%' || $1 || '%')
        AND ($3::text IS NULL OR COALESCE(pn.laboratoire, '') ILIKE '%' || $3 || '%')
        AND ($2::text = 'tous' OR ($2 = 'a_valider' AND n.a_valider) OR ($2 = 'majorables' AND n.majorable_20)
             OR ($2 = 'exclus' AND n.exclu_majoration_10) OR ($2 = 'lien_incertain' AND {Incertain}))
        """;

    private static void Parametres(NpgsqlCommand c, FiltreNomenclatureCnas filtre)
    {
        c.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Recherche ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        c.Parameters.Add(new NpgsqlParameter { Value = filtre.Etat, NpgsqlDbType = NpgsqlDbType.Text });
        c.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Laboratoire ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
    }

    public async Task<Page<CodeCnas>> ListerAsync(FiltreNomenclatureCnas filtre, DemandePage page, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        int total;
        await using (var compte = new NpgsqlCommand($"SELECT count(*) {Source} WHERE {Filtre}", cx))
        {
            Parametres(compte, filtre);
            total = (int)(long)(await compte.ExecuteScalarAsync(ct))!;
        }
        // Page choisie d'abord (tri, limite), colonnes coûteuses (produit reconnu, candidats) calculées pour ses seules lignes
        await using var cmd = new NpgsqlCommand($"""
            WITH page AS (SELECT n.code {Source} WHERE {Filtre} ORDER BY n.nom_commercial, n.code LIMIT $4 OFFSET $5)
            SELECT {Colonnes} WHERE n.code IN (SELECT code FROM page) ORDER BY n.nom_commercial, n.code
            """, cx);
        Parametres(cmd, filtre);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        var liste = new List<CodeCnas>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(Lire(r));
        return new Page<CodeCnas>(liste, total, page.Page, page.Taille);
    }

    public async Task<CodeCnas?> LireAsync(string code, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {Colonnes} WHERE n.code = $1");
        cmd.Parameters.AddWithValue(code);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Lire(r) : null;
    }

    public async Task<SyntheseNomenclatureCnas> SyntheseAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT (SELECT count(*) FROM nomenclature_cnas)::int, (SELECT count(*) FROM nomenclature_cnas WHERE a_valider)::int,
                   (SELECT count(*) FROM nomenclature_cnas WHERE majorable_20)::int,
                   (SELECT count(*) FROM produit p WHERE p.actif AND p.remboursable
                      AND NOT EXISTS (SELECT 1 FROM v_produit_code_cnas c WHERE c.produit_id = p.id))::int,
                   (SELECT count(*) {Source} WHERE {Incertain})::int
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new SyntheseNomenclatureCnas(r.GetInt32(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3), r.GetInt32(4));
    }

    public async Task<bool> ModifierAsync(string code, bool majorable20, bool exclu10, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            UPDATE nomenclature_cnas SET majorable_20 = $2, exclu_majoration_10 = $3, a_valider = false, valide_par = $4, valide_le = now(),
                                         modifie_le = now()
            WHERE code = $1
            """);
        cmd.Parameters.AddWithValue(code);
        cmd.Parameters.AddWithValue(majorable20);
        cmd.Parameters.AddWithValue(exclu10);
        cmd.Parameters.AddWithValue(utilisateurId);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<LotCodesCnas> LotAsync(FiltreNomenclatureCnas filtre, IReadOnlyCollection<string>? codes, bool majorable20, bool appliquer,
        long utilisateurId, CancellationToken ct = default)
    {
        // Codes du filtre (et de la page si donnée), jamais un lien incertain ; appliqué en une instruction (une transaction)
        var choix = $"SELECT n.code {Source} WHERE {Filtre} AND ($4::text[] IS NULL OR n.code = ANY($4)) AND NOT {Incertain}";
        await using var cmd = db.CreateCommand(appliquer
            ? $"""
              UPDATE nomenclature_cnas c SET majorable_20 = $5, a_valider = false, valide_par = $6, valide_le = now(), modifie_le = now()
              WHERE c.code IN ({choix}) RETURNING c.code
              """
            : choix);
        Parametres(cmd, filtre);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)codes?.ToArray() ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
        if (appliquer)
        {
            cmd.Parameters.AddWithValue(majorable20);
            cmd.Parameters.AddWithValue(utilisateurId);
        }
        var liste = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(r.GetString(0));
        liste.Sort(StringComparer.Ordinal);
        return new LotCodesCnas(liste.Count, liste);
    }

    public async Task<IReadOnlyDictionary<long, IndicateursMajorationChifa>> ProduitsAsync(IReadOnlyCollection<long> produitIds,
        IReadOnlyDictionary<long, string> codesVolet, CancellationToken ct = default)
    {
        var ids = produitIds.Distinct().ToArray();
        await using var cmd = db.CreateCommand("""
            SELECT d.produit_id,
                   CASE WHEN nv.code IS NOT NULL THEN nv.majorable_20 ELSE COALESCE(np.majorable_20, false) END,
                   CASE WHEN nv.code IS NOT NULL THEN nv.exclu_majoration_10 ELSE COALESCE(np.exclu_majoration_10, false) END
            FROM unnest($1::bigint[], $2::text[]) AS d(produit_id, code_volet)
            -- Ligne d'un volet : le code produit du QR est le n° CNAS
            LEFT JOIN nomenclature_cnas nv ON nv.code = d.code_volet
            LEFT JOIN v_produit_code_cnas pc ON pc.produit_id = d.produit_id
            LEFT JOIN nomenclature_cnas np ON np.code = pc.code
            WHERE nv.code IS NOT NULL OR np.code IS NOT NULL
            """);
        cmd.Parameters.AddWithValue(ids);
        cmd.Parameters.Add(new NpgsqlParameter
        {
            Value = ids.Select(i => codesVolet.TryGetValue(i, out var c) ? (object)c : DBNull.Value).ToArray(),
            NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text
        });
        var res = new Dictionary<long, IndicateursMajorationChifa>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) res[r.GetInt64(0)] = new IndicateursMajorationChifa(r.GetBoolean(1), r.GetBoolean(2));
        return res;
    }

    private static CodeCnas Lire(NpgsqlDataReader r)
    {
        string? S(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        return new CodeCnas(r.GetString(0), r.GetString(1), S(2), S(3), S(4), S(5), S(6), r.GetString(7), S(8),
            r.IsDBNull(9) ? null : r.GetInt64(9), S(10), S(11), r.GetBoolean(12), r.GetBoolean(13), r.GetBoolean(14), S(15),
            r.IsDBNull(16) ? null : r.GetDateTime(16), S(17), r.GetBoolean(18), S(19));
    }
}
