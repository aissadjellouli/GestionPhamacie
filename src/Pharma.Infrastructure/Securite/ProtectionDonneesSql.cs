using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.ProtectionDonnees;
using Pharma.Domain.Securite;

namespace Pharma.Infrastructure.Securite;

/// <summary>
/// Lecture du carnet des opérations (scripts 252 et 253) : journal des actions (motif, poste, destinataire déduit par
/// journal_destinataire_deduit) et lots transmis au central (sync_lot, présentés comme « transmission au sous-traitant », destinataire
/// « central », motif « transmission_central » ; jamais recopiés dans journal_audit).
/// </summary>
public sealed class CarnetLectureSql(NpgsqlDataSource db) : ICarnetLecture
{
    // $1 du, $2 au, $3 motif, $4 destinataire, $5 source, $6 employé
    private const string Union = """
        WITH c AS (
            SELECT 'journal'::text AS source, j.id, j.cree_le AS le, j.utilisateur_id, u.nom_complet AS employe, j.action, j.table_cible,
                   j.enregistrement_id, coalesce(j.motif_code, 'non_classe') AS motif_code, j.motif_texte, j.poste,
                   journal_destinataire_deduit(j.action, j.details) AS destinataire_code, j.details::text AS details
            FROM journal_audit j
            LEFT JOIN utilisateur u ON u.id = j.utilisateur_id
            WHERE ($5::text IS NULL OR $5 = 'journal')
              AND ($1::date IS NULL OR j.cree_le >= $1::date)
              AND ($2::date IS NULL OR j.cree_le < $2::date + 1)
              AND ($3::text IS NULL OR coalesce(j.motif_code, 'non_classe') = $3)
              AND ($6::bigint IS NULL OR j.utilisateur_id = $6)
            UNION ALL
            SELECT 'transmission'::text, l.numero, l.constitue_le, NULL::bigint, NULL::text, 'transmission_central', 'sync_lot', l.numero,
                   'transmission_central', NULL::text, NULL::text, 'central',
                   jsonb_build_object('epoque', l.epoque, 'lot', l.numero, 'lignes', l.nb_lignes, 'octets', l.octets, 'accuse_le', l.accuse_le,
                                      'familles', l.familles, 'version_contrat', l.version_contrat)::text
            FROM sync_lot l
            WHERE ($5::text IS NULL OR $5 = 'transmission') AND $6::bigint IS NULL
              AND ($1::date IS NULL OR l.constitue_le >= $1::date)
              AND ($2::date IS NULL OR l.constitue_le < $2::date + 1)
              AND ($3::text IS NULL OR $3 = 'transmission_central'))
        """;

    private const string Colonnes = """
        c.source, c.id, c.le, c.utilisateur_id, c.employe, c.action, c.table_cible, c.enregistrement_id, c.motif_code, coalesce(m.libelle, c.motif_code),
        c.motif_texte, c.poste, c.destinataire_code, coalesce(d.libelle, c.destinataire_code), c.details
        """;

    private const string Jointures = """
        FROM c
        LEFT JOIN journal_motif m ON m.code = c.motif_code
        LEFT JOIN journal_destinataire d ON d.code = c.destinataire_code
        WHERE ($4::text IS NULL OR c.destinataire_code = $4)
        """;

