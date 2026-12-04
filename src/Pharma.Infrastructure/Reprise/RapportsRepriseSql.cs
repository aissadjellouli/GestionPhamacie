using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Reprise;

namespace Pharma.Infrastructure.Reprise;

/// <summary>
/// Rapports de reprise (database/migration/officine/190_rapport_reprise.sql) : relevé de la lecture (schéma import) et rapport scellé
/// (rapport_reprise, journal chaîné en ajout seul).
/// </summary>
public sealed class RapportsRepriseSql(NpgsqlDataSource db) : IRapportsReprise
{
    private static readonly string OrdreCibles = "ARRAY[" + string.Join(", ", RapportsReprise.Codes.Select(c => $"'{c}'")) + "]";

    public async Task EnregistrerFichiersAsync(long session, IReadOnlyList<FichierRapport> fichiers, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("DELETE FROM import.session_fichier WHERE session_id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(session);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        foreach (var f in fichiers)
        {
            await using var cmd = new NpgsqlCommand(
                "INSERT INTO import.session_fichier (session_id, cible, table_source, nom_fichier, octets, sha256) VALUES ($1, $2, $3, $4, $5, $6)", cx, tx);
            cmd.Parameters.AddWithValue(session);
            cmd.Parameters.AddWithValue(f.Categorie);
            cmd.Parameters.AddWithValue(f.TableSource);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.NomFichier ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = f.Octets is { } o ? o : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Sha256 ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task<DonneesRapportReprise?> DonneesAsync(long session, CancellationToken ct = default)
    {
        SessionReprise s;
        await using (var cmd = db.CreateCommand("SELECT id, logiciel_source, debut, statut, lance_par, charge_le, charge_par FROM import.session WHERE id = $1"))
        {
            cmd.Parameters.AddWithValue(session);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            s = new SessionReprise(r.GetInt64(0), r.GetString(1), r.GetDateTime(2), r.GetString(3), T(r, 4),
                r.IsDBNull(5) ? null : r.GetDateTime(5), T(r, 6));
        }
        var charge = s.Statut == "charge";

        var fichiers = new List<FichierRapport>();
        await using (var cmd = db.CreateCommand($"SELECT cible, table_source, nom_fichier, octets, sha256 FROM import.session_fichier WHERE session_id = $1 ORDER BY array_position({OrdreCibles}, cible), id"))
        {
            cmd.Parameters.AddWithValue(session);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) fichiers.Add(new FichierRapport(r.GetString(0), r.GetString(1), T(r, 2), r.IsDBNull(3) ? null : r.GetInt64(3), T(r, 4)));
        }

        var lectures = new List<LectureReprise>();
        await using (var cmd = db.CreateCommand($"SELECT cible, lues, importees, rejetees FROM import.session_lecture WHERE session_id = $1 ORDER BY array_position({OrdreCibles}, cible)"))
        {
            cmd.Parameters.AddWithValue(session);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) lectures.Add(new LectureReprise(r.GetString(0), r.GetInt32(1), r.GetInt32(2), r.GetInt32(3)));
        }

        var retenues = await Comptes("""
            SELECT 'produits', count(*)::int FROM import.produit_src WHERE session_id = $1
            UNION ALL SELECT 'stock', count(*)::int FROM import.stock_src WHERE session_id = $1
            UNION ALL SELECT 'fournisseurs', count(*)::int FROM import.fournisseur_src WHERE session_id = $1
            UNION ALL SELECT 'clients', count(*)::int FROM import.client_src WHERE session_id = $1
            UNION ALL SELECT 'historique_chifa', count(*)::int FROM import.historique_chifa_src WHERE session_id = $1
            UNION ALL SELECT 'historique_mdn', count(*)::int FROM import.historique_mdn_src WHERE session_id = $1
            """, session, ct);

        // Ce que le chargement a fait (reprise chargée seulement ; une reprise abandonnée n'a rien chargé)
        var chargement = new Dictionary<string, ChargementCategorie>();
        int lotsAVerifier = 0, doublonsAValider = 0, produitsAVerifier = 0;
        if (charge)
        {
            var produits = await Deux("""
                SELECT count(*) FILTER (WHERE methode = 'nouveau')::int, count(*) FILTER (WHERE methode <> 'nouveau')::int
                FROM import.correspondance_produit WHERE session_id = $1
                """, session, ct);
            chargement["produits"] = new ChargementCategorie(produits.A, produits.B);

            // Lots créés ; les lignes de stock chargeables au-delà du nombre de lots ont été regroupées dans un lot déjà formé
            var lots = await Deux("""
                SELECT count(*)::int, count(*) FILTER (WHERE l.date_a_verifier)::int
                FROM lot l JOIN reception r ON r.id = l.reception_id WHERE r.numero_bl = 'REPRISE-' || $1::text
                """, session, ct);
            var chargeables = await Un("""
                SELECT count(*)::int FROM import.stock_src st
                JOIN import.produit_src ps ON ps.session_id = st.session_id AND ps.ref_source = st.ref_produit
                JOIN import.correspondance_produit c ON c.session_id = st.session_id AND c.ref_source = st.ref_produit
                WHERE st.session_id = $1 AND import.nombre(st.quantite) > 0
                """, session, ct);
            chargement["stock"] = new ChargementCategorie(lots.A, Math.Max(0, chargeables - lots.A));
            lotsAVerifier = lots.B;

            var fournisseurs = await Un("SELECT count(*)::int FROM import.fournisseur_src WHERE session_id = $1 AND fournisseur_id IS NOT NULL", session, ct);
            chargement["fournisseurs"] = new ChargementCategorie(fournisseurs, 0);

            // Clients : patients créés ; les doublons de n° d'assuré ne sont pas créés (fusionnés, décision du titulaire ensuite)
            var clients = await Un("SELECT count(*)::int FROM import.client_src WHERE session_id = $1 AND patient_id IS NOT NULL", session, ct);
            var doublons = await Deux("SELECT count(*)::int, count(*) FILTER (WHERE statut = 'a_valider')::int FROM import.doublon_patient WHERE session_id = $1", session, ct);
            chargement["clients"] = new ChargementCategorie(clients, doublons.A);
            doublonsAValider = doublons.B;

            var historique = await Deux("""
                SELECT count(*) FILTER (WHERE organisme <> 'MDN')::int, count(*) FILTER (WHERE organisme = 'MDN')::int
                FROM historique_chifa WHERE session_id = $1
                """, session, ct);
            chargement["historique_chifa"] = new ChargementCategorie(historique.A, 0);
            chargement["historique_mdn"] = new ChargementCategorie(historique.B, 0);

            produitsAVerifier = await Un("""
                SELECT count(*)::int FROM import.correspondance_produit c JOIN produit p ON p.id = c.produit_id
                WHERE c.session_id = $1 AND c.methode = 'nouveau' AND p.a_verifier
                """, session, ct);
        }

        var rejets = new List<RejetRapport>();
        await using (var cmd = db.CreateCommand($"""
            SELECT cible, ligne, raison FROM import.ligne_rejetee WHERE session_id = $1
            ORDER BY array_position({OrdreCibles}, cible), ligne NULLS LAST, id LIMIT {RapportsReprise.RejetsCsvMax}
            """))
        {
            cmd.Parameters.AddWithValue(session);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) rejets.Add(new RejetRapport(r.GetString(0), r.IsDBNull(1) ? null : r.GetInt32(1), r.GetString(2)));
        }

        var verification = new List<LigneVerification>();
        await using (var cmd = db.CreateCommand("SELECT indicateur, ancien, nouveau, ecart FROM import.controle_apres_chargement($1)"))
        {
            cmd.Parameters.AddWithValue(session);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) verification.Add(new LigneVerification(r.GetString(0), r.GetDecimal(1), r.GetDecimal(2), r.GetDecimal(3)));
        }

