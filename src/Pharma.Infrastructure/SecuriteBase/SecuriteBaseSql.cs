using System.Collections.Concurrent;
using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.SecuriteBase;

namespace Pharma.Infrastructure.SecuriteBase;

/// <summary>
/// Sessions physiques ouvertes par l'API elle-même (pool principal, pool sans verrou) : relevées à l'ouverture de chaque connexion
/// physique (pid et début de session), jamais déduites du nom d'application, qui se falsifie.
/// </summary>
public sealed class RegistreSessionsApi : ISessionsApi
{
    /// <summary>Registre unique du processus : les sources de connexions sont créées avant le conteneur de services.</summary>
    public static readonly RegistreSessionsApi Commun = new();

    private readonly ConcurrentDictionary<int, DateTime> _sessions = new();

    public void Noter(int pid, DateTime debutSession) => _sessions[pid] = debutSession;

    public bool Connue(int pid, DateTime debutSession) => _sessions.TryGetValue(pid, out var d) && d == debutSession;

    public void Oublier(IReadOnlySet<int> pidsOuverts, DateTime ouvertesAvantUtc)
    {
        foreach (var (pid, debut) in _sessions)
            if (!pidsOuverts.Contains(pid) && debut < ouvertesAvantUtc) _sessions.TryRemove(new KeyValuePair<int, DateTime>(pid, debut));
    }

    public int Nombre => _sessions.Count;

    private const string LireDebut = "SELECT backend_start FROM pg_stat_activity WHERE pid = pg_backend_pid()";

    /// <summary>À appeler à l'ouverture d'une connexion physique de l'API.</summary>
    public static void NoterConnexion(NpgsqlConnection cnx)
    {
        using var cmd = new NpgsqlCommand(LireDebut, cnx);
        if (cmd.ExecuteScalar() is DateTime d) Commun.Noter(cnx.ProcessID, DateTime.SpecifyKind(d, DateTimeKind.Utc));
    }

    public static async Task NoterConnexionAsync(NpgsqlConnection cnx)
    {
        await using var cmd = new NpgsqlCommand(LireDebut, cnx);
        if (await cmd.ExecuteScalarAsync() is DateTime d) Commun.Noter(cnx.ProcessID, DateTime.SpecifyKind(d, DateTimeKind.Utc));
    }

    /// <summary>
    /// Source de connexions propre de l'API (sans verrou de lecture seule) : nom d'application « .Ecart » de l'API et connexions physiques relevées.
    /// </summary>
    public static NpgsqlDataSource CreerSource(string chaineConnexion)
    {
        var builder = new NpgsqlDataSourceBuilder(chaineConnexion);
        if (string.IsNullOrWhiteSpace(builder.ConnectionStringBuilder.ApplicationName))
            builder.ConnectionStringBuilder.ApplicationName = NomsApplicationBase.ApiEcart;
        builder.UsePhysicalConnectionInitializer(NoterConnexion, NoterConnexionAsync);
        return builder.Build();
    }
}

/// <summary>Lecture de pg_stat_activity, journal des connexions hors API (script 241), interventions et contrôle des rôles (111b).</summary>
public sealed class SecuriteBaseSql(NpgsqlDataSource db) : ISecuriteBaseDepot
{
    /// <summary>
    /// Fonction d'administrateur (script 245b) qui montre à l'API les sessions de TOUS les comptes sur cette base ; sans elle, PostgreSQL ne
    /// montre au compte de l'API que ses propres sessions (constaté : les autres lignes n'ont que le pid et le compte).
    /// </summary>
    public const string FonctionVisibilite = "public.connexions_base_visibles()";