    private static void Filtres(NpgsqlCommand cmd, FiltreCarnet f)
    {
        cmd.Parameters.Add(new NpgsqlParameter { Value = f.Du is { } du ? du : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = f.Au is { } au ? au : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Motif ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Destinataire ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Source ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = f.EmployeId is { } e ? e : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
    }

    private static LigneCarnet Lire(NpgsqlDataReader r)
    {
        string? T(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        return new LigneCarnet(r.GetString(0), r.GetInt64(1), r.GetDateTime(2), r.IsDBNull(3) ? null : r.GetInt64(3), T(4), r.GetString(5), T(6),
            r.IsDBNull(7) ? null : r.GetInt64(7), r.GetString(8), r.GetString(9), T(10), T(11), r.GetString(12), r.GetString(13), T(14));
    }

    public async Task<Page<LigneCarnet>> PageAsync(FiltreCarnet filtre, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            {Union}
            SELECT {Colonnes}, {Lecture.PaginationSql.Total}
            {Jointures}
            ORDER BY c.le DESC, c.source, c.id DESC
            {Lecture.PaginationSql.Limite(7)}
            """);
        Filtres(cmd, filtre);
        Lecture.PaginationSql.Parametres(cmd, page);
        cmd.CommandTimeout = 120;
        return await Lecture.PaginationSql.LireAsync(cmd, page, 15, Lire, ct);
    }

    public async Task<int> CompterAsync(FiltreCarnet filtre, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"{Union} SELECT count(*)::int {Jointures}");
        Filtres(cmd, filtre);
        cmd.CommandTimeout = 300;
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<LigneCarnet>> ToutesAsync(FiltreCarnet filtre, int max, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            {Union}
            SELECT {Colonnes}
            {Jointures}
            ORDER BY c.le, c.source, c.id
            LIMIT $7
            """);
        Filtres(cmd, filtre);
        cmd.Parameters.AddWithValue(Math.Max(1, max));
        cmd.CommandTimeout = 300;
        var lignes = new List<LigneCarnet>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) lignes.Add(Lire(r));
        return lignes;
    }

    public async Task<ReferentielCarnet> ReferentielAsync(CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        async Task<List<ElementCarnet>> ListeAsync(string sql)
        {
            var l = new List<ElementCarnet>();
            await using var cmd = new NpgsqlCommand(sql, cnx);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) l.Add(new ElementCarnet(r.GetString(0), r.GetString(1)));
            return l;
        }
        var motifs = await ListeAsync("SELECT code, libelle FROM journal_motif ORDER BY ordre, code");
        var destinataires = await ListeAsync("SELECT code, libelle FROM journal_destinataire ORDER BY ordre, code");
        var employes = new List<EmployeCarnet>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT u.id, u.nom_complet FROM utilisateur u
            WHERE EXISTS (SELECT 1 FROM journal_audit j WHERE j.utilisateur_id = u.id)
            ORDER BY u.nom_complet, u.id
            """, cnx))
        {
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) employes.Add(new EmployeCarnet(r.GetInt64(0), r.GetString(1)));
        }
        return new ReferentielCarnet(motifs, destinataires, employes);
    }
}

/// <summary>Inventaire des violations de données (script 253) : deux tables en ajout seul ; échéance = jour de la découverte (fuseau de la base) + 5 jours.</summary>
public sealed class ViolationsDonneesSql(NpgsqlDataSource db) : IViolationsDonnees
{
    private const string Colonnes = """
        v.id, v.decouverte_le, v.survenue_le, v.origine, v.nature, v.description, v.donnees_touchees, v.personnes_touchees, v.nombre_personnes,
        v.consequences, v.mesures, v.cree_le, coalesce(u.nom_complet, ''),
        ((v.decouverte_le AT TIME ZONE current_setting('TimeZone'))::date + 5) AS echeance,
        (SELECT min(s.le) FROM violation_donnees_suivi s WHERE s.violation_id = v.id AND s.type = 'notification_anpdp'),
        (SELECT s.reference FROM violation_donnees_suivi s WHERE s.violation_id = v.id AND s.type = 'notification_anpdp' AND s.reference IS NOT NULL ORDER BY s.le, s.id LIMIT 1),
        (SELECT min(s.le) FROM violation_donnees_suivi s WHERE s.violation_id = v.id AND s.type = 'information_personnes'),
        (SELECT min(s.le) FROM violation_donnees_suivi s WHERE s.violation_id = v.id AND s.type = 'cloture'),
        (SELECT count(*)::int FROM violation_donnees_suivi s WHERE s.violation_id = v.id)
        """;

    public async Task<long> InscrireAsync(SaisieViolation s, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO violation_donnees (decouverte_le, survenue_le, origine, nature, description, donnees_touchees, personnes_touchees, nombre_personnes,
                                           consequences, mesures, cree_par)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11) RETURNING id
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(s.DecouverteLe!.Value, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        cmd.Parameters.Add(new NpgsqlParameter { Value = s.SurvenueLe is { } su ? su : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.AddWithValue(s.Origine!);
        cmd.Parameters.AddWithValue(s.Nature!);
        cmd.Parameters.AddWithValue(s.Description!);
        cmd.Parameters.AddWithValue(s.DonneesTouchees!);
        cmd.Parameters.AddWithValue(s.PersonnesTouchees!);
        cmd.Parameters.Add(new NpgsqlParameter { Value = s.NombrePersonnes is { } n ? n : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)s.Consequences ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.AddWithValue(s.Mesures!);
        cmd.Parameters.AddWithValue(utilisateurId);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<long> AjouterSuiviAsync(long violationId, string type, DateOnly le, string? texte, string? reference, long utilisateurId,
        CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO violation_donnees_suivi (violation_id, type, le, texte, reference, cree_par) VALUES ($1, $2, $3, $4, $5, $6) RETURNING id
            """);
        cmd.Parameters.AddWithValue(violationId);
        cmd.Parameters.AddWithValue(type);
        cmd.Parameters.Add(new NpgsqlParameter { Value = le, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)texte ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)reference ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.AddWithValue(utilisateurId);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<ViolationDonnees?> LireAsync(long id, DateOnly aujourdhui, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {Colonnes} FROM violation_donnees v LEFT JOIN utilisateur u ON u.id = v.cree_par WHERE v.id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Lire(r, aujourdhui) : null;
    }

