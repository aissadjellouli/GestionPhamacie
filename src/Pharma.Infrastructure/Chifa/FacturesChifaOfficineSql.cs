using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Chifa;
using Pharma.Application.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Infrastructure.Chifa;

/// <summary>
/// Factures signées de CHIFA-Officine lues dans une copie de STOCK.mdb (database/migration/officine/206_chifa_officine_factures_signees_lues.sql) :
/// enregistrement d'une lecture (copie binaire dans des tables temporaires, puis fusion), « CHIFA non traitées », exclusion du traitement.
/// </summary>
public sealed class FacturesChifaOfficineSql(NpgsqlDataSource db) : IFacturesChifaOfficine
{
    public async Task<LectureChifaOfficine> EnregistrerAsync(CopieStockLue copie, long utilisateurId, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        async Task<int> Executer(string sql, params object[] valeurs)
        {
            await using var c = new NpgsqlCommand(sql, cx, tx);
            foreach (var v in valeurs) c.Parameters.AddWithValue(v);
            return await c.ExecuteNonQueryAsync(ct);
        }
        async Task<long> Scalaire(string sql, params object[] valeurs)
        {
            await using var c = new NpgsqlCommand(sql, cx, tx);
            foreach (var v in valeurs) c.Parameters.AddWithValue(v);
            return Convert.ToInt64(await c.ExecuteScalarAsync(ct));
        }

        // Une lecture à la fois (deux clics simultanés : la seconde attend la première, puis ne change plus rien)
        await Executer("SELECT pg_advisory_xact_lock(hashtext('chifa_officine_lecture'))");
        var lectureId = await Scalaire("""
            INSERT INTO chifa_officine_lecture (lu_par, fichier, octets, copie_du, sha256) VALUES ($1, $2, $3, $4, $5) RETURNING id
            """, utilisateurId, copie.Fichier, copie.Octets, DateTime.SpecifyKind(copie.CopieDuUtc, DateTimeKind.Utc), copie.Sha256);

        await Executer("""
            CREATE TEMP TABLE t_cof (num_facture text PRIMARY KEY, date_facture date NOT NULL, date_soins date, num_bordereau text, bordereau_etat text,
                caisse text, montant_ordonnance numeric(12,2), part_assure numeric(12,2), part_organisme numeric(12,2), majoration_type text,
                majoration_montant numeric(12,2), fae numeric(12,2), total_organisme numeric(12,2), empreinte text NOT NULL) ON COMMIT DROP;
            CREATE TEMP TABLE t_col (num_facture text, rang int, code_cnas text, prix numeric(12,2), quantite int, duree_jours int,
                montant numeric(12,2), part_assure numeric(12,2), part_organisme numeric(12,2)) ON COMMIT DROP
            """);
        var lignes = 0;
        // N° présent plusieurs fois (le lecteur n'en garde déjà qu'un) : une seule occurrence enregistrée, les autres comptées dans les ignorées
        var distinctes = copie.Factures.DistinctBy(f => f.Numero).ToList();
        var ignorees = copie.Ignorees + (copie.Factures.Count - distinctes.Count);
        await using (var import = await cx.BeginBinaryImportAsync("""
            COPY t_cof (num_facture, date_facture, date_soins, num_bordereau, bordereau_etat, caisse, montant_ordonnance, part_assure, part_organisme,
                        majoration_type, majoration_montant, fae, total_organisme, empreinte) FROM STDIN (FORMAT BINARY)
            """, ct))
        {
            foreach (var f in distinctes)
            {
                await import.StartRowAsync(ct);
                await import.WriteAsync(f.Numero, NpgsqlDbType.Text, ct);
                await import.WriteAsync(f.DateFacture, NpgsqlDbType.Date, ct);
                await Ecrire(import, f.DateSoins, NpgsqlDbType.Date, ct);
                await Ecrire(import, f.NumBordereau, NpgsqlDbType.Text, ct);
                await Ecrire(import, f.EtatBordereau, NpgsqlDbType.Text, ct);
                await Ecrire(import, f.Caisse, NpgsqlDbType.Text, ct);
                await import.WriteAsync(f.MontantOrdonnance, NpgsqlDbType.Numeric, ct);
                await import.WriteAsync(f.PartAssure, NpgsqlDbType.Numeric, ct);
                await import.WriteAsync(f.PartOrganisme, NpgsqlDbType.Numeric, ct);
                await Ecrire(import, f.MajorationType, NpgsqlDbType.Text, ct);
                await import.WriteAsync(f.MajorationMontant, NpgsqlDbType.Numeric, ct);
                await import.WriteAsync(f.Fae, NpgsqlDbType.Numeric, ct);
                await import.WriteAsync(f.TotalOrganisme, NpgsqlDbType.Numeric, ct);
                await import.WriteAsync(f.Empreinte(), NpgsqlDbType.Text, ct);
            }
            await import.CompleteAsync(ct);
        }
        await using (var import = await cx.BeginBinaryImportAsync("""
            COPY t_col (num_facture, rang, code_cnas, prix, quantite, duree_jours, montant, part_assure, part_organisme) FROM STDIN (FORMAT BINARY)
            """, ct))
        {
            foreach (var f in distinctes)
                for (var i = 0; i < f.Lignes.Count; i++)
                {
                    var l = f.Lignes[i];
                    await import.StartRowAsync(ct);
                    await import.WriteAsync(f.Numero, NpgsqlDbType.Text, ct);
                    await import.WriteAsync(i + 1, NpgsqlDbType.Integer, ct);
                    await import.WriteAsync(l.CodeCnas, NpgsqlDbType.Text, ct);
                    await import.WriteAsync(l.Prix, NpgsqlDbType.Numeric, ct);
                    await import.WriteAsync(l.Quantite, NpgsqlDbType.Integer, ct);
                    await Ecrire(import, l.DureeJours, NpgsqlDbType.Integer, ct);
                    await import.WriteAsync(l.Montant, NpgsqlDbType.Numeric, ct);
                    await import.WriteAsync(l.PartAssure, NpgsqlDbType.Numeric, ct);
                    await import.WriteAsync(l.PartOrganisme, NpgsqlDbType.Numeric, ct);
                    lignes++;
                }
            await import.CompleteAsync(ct);
        }

        // Nouvelles, puis changées (lignes réécrites), puis identiques (seulement « vues » par cette lecture) ; l'exclusion n'est jamais touchée
        await Executer("""
            CREATE TEMP TABLE t_nouv ON COMMIT DROP AS
                SELECT t.num_facture FROM t_cof t WHERE NOT EXISTS (SELECT 1 FROM chifa_officine_facture f WHERE f.num_facture = t.num_facture);
            CREATE TEMP TABLE t_modif ON COMMIT DROP AS
                SELECT t.num_facture FROM t_cof t JOIN chifa_officine_facture f ON f.num_facture = t.num_facture WHERE f.empreinte <> t.empreinte
            """);
        var nouvelles = (int)await Scalaire("SELECT count(*) FROM t_nouv");
        var modifiees = (int)await Scalaire("SELECT count(*) FROM t_modif");
        await Executer("DELETE FROM chifa_officine_ligne l USING t_modif m WHERE l.num_facture = m.num_facture");
        await Executer("""
            UPDATE chifa_officine_facture f
            SET date_facture = t.date_facture, date_soins = t.date_soins, num_bordereau = t.num_bordereau, bordereau_etat = t.bordereau_etat,
                caisse = t.caisse, montant_ordonnance = t.montant_ordonnance, part_assure = t.part_assure, part_organisme = t.part_organisme,
                majoration_type = t.majoration_type, majoration_montant = t.majoration_montant, fae = t.fae, total_organisme = t.total_organisme,
                empreinte = t.empreinte, derniere_lecture_id = $1, modifiee_lecture_id = $1
            FROM t_cof t JOIN t_modif m ON m.num_facture = t.num_facture
            WHERE f.num_facture = t.num_facture
            """, lectureId);
        await Executer("""
            INSERT INTO chifa_officine_facture (num_facture, date_facture, date_soins, num_bordereau, bordereau_etat, caisse, montant_ordonnance,
                part_assure, part_organisme, majoration_type, majoration_montant, fae, total_organisme, empreinte, premiere_lecture_id, derniere_lecture_id)
            SELECT t.num_facture, t.date_facture, t.date_soins, t.num_bordereau, t.bordereau_etat, t.caisse, t.montant_ordonnance, t.part_assure,
                   t.part_organisme, t.majoration_type, t.majoration_montant, t.fae, t.total_organisme, t.empreinte, $1, $1
            FROM t_cof t JOIN t_nouv n ON n.num_facture = t.num_facture
            """, lectureId);
        await Executer("""
            INSERT INTO chifa_officine_ligne (num_facture, rang, code_cnas, prix, quantite, duree_jours, montant, part_assure, part_organisme)
            SELECT l.num_facture, l.rang, l.code_cnas, l.prix, l.quantite, l.duree_jours, l.montant, l.part_assure, l.part_organisme
            FROM t_col l
            WHERE l.num_facture IN (SELECT num_facture FROM t_nouv UNION ALL SELECT num_facture FROM t_modif)
            """);
        await Executer("""
            UPDATE chifa_officine_facture f SET derniere_lecture_id = $1
            FROM t_cof t WHERE f.num_facture = t.num_facture AND f.derniere_lecture_id <> $1
            """, lectureId);
        await Executer("""
            UPDATE chifa_officine_lecture SET factures = (SELECT count(*) FROM t_cof), lignes = $2, nouvelles = $3, modifiees = $4, ignorees = $5
            WHERE id = $1
            """, lectureId, lignes, nouvelles, modifiees, ignorees);
        await tx.CommitAsync(ct);
        return (await LireLectureAsync(lectureId, ct))!;
    }

