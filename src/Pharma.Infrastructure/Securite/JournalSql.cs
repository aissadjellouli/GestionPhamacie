using System.Text.Json;
using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;

namespace Pharma.Infrastructure.Securite;

/// <summary>Écriture et lecture de journal_audit (non modifiable, déclencheur trg_journal_immuable).</summary>
public sealed class JournalSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null, IPosteCourant? poste = null)
    : IJournal, IJournalLecture
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public Task EcrireAsync(long utilisateurId, string action, string? tableCible, long? enregistrementId,
        IReadOnlyDictionary<string, object?> details, string? permissionCode, CancellationToken ct = default) =>
        EcrireAvecMotifAsync(utilisateurId, action, tableCible, enregistrementId, details, permissionCode, null, ct);

    /// <summary>
    /// Entrée du carnet des opérations (script 252) : motif donné par l'écran (null = déduit de l'action par la base) et poste de
    /// l'employé (jeton de connexion) ; le chaînage est fait ensuite par la base (journal_audit_chainer), hors du chemin de l'écran.
    /// </summary>
    public async Task EcrireAvecMotifAsync(long utilisateurId, string action, string? tableCible, long? enregistrementId,
        IReadOnlyDictionary<string, object?> details, string? permissionCode, string? motifCode, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO journal_audit (utilisateur_id, action, table_cible, enregistrement_id, details, permission_code, autorise_par, motif_code, poste)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)
            """);
        AjouterParametres(cmd, utilisateurId, action, tableCible, enregistrementId, details, permissionCode);
        var autorisePar = autorisation?.AutoriseParId is { } a && a != utilisateurId ? a : (long?)null;
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)autorisePar ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)motifCode ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)NomPoste() ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private string? NomPoste()
    {
        try { return poste?.Nom is { Length: > 0 } n ? (n.Length > 100 ? n[..100] : n) : null; }
        catch (ObjectDisposedException) { return null; }
    }

    /// <summary>Entrée sans utilisateur local (ordre du serveur central) : utilisateur_id NULL, aucun droit ni autorisation.</summary>
    public async Task EcrireSansUtilisateurAsync(string action, string? tableCible, long? enregistrementId, IReadOnlyDictionary<string, object?> details,
        CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO journal_audit (utilisateur_id, action, table_cible, enregistrement_id, details)
            VALUES (NULL, $1, $2, $3, $4)
            """);
        cmd.Parameters.AddWithValue(action);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)tableCible ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)enregistrementId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.Add(new NpgsqlParameter { Value = JsonSerializer.Serialize(details, Json), NpgsqlDbType = NpgsqlDbType.Jsonb });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Même insertion, dans la transaction d'une autre écriture.</summary>
    internal static async Task EcrireAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long utilisateurId, string action,
        string? tableCible, long? enregistrementId, IReadOnlyDictionary<string, object?> details, string? permissionCode,
        CancellationToken ct, long? autorisePar = null)
    {
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO journal_audit (utilisateur_id, action, table_cible, enregistrement_id, details, permission_code, autorise_par)
            VALUES ($1, $2, $3, $4, $5, $6, $7)
            """, cx, tx);
        AjouterParametres(cmd, utilisateurId, action, tableCible, enregistrementId, details, permissionCode);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)(autorisePar is { } a && a != utilisateurId ? a : null) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Écrit les entrées obligatoires d'une opération dans sa transaction (elles sont validées ou annulées avec elle).</summary>
    internal static async Task EcrireEntreesAsync(NpgsqlConnection cx, NpgsqlTransaction tx, IReadOnlyList<JournalAEcrire>? entrees,
        ContexteJournal contexte, CancellationToken ct)
    {
        if (entrees is null) return;
        foreach (var e in entrees)
            await EcrireAsync(cx, tx, e.UtilisateurId, e.Action, e.TableCible, e.EnregistrementId ?? contexte.VenteId, e.Details(contexte),
                e.PermissionCode, ct, e.PersonneAutorisee);
    }

    private static void AjouterParametres(NpgsqlCommand cmd, long utilisateurId, string action, string? tableCible,
        long? enregistrementId, IReadOnlyDictionary<string, object?> details, string? permissionCode)
    {
        cmd.Parameters.AddWithValue(utilisateurId);
        cmd.Parameters.AddWithValue(action);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)tableCible ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)enregistrementId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.Add(new NpgsqlParameter { Value = JsonSerializer.Serialize(details, Json), NpgsqlDbType = NpgsqlDbType.Jsonb });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)permissionCode ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
    }

    public async Task<IReadOnlyList<string>> EmployesAsync(CancellationToken ct = default)
    {
        // Auteurs des actions et personnes qui les ont autorisées : le filtre « Employé » cherche dans les deux
        await using var cmd = db.CreateCommand("""
            SELECT DISTINCT u.nom_complet FROM utilisateur u
            WHERE EXISTS (SELECT 1 FROM journal_audit j WHERE j.utilisateur_id = u.id OR j.autorise_par = u.id)
            ORDER BY u.nom_complet
            """);
        var noms = new List<string>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) noms.Add(r.GetString(0));
        return noms;
    }

    public async Task<bool> ExisteAsync(string action, string tableCible, long enregistrementId, CancellationToken ct = default)
    {
        // Index idx_audit_cible (table_cible, enregistrement_id)
        await using var cmd = db.CreateCommand(
            "SELECT EXISTS (SELECT 1 FROM journal_audit WHERE table_cible = $1 AND enregistrement_id = $2 AND action = $3)");
        cmd.Parameters.AddWithValue(tableCible);
        cmd.Parameters.AddWithValue(enregistrementId);
        cmd.Parameters.AddWithValue(action);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<Page<EntreeJournal>> PageAsync(FiltreJournal filtre, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT j.cree_le, COALESCE(u.nom_complet, 'Serveur central (' || (j.details ->> 'auteur_central') || ')', '—'), j.action, j.details::text, a.nom_complet, j.permission_code,
                   {Lecture.PaginationSql.Total}, j.utilisateur_id, j.autorise_par, m.libelle, j.poste
            FROM journal_audit j
            LEFT JOIN utilisateur u ON u.id = j.utilisateur_id
            LEFT JOIN utilisateur a ON a.id = j.autorise_par
            LEFT JOIN journal_motif m ON m.code = j.motif_code
            WHERE ($1::date IS NULL OR j.cree_le >= $1::date)
              AND ($2::date IS NULL OR j.cree_le < $2::date + 1)
              AND ($3::text IS NULL OR u.nom_complet ILIKE '%' || $3 || '%' OR u.identifiant ILIKE '%' || $3 || '%'
                   OR (j.utilisateur_id IS NULL AND ('serveur central ' || coalesce(j.details ->> 'auteur_central', '')) ILIKE '%' || $3 || '%'))
              AND ($6::text[] IS NULL OR j.action = ANY($6))
            ORDER BY j.cree_le DESC, j.id DESC
            {Lecture.PaginationSql.Limite(4)}
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Du ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Au ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Employe ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        Lecture.PaginationSql.Parametres(cmd, page);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Actions?.ToArray() ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
        return await Lecture.PaginationSql.LireAsync(cmd, page, 6, r => new EntreeJournal(r.GetDateTime(0), r.GetString(1), r.GetString(2),
            r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5),
            r.IsDBNull(7) ? null : r.GetInt64(7), r.IsDBNull(8) ? null : r.GetInt64(8), r.IsDBNull(9) ? null : r.GetString(9),
            r.IsDBNull(10) ? null : r.GetString(10)), ct);
    }

    public async Task<IReadOnlyList<EntreeJournal>> DernieresAsync(int nombre, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT j.cree_le, COALESCE(u.nom_complet, 'Serveur central (' || (j.details ->> 'auteur_central') || ')', '—'), j.action, j.details::text, a.nom_complet, j.permission_code
            FROM journal_audit j
            LEFT JOIN utilisateur u ON u.id = j.utilisateur_id
            LEFT JOIN utilisateur a ON a.id = j.autorise_par
            ORDER BY j.cree_le DESC, j.id DESC
            LIMIT $1
            """);
        cmd.Parameters.AddWithValue(nombre);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<EntreeJournal>();
        while (await r.ReadAsync(ct))
            liste.Add(new EntreeJournal(r.GetDateTime(0), r.GetString(1), r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                r.IsDBNull(5) ? null : r.GetString(5)));
        return liste;
    }
}