    public async Task<Page<ViolationDonnees>> PageAsync(FiltreViolations f, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            WITH v AS (
                SELECT x.*, EXISTS (SELECT 1 FROM violation_donnees_suivi s WHERE s.violation_id = x.id AND s.type = 'notification_anpdp') AS notifiee,
                       EXISTS (SELECT 1 FROM violation_donnees_suivi s WHERE s.violation_id = x.id AND s.type = 'cloture') AS close,
                       (x.decouverte_le AT TIME ZONE current_setting('TimeZone'))::date AS jour
                FROM violation_donnees x)
            SELECT {Colonnes}, {Lecture.PaginationSql.Total}
            FROM v LEFT JOIN utilisateur u ON u.id = v.cree_par
            WHERE ($1::text IS NULL
                   OR ($1 = 'a_notifier' AND NOT v.notifiee)
                   OR ($1 = 'en_retard' AND NOT v.notifiee AND v.jour + 5 < $2)
                   OR ($1 = 'notifiee' AND v.notifiee)
                   OR ($1 = 'ouverte' AND NOT v.close)
                   OR ($1 = 'cloturee' AND v.close))
              AND ($3::date IS NULL OR v.jour >= $3)
              AND ($4::date IS NULL OR v.jour <= $4)
            ORDER BY v.close, v.notifiee, v.decouverte_le DESC, v.id DESC
            {Lecture.PaginationSql.Limite(5)}
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Etat ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = f.Aujourdhui, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = f.Du is { } du ? du : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = f.Au is { } au ? au : DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        Lecture.PaginationSql.Parametres(cmd, page);
        return await Lecture.PaginationSql.LireAsync(cmd, page, 19, r => Lire(r, f.Aujourdhui), ct);
    }

    public async Task<IReadOnlyList<SuiviViolation>> SuivisAsync(long violationId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT s.id, s.type, s.le, s.texte, s.reference, s.cree_le, coalesce(u.nom_complet, '')
            FROM violation_donnees_suivi s LEFT JOIN utilisateur u ON u.id = s.cree_par
            WHERE s.violation_id = $1 ORDER BY s.le, s.id
            """);
        cmd.Parameters.AddWithValue(violationId);
        var liste = new List<SuiviViolation>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new SuiviViolation(r.GetInt64(0), r.GetString(1), r.GetFieldValue<DateOnly>(2), r.IsDBNull(3) ? null : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4), r.GetDateTime(5), r.GetString(6)));
        return liste;
    }

    public async Task<CompteursViolations> CompterAsync(DateOnly aujourdhui, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT count(*) FILTER (WHERE (v.decouverte_le AT TIME ZONE current_setting('TimeZone'))::date + 5 < $1),
                   count(*)
            FROM violation_donnees v
            WHERE NOT EXISTS (SELECT 1 FROM violation_donnees_suivi s WHERE s.violation_id = v.id AND s.type = 'notification_anpdp')
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = aujourdhui, NpgsqlDbType = NpgsqlDbType.Date });
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new CompteursViolations(Convert.ToInt32(r.GetInt64(0)), Convert.ToInt32(r.GetInt64(1)));
    }

    private static ViolationDonnees Lire(NpgsqlDataReader r, DateOnly aujourdhui)
    {
        string? T(int i) => r.IsDBNull(i) ? null : r.GetString(i);
        DateOnly? J(int i) => r.IsDBNull(i) ? null : r.GetFieldValue<DateOnly>(i);
        var echeance = r.GetFieldValue<DateOnly>(13);
        var notifiee = J(14);
        return new ViolationDonnees(r.GetInt64(0), r.GetDateTime(1), J(2), r.GetString(3), r.GetString(4), r.GetString(5), r.GetString(6), r.GetString(7),
            r.IsDBNull(8) ? null : r.GetInt32(8), T(9), r.GetString(10), r.GetDateTime(11), r.GetString(12), echeance, notifiee, T(15), J(16), J(17),
            r.GetInt32(18), RegleViolationsDonnees.EtatNotification(notifiee is not null, echeance, aujourdhui),
            RegleViolationsDonnees.JoursRestants(echeance, aujourdhui));
    }
}