    private static Task Ecrire<T>(NpgsqlBinaryImporter import, T? valeur, NpgsqlDbType type, CancellationToken ct) where T : struct =>
        valeur is { } v ? import.WriteAsync(v, type, ct) : import.WriteNullAsync(ct);

    private static Task Ecrire(NpgsqlBinaryImporter import, string? valeur, NpgsqlDbType type, CancellationToken ct) =>
        valeur is { } v ? import.WriteAsync(v, type, ct) : import.WriteNullAsync(ct);

    private const string ColonnesLecture = """
        SELECT l.id, l.lu_le, u.nom_complet, l.fichier, l.octets, l.copie_du, l.factures, l.lignes, l.nouvelles, l.modifiees, l.ignorees
        FROM chifa_officine_lecture l JOIN utilisateur u ON u.id = l.lu_par
        """;

    private async Task<LectureChifaOfficine?> LireLectureAsync(long id, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand($"{ColonnesLecture} WHERE l.id = $1");
        cmd.Parameters.AddWithValue(id);
        return await LireUneLecture(cmd, ct);
    }

    public async Task<LectureChifaOfficine?> DerniereLectureAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"{ColonnesLecture} ORDER BY l.id DESC LIMIT 1");
        return await LireUneLecture(cmd, ct);
    }

    private static async Task<LectureChifaOfficine?> LireUneLecture(NpgsqlCommand cmd, CancellationToken ct)
    {
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct)
            ? new LectureChifaOfficine(r.GetInt64(0), r.GetDateTime(1), r.GetString(2), r.GetString(3), r.GetInt64(4), r.GetDateTime(5), r.GetInt32(6),
                r.GetInt32(7), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10))
            : null;
    }

    private const string Colonnes = """
        f.num_facture, f.date_facture, f.date_soins, f.num_bordereau, f.bordereau_etat, f.caisse,
        (SELECT count(*)::int FROM chifa_officine_ligne l WHERE l.num_facture = f.num_facture),
        (SELECT COALESCE(sum(l.quantite), 0)::int FROM chifa_officine_ligne l WHERE l.num_facture = f.num_facture),
        f.montant_ordonnance, f.part_assure, f.part_organisme, f.majoration_type, f.majoration_montant, f.fae, f.total_organisme,
        v.id, v.numero, f.exclue_le, eu.nom_complet, f.exclusion_motif_code,
        CASE WHEN f.exclusion_motif_code IS NULL THEN NULL
             WHEN f.exclusion_motif_code = 'autre' AND f.exclusion_texte IS NOT NULL THEN 'Autre : ' || f.exclusion_texte
             ELSE COALESCE((SELECT mr.libelle FROM motif_reglable mr WHERE mr.liste = 'chifa_exclusion' AND mr.code = f.exclusion_motif_code),
                           f.exclusion_motif_code) END,
        f.derniere_lecture_id <> (SELECT max(x.id) FROM chifa_officine_lecture x), pl.lu_le
        FROM chifa_officine_facture f
        JOIN chifa_officine_lecture pl ON pl.id = f.premiere_lecture_id
        LEFT JOIN vente v ON v.chifa_facture = f.num_facture AND v.statut = 'validee'
        LEFT JOIN utilisateur eu ON eu.id = f.exclue_par
        """;

    // $1 recherche (n° de facture ou de bordereau), $2 mois « aaaa-mm », $3 état
    private const string Filtre = """
        ($1::text IS NULL OR strpos(f.num_facture, $1) > 0 OR strpos(COALESCE(f.num_bordereau, ''), $1) > 0)
        AND ($2::text IS NULL OR (f.date_facture >= to_date($2 || '-01', 'YYYY-MM-DD')
                                  AND f.date_facture < (to_date($2 || '-01', 'YYYY-MM-DD') + interval '1 month')::date))
        AND CASE $3::text WHEN 'non_traitees' THEN v.id IS NULL AND f.exclue_le IS NULL
                          WHEN 'rapprochees' THEN v.id IS NOT NULL
                          WHEN 'exclues' THEN f.exclue_le IS NOT NULL
                          ELSE true END
        """;

    public async Task<Page<FactureChifaOfficine>> ListerAsync(FiltreFacturesChifaOfficine filtre, DemandePage page, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        void Parametres(NpgsqlCommand c)
        {
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Recherche ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Mois ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            c.Parameters.Add(new NpgsqlParameter { Value = filtre.Etat, NpgsqlDbType = NpgsqlDbType.Text });
        }
        int total;
        await using (var compte = new NpgsqlCommand($"""
            SELECT count(*) FROM chifa_officine_facture f LEFT JOIN vente v ON v.chifa_facture = f.num_facture AND v.statut = 'validee' WHERE {Filtre}
            """, cx))
        {
            Parametres(compte);
            total = (int)(long)(await compte.ExecuteScalarAsync(ct))!;
        }
        // À traiter : les plus anciennes d'abord ; sinon les plus récentes d'abord
        var ordre = filtre.Etat == FiltreFacturesChifaOfficine.NonTraitees ? "f.date_facture, f.num_facture" : "f.date_facture DESC, f.num_facture DESC";
        await using var cmd = new NpgsqlCommand($"SELECT {Colonnes} WHERE {Filtre} ORDER BY {ordre} LIMIT $4 OFFSET $5", cx);
        Parametres(cmd);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        var liste = new List<FactureChifaOfficine>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(Lire(r));
        return new Page<FactureChifaOfficine>(liste, total, page.Page, page.Taille);
    }

    public async Task<SyntheseChifaOfficine> SyntheseAsync(string? mois, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT count(*)::int, COALESCE(sum(f.total_organisme), 0)
            FROM chifa_officine_facture f LEFT JOIN vente v ON v.chifa_facture = f.num_facture AND v.statut = 'validee'
            WHERE {Filtre}
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)mois ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = FiltreFacturesChifaOfficine.NonTraitees, NpgsqlDbType = NpgsqlDbType.Text });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new SyntheseChifaOfficine(r.GetInt32(0), r.GetDecimal(1));
    }

    public async Task<FactureChifaOfficine?> LireAsync(string numero, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {Colonnes} WHERE f.num_facture = $1");
        cmd.Parameters.AddWithValue(numero);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Lire(r) : null;
    }

    public async Task<IReadOnlyList<LigneFactureChifaOfficine>> LignesAsync(string numero, CancellationToken ct = default)
    {
        // Produit : association du volet d'abord, sinon correspondance sûre (v_produit_code_cnas, script 203) ; un seul produit retenu par code.
        // La vue n'est pas filtrable par code (DISTINCT ON par produit) : calculée une seule fois pour les codes de la facture (CTE pc), et non
        // une fois par ligne (LEFT JOIN LATERAL : vue entière recalculée à chaque ligne, constaté par EXPLAIN sur la base de dev le 2026-12-01).
        await using var cmd = db.CreateCommand("""
            WITH pc AS (
                SELECT DISTINCT ON (x.code) x.code, x.produit_id FROM v_produit_code_cnas x
                WHERE x.code IN (SELECT c.code_cnas FROM chifa_officine_ligne c WHERE c.num_facture = $1)
                ORDER BY x.code, (x.source = 'association') DESC, x.produit_id)
            SELECT l.rang, l.code_cnas, NULLIF(trim(concat_ws(' ', n.nom_commercial, n.dosage, n.conditionnement)), ''), pc.produit_id, p.nom_commercial,
                   l.prix, l.quantite, l.duree_jours, l.montant, l.part_assure, l.part_organisme,
                   CASE WHEN pc.produit_id IS NULL THEN NULL ELSE
                       (SELECT COALESCE(sum(lo.quantite_disponible), 0)::int FROM lot lo
                        WHERE lo.produit_id = pc.produit_id AND NOT lo.bloque AND lo.quantite_disponible > 0 AND lo.date_peremption > current_date) END
            FROM chifa_officine_ligne l
            LEFT JOIN nomenclature_cnas n ON n.code = l.code_cnas
            LEFT JOIN pc ON pc.code = l.code_cnas
            LEFT JOIN produit p ON p.id = pc.produit_id
            WHERE l.num_facture = $1
            ORDER BY l.rang
            """);
        cmd.Parameters.AddWithValue(numero);
        var liste = new List<LigneFactureChifaOfficine>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new LigneFactureChifaOfficine(r.GetInt32(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetInt64(3),
                r.IsDBNull(4) ? null : r.GetString(4), r.GetDecimal(5), r.GetInt32(6), r.IsDBNull(7) ? null : r.GetInt32(7), r.GetDecimal(8),
                r.GetDecimal(9), r.GetDecimal(10), r.IsDBNull(11) ? null : r.GetInt32(11)));
        return liste;
    }

    public async Task<bool> ExclureAsync(string numero, string motifCode, string? texte, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            UPDATE chifa_officine_facture f SET exclue_le = now(), exclue_par = $2, exclusion_motif_code = $3, exclusion_texte = $4
            WHERE f.num_facture = $1 AND f.exclue_le IS NULL
              AND NOT EXISTS (SELECT 1 FROM vente v WHERE v.chifa_facture = f.num_facture AND v.statut = 'validee')
            """);
        cmd.Parameters.AddWithValue(numero);
        cmd.Parameters.AddWithValue(utilisateurId);
        cmd.Parameters.AddWithValue(motifCode);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)texte ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task<bool> RetablirAsync(string numero, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            UPDATE chifa_officine_facture SET exclue_le = NULL, exclue_par = NULL, exclusion_motif_code = NULL, exclusion_texte = NULL
            WHERE num_facture = $1 AND exclue_le IS NOT NULL
            """);
        cmd.Parameters.AddWithValue(numero);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    private static FactureChifaOfficine Lire(NpgsqlDataReader r) => new(
        r.GetString(0), DateOnly.FromDateTime(r.GetDateTime(1)), r.IsDBNull(2) ? null : DateOnly.FromDateTime(r.GetDateTime(2)),
        r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5),
        r.GetInt32(6), r.GetInt32(7), r.GetDecimal(8), r.GetDecimal(9), r.GetDecimal(10), r.IsDBNull(11) ? null : r.GetString(11), r.GetDecimal(12),
        r.GetDecimal(13), r.GetDecimal(14), r.IsDBNull(15) ? null : r.GetInt64(15), r.IsDBNull(16) ? null : r.GetString(16),
        r.IsDBNull(17) ? null : r.GetDateTime(17), r.IsDBNull(18) ? null : r.GetString(18), r.IsDBNull(19) ? null : r.GetString(19),
        r.IsDBNull(20) ? null : r.GetString(20), !r.IsDBNull(21) && r.GetBoolean(21), r.GetDateTime(22));
}