    public async Task<bool> VisibiliteCompleteAsync(CancellationToken ct = default)
    {
        // Fonction présente, exécutable par le compte de l'API ET propriété d'un compte qui voit les autres sessions (superutilisateur ou
        // pg_read_all_stats) : une fonction recréée au compte de l'API (restauration --no-owner) ne voit rien, la sonde est alors dite aveugle
        await using var cmd = db.CreateCommand($"""
            SELECT EXISTS (SELECT 1 FROM pg_proc p JOIN pg_roles r ON r.oid = p.proowner
                           WHERE p.oid = to_regprocedure('{FonctionVisibilite}')
                             AND has_function_privilege(current_user, p.oid, 'EXECUTE')
                             AND (r.rolsuper OR pg_has_role(r.oid, 'pg_read_all_stats', 'MEMBER')))
            """);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<IReadOnlyList<SessionBase>> SessionsAsync(CancellationToken ct = default)
    {
        var complete = await VisibiliteCompleteAsync(ct);
        // Texte constant (aucune saisie). La session qui lit est GARDÉE dans la liste (connexion du pool de l'API, connue du registre) :
        // l'en retirer la ferait oublier du registre (Oublier) et la ferait relever comme « hors API » au passage suivant (constaté à l'essai
        // réel du 2026-12-13 : 7 fausses alertes). La fonction du 245b l'exclut : elle est ajoutée par UNION ALL (sa propre session est
        // toujours visible du compte de l'API).
        await using var cmd = db.CreateCommand(complete
            ? $"""
              SELECT pid, compte, application, debut_session, adresse::text FROM {FonctionVisibilite}
              UNION ALL
              SELECT pid, usename::text, application_name, backend_start, client_addr::text FROM pg_stat_activity WHERE pid = pg_backend_pid()
              """
            : """
              SELECT pid, usename::text, application_name, backend_start, client_addr::text FROM pg_stat_activity
              WHERE datname = current_database() AND backend_type = 'client backend'
              """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<SessionBase>();
        while (await r.ReadAsync(ct))
            liste.Add(new SessionBase(r.GetInt32(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                DateTime.SpecifyKind(r.GetDateTime(3), DateTimeKind.Utc), r.IsDBNull(4) ? null : r.GetString(4)));
        return liste;
    }

    public async Task<long?> InterventionOuverteAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id FROM intervention_technique WHERE fermee_le IS NULL AND now() BETWEEN ouverte_le AND fin_prevue_le
            ORDER BY ouverte_le DESC LIMIT 1
            """);
        return await cmd.ExecuteScalarAsync(ct) as long?;
    }

    public async Task<bool> EnregistrerAsync(SessionBase s, bool outilTracodex, long? interventionId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO connexion_base_externe (pid, debut_session, compte, application, adresse, outil_tracodex, intervention_id)
            VALUES ($1, $2, left($3, 200), left($4, 200), $5::inet, $6, $7)
            ON CONFLICT (pid, debut_session) DO NOTHING
            """);
        cmd.Parameters.AddWithValue(s.Pid);
        cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(s.DebutSession, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        cmd.Parameters.Add(Texte(s.Compte));
        cmd.Parameters.Add(Texte(s.Application));
        cmd.Parameters.Add(Texte(s.Adresse));
        cmd.Parameters.AddWithValue(outilTracodex);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)interventionId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    private static NpgsqlParameter Texte(string? valeur) => new() { Value = (object?)valeur ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text };

    private const string ColonnesConnexion = """
        c.id, c.detectee_le, c.pid, c.debut_session, c.compte, c.application, host(c.adresse), c.outil_tracodex, c.intervention_id,
        c.alerte_envoyee, c.vue_le, u.nom_complet
        """;

    private static ConnexionExterne Lire(NpgsqlDataReader r) => new(r.GetInt64(0), DateTime.SpecifyKind(r.GetDateTime(1), DateTimeKind.Utc), r.GetInt32(2),
        DateTime.SpecifyKind(r.GetDateTime(3), DateTimeKind.Utc), r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5),
        r.IsDBNull(6) ? null : r.GetString(6), r.GetBoolean(7), r.IsDBNull(8) ? null : r.GetInt64(8), r.GetBoolean(9),
        r.IsDBNull(10) ? null : DateTime.SpecifyKind(r.GetDateTime(10), DateTimeKind.Utc), r.IsDBNull(11) ? null : r.GetString(11));

    public async Task<IReadOnlyList<ConnexionExterne>> NonAlerteesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT {ColonnesConnexion} FROM connexion_base_externe c LEFT JOIN utilisateur u ON u.id = c.vue_par
            WHERE NOT c.alerte_envoyee ORDER BY c.id   -- outils compris : alerte normale (revue du 2026-12-16)
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<ConnexionExterne>();
        while (await r.ReadAsync(ct)) liste.Add(Lire(r));
        return liste;
    }