        var avertissements = await Comptes("SELECT entite, count(*)::int FROM import.anomalie WHERE session_id = $1 AND gravite = 'avertissement' GROUP BY entite", session, ct);

        return new DonneesRapportReprise(s, fichiers, lectures, retenues, chargement, rejets, lectures.Sum(l => l.Rejetees), verification, avertissements,
            lotsAVerifier, doublonsAValider, produitsAVerifier);
    }

    public async Task<long> InscrireAsync(NouveauRapportReprise r, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO rapport_reprise (session_id, issue, logiciel, lance_par, debut, termine_le, termine_par, lues, importees, rejetees, fusionnees,
                                         avertissements, contenu, rejets_total, rejets_csv)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15)
            ON CONFLICT (session_id) DO NOTHING
            RETURNING id
            """);
        cmd.Parameters.AddWithValue(r.SessionId);
        cmd.Parameters.AddWithValue(r.Issue);
        cmd.Parameters.AddWithValue(r.Logiciel);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)r.LancePar ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = Utc(r.Debut), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        cmd.Parameters.Add(new NpgsqlParameter { Value = Utc(r.TermineLe), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)r.TerminePar ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.AddWithValue(r.Lues);
        cmd.Parameters.AddWithValue(r.Importees);
        cmd.Parameters.AddWithValue(r.Rejetees);
        cmd.Parameters.AddWithValue(r.Fusionnees);
        cmd.Parameters.AddWithValue(r.Avertissements);
        cmd.Parameters.AddWithValue(RapportsReprise.VersJson(r.Contenu));
        cmd.Parameters.AddWithValue(r.RejetsTotal);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)r.RejetsCsv ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        if (await cmd.ExecuteScalarAsync(ct) is long id) return id;
        // Un rapport existe déjà pour cette reprise (appel simultané) : il est gardé, rien n'est ajouté
        return await IdDeLaSessionAsync(r.SessionId, ct) ?? throw new InvalidOperationException("Rapport de reprise non inscrit.");
    }

    public async Task<Page<ResumeRapportReprise>> ListerAsync(string? recherche, DemandePage page, CancellationToken ct = default)
    {
        const string filtre = "WHERE ($1::text IS NULL OR logiciel ILIKE '%' || $1 || '%' OR COALESCE(lance_par, '') ILIKE '%' || $1 || '%')";
        int total;
        await using (var cmd = db.CreateCommand($"SELECT count(*)::int FROM rapport_reprise {filtre}"))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)recherche ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            total = (int)(await cmd.ExecuteScalarAsync(ct))!;
        }
        var lignes = new List<ResumeRapportReprise>();
        await using (var cmd = db.CreateCommand($"""
            SELECT id, session_id, issue, logiciel, lance_par, debut, termine_le, lues, importees, rejetees, fusionnees, avertissements
            FROM rapport_reprise {filtre} ORDER BY termine_le DESC, id DESC LIMIT $2 OFFSET $3
            """))
        {
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)recherche ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.AddWithValue(page.Taille);
            cmd.Parameters.AddWithValue(page.Decalage);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                lignes.Add(new ResumeRapportReprise(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), T(r, 4), r.GetDateTime(5), r.GetDateTime(6),
                    r.GetInt32(7), r.GetInt32(8), r.GetInt32(9), r.GetInt32(10), r.GetInt32(11)));
        }
        return new Page<ResumeRapportReprise>(lignes, total, page.Page, page.Taille);
    }

    public async Task<RapportReprise?> LireAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id, session_id, issue, logiciel, lance_par, debut, termine_le, termine_par, cree_le, lues, importees, rejetees, fusionnees,
                   avertissements, rejets_total, rejets_csv IS NOT NULL, contenu
            FROM rapport_reprise WHERE id = $1
            """);
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new RapportReprise(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), T(r, 4), r.GetDateTime(5), r.GetDateTime(6), T(r, 7),
            r.GetDateTime(8), r.GetInt32(9), r.GetInt32(10), r.GetInt32(11), r.GetInt32(12), r.GetInt32(13), r.GetInt32(14), r.GetBoolean(15),
            RapportsReprise.LireJson(r.GetString(16)));
    }

    public async Task<long?> IdDeLaSessionAsync(long session, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT id FROM rapport_reprise WHERE session_id = $1");
        cmd.Parameters.AddWithValue(session);
        return await cmd.ExecuteScalarAsync(ct) as long?;
    }

    public async Task<string?> RejetsCsvAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT rejets_csv FROM rapport_reprise WHERE id = $1");
        cmd.Parameters.AddWithValue(id);
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    private static DateTime Utc(DateTime d) => d.Kind == DateTimeKind.Utc ? d : DateTime.SpecifyKind(d, DateTimeKind.Utc);

    private async Task<IReadOnlyDictionary<string, int>> Comptes(string sql, long session, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue(session);
        var d = new Dictionary<string, int>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) d[r.GetString(0)] = r.GetInt32(1);
        return d;
    }

    private async Task<int> Un(string sql, long session, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue(session);
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private async Task<(int A, int B)> Deux(string sql, long session, CancellationToken ct)
    {
        await using var cmd = db.CreateCommand(sql);
        cmd.Parameters.AddWithValue(session);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetInt32(0), r.GetInt32(1));
    }

    private static string? T(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);
}