/// <summary>
/// Produits du contrôle avant signature (lot B) : catalogue, code CNAS (v_produit_code_cnas, association du volet d'abord) et sa présence dans
/// la dernière liste CNAS, stock vendable (lots ni bloqués, ni périmés au jour donné, même règle que Lot.EstVendable).
/// </summary>
public sealed class ProduitsControleChifaSql(NpgsqlDataSource db) : IProduitsControleChifa
{
    public async Task<IReadOnlyList<ProduitControleChifa>> LireAsync(IReadOnlyCollection<long> produitIds, DateOnly aujourdhui, CancellationToken ct = default)
    {
        if (produitIds.Count == 0) return [];
        await using var cmd = db.CreateCommand("""
            SELECT p.id, p.nom_commercial, p.remboursable, p.tarif_reference, pc.code, COALESCE(n.present_liste, false),
                   NULLIF(trim(concat_ws(' ', n.nom_commercial, n.dosage, n.conditionnement)), ''),
                   (SELECT COALESCE(sum(lo.quantite_disponible), 0)::int FROM lot lo
                    WHERE lo.produit_id = p.id AND NOT lo.bloque AND lo.quantite_disponible > 0 AND lo.date_peremption > $2),
                   p.classe, p.liste_psychotrope, p.contenance, d.duree_jours, d.par_prise, d.unite, d.prises_par_jour,
                   COALESCE((SELECT c.medicament FROM categorie_produit c WHERE c.code = p.categorie), true)
            FROM produit p
            LEFT JOIN v_produit_code_cnas pc ON pc.produit_id = p.id
            LEFT JOIN nomenclature_cnas n ON n.code = pc.code
            LEFT JOIN traitement_defaut_produit d ON d.produit_id = p.id
            WHERE p.id = ANY ($1)
            """);
        cmd.Parameters.AddWithValue(produitIds.ToArray());
        cmd.Parameters.AddWithValue(aujourdhui);
        var liste = new List<ProduitControleChifa>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new ProduitControleChifa(r.GetInt64(0), r.GetString(1), r.GetBoolean(2), r.IsDBNull(3) ? null : r.GetDecimal(3),
                r.IsDBNull(4) ? null : r.GetString(4), r.GetBoolean(5), r.IsDBNull(6) ? null : r.GetString(6), r.GetInt32(7),
                // SHP par boîte (même règle que Produit.ShpParBoite) : hors tarif de référence (décision du titulaire du 2026-12-01)
                Pharma.Domain.Achats.RegleShp.ParBoite(r.GetString(8), r.IsDBNull(9) ? null : r.GetString(9)),
                r.GetString(8) is "psychotrope" or "stupefiant",
                // Lot 2 du connecteur Chifa (script 261) : contenance et réglage du produit (durée et posologie proposées)
                r.IsDBNull(10) ? null : r.GetInt32(10), r.IsDBNull(11) ? null : r.GetInt32(11),
                r.IsDBNull(12) ? null : new PosologieChifa(r.GetDecimal(12), r.GetString(13), r.GetInt32(14)),
                // Durée et posologie de toute vente avec ordonnance (2026-12-16) : médicaments seulement (même règle que PreparationVenteSql)
                r.GetBoolean(15)));
        return liste;
    }
}