    public async Task MarquerAlerteesAsync(IReadOnlyList<long> ids, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("UPDATE connexion_base_externe SET alerte_envoyee = true WHERE id = ANY ($1) AND NOT alerte_envoyee");
        cmd.Parameters.AddWithValue(ids.ToArray());
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<Page<ConnexionExterne>> ConnexionsAsync(FiltreConnexions f, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT {ColonnesConnexion}, count(*) OVER ()
            FROM connexion_base_externe c LEFT JOIN utilisateur u ON u.id = c.vue_par
            WHERE ($1::date IS NULL OR c.detectee_le::date >= $1)
              AND ($2::date IS NULL OR c.detectee_le::date <= $2)
              AND ($3::boolean IS NULL OR (c.vue_le IS NOT NULL) = $3)
              AND ($4::boolean IS NULL OR c.outil_tracodex = $4)
            ORDER BY c.detectee_le DESC, c.id DESC
            LIMIT $5 OFFSET $6
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Du ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Au ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Vues ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.OutilTracodex ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue((page.Page - 1) * page.Taille);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<ConnexionExterne>();
        var total = 0;
        while (await r.ReadAsync(ct))
        {
            liste.Add(Lire(r));
            total = (int)r.GetInt64(12);
        }
        return new Page<ConnexionExterne>(liste, total, page.Page, page.Taille);
    }

    public async Task<bool> MarquerVueAsync(long id, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            WITH maj AS (UPDATE connexion_base_externe SET vue_le = now(), vue_par = $2 WHERE id = $1 AND vue_le IS NULL RETURNING 1)
            SELECT EXISTS (SELECT 1 FROM connexion_base_externe WHERE id = $1)
            """);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(utilisateurId);
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<int> NonVuesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT count(*)::int FROM connexion_base_externe WHERE vue_le IS NULL AND NOT outil_tracodex");
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    private const string ColonnesIntervention = """
        id, ouverte_le, fin_prevue_le, fermee_le, compte_windows, intervenant, societe, motif, ouverte_par, rapport_envoye_le, rapport IS NOT NULL
        """;

    private static InterventionTechnique LireIntervention(NpgsqlDataReader r, string? rapport) => new(r.GetInt64(0),
        DateTime.SpecifyKind(r.GetDateTime(1), DateTimeKind.Utc), DateTime.SpecifyKind(r.GetDateTime(2), DateTimeKind.Utc),
        r.IsDBNull(3) ? null : DateTime.SpecifyKind(r.GetDateTime(3), DateTimeKind.Utc), r.GetString(4), r.GetString(5),
        r.IsDBNull(6) ? null : r.GetString(6), r.GetString(7), r.GetString(8), rapport, r.GetBoolean(10),
        r.IsDBNull(9) ? null : DateTime.SpecifyKind(r.GetDateTime(9), DateTimeKind.Utc));

    public async Task<Page<InterventionTechnique>> InterventionsAsync(DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT {ColonnesIntervention}, count(*) OVER () FROM intervention_technique ORDER BY ouverte_le DESC, id DESC LIMIT $1 OFFSET $2
            """);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue((page.Page - 1) * page.Taille);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<InterventionTechnique>();
        var total = 0;
        while (await r.ReadAsync(ct))
        {
            liste.Add(LireIntervention(r, null));
            total = (int)r.GetInt64(11);
        }
        return new Page<InterventionTechnique>(liste, total, page.Page, page.Taille);
    }

    public async Task<InterventionTechnique?> InterventionAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {ColonnesIntervention}, rapport FROM intervention_technique WHERE id = $1");
        cmd.Parameters.AddWithValue(id);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? LireIntervention(r, r.IsDBNull(11) ? null : r.GetString(11)) : null;
    }

    public async Task<ControleRoles> ControlerRolesAsync(CancellationToken ct = default)
    {
        // Journaux inaltérables du script 111b : tables chaînées (chaine_integrite) et journaux fixes ; propriétaire = compte de l'API (ou
        // un rôle dont il est membre) ou déclencheur désactivé (tgenabled = 'D') : un propriétaire peut désactiver les déclencheurs d'immuabilité
        await using var cmd = db.CreateCommand("""
            WITH j(nom) AS (
                SELECT journal FROM chaine_integrite
                UNION SELECT unnest(ARRAY['sceau_integrite', 'verification_integrite', 'journal_audit', 'journal_sauvegarde', 'boite_evenement',
                                          'registre_psychotrope', 'connexion_base_externe', 'intervention_technique'])
            )
            SELECT c.relname::text, pg_get_userbyid(c.relowner)::text, pg_has_role(current_user, c.relowner, 'MEMBER'),
                   EXISTS (SELECT 1 FROM pg_trigger g WHERE g.tgrelid = c.oid AND NOT g.tgisinternal AND g.tgenabled = 'D')
            FROM j JOIN pg_class c ON c.oid = to_regclass(quote_ident(j.nom))
            WHERE pg_has_role(current_user, c.relowner, 'MEMBER')
               OR EXISTS (SELECT 1 FROM pg_trigger g WHERE g.tgrelid = c.oid AND NOT g.tgisinternal AND g.tgenabled = 'D')
            ORDER BY c.relname
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<JournalNonProtege>();
        while (await r.ReadAsync(ct)) liste.Add(new JournalNonProtege(r.GetString(0), r.GetString(1), r.GetBoolean(2), r.GetBoolean(3)));
        return new ControleRoles(liste);
    }
}
