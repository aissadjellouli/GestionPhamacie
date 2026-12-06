using Npgsql;
using BaseCentraleJetable = Pharma.Cloud.Tests.DescendantsMutuV1Tests.BaseCentraleJetable;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Init du central (2026-12-04, « go init central ») : une base centrale créée par database/init/cloud (01_roles_central.sql,
/// 02_schema_central.sql, 03_complements_central.sql) doit être identique à une base créée par les scripts database/migration/cloud 001 au dernier :
/// colonnes, contraintes, index, fonctions, vues, déclencheurs, séquences, extensions, sécurité au niveau des lignes et règles, droits
/// (tables, colonnes, fonctions) et données de référence (contenu des tables, colonnes de date exclues : elles notent l'heure du script).
/// Un écart veut dire que 02_schema_central.sql n'a pas été régénéré après un nouveau script (scripts/dev/generer_init_central.ps1).
/// </summary>
public class InitCentralEquivalentScriptsTests
{
    private static readonly (string Rubrique, string Requete)[] Rubriques =
    [
        ("colonne", """
            SELECT c.relname || '.' || a.attname || ' ' || format_type(a.atttypid, a.atttypmod)
                   || CASE WHEN a.attnotnull THEN ' NOT NULL' ELSE '' END
                   || COALESCE(' DEFAULT ' || pg_get_expr(d.adbin, d.adrelid), '')
                   || CASE WHEN a.attidentity <> '' THEN ' IDENTITY' ELSE '' END
                   || CASE WHEN a.attgenerated <> '' THEN ' GENERATED' ELSE '' END
                   || ' ACL ' || (SELECT COALESCE(string_agg(CASE WHEN g.grantee = 0 THEN 'PUBLIC' ELSE g.grantee::regrole::text END || ':' || g.privilege_type, ',' ORDER BY 1), '') FROM aclexplode(a.attacl) g WHERE g.grantee <> c.relowner)
            FROM pg_attribute a
            JOIN pg_class c ON c.oid = a.attrelid AND c.relkind IN ('r', 'p', 'v')
            LEFT JOIN pg_attrdef d ON d.adrelid = a.attrelid AND d.adnum = a.attnum
            WHERE c.relnamespace = 'public'::regnamespace AND a.attnum > 0 AND NOT a.attisdropped
            """),
        ("table", """
            SELECT c.relname || ' ' || c.relkind::text || ' rls=' || c.relrowsecurity || '/' || c.relforcerowsecurity || ' acl=' || (SELECT COALESCE(string_agg(CASE WHEN g.grantee = 0 THEN 'PUBLIC' ELSE g.grantee::regrole::text END || ':' || g.privilege_type, ',' ORDER BY 1), '') FROM aclexplode(COALESCE(c.relacl, acldefault(CASE WHEN c.relkind = 'S' THEN 's' ELSE 'r' END::"char", c.relowner))) g WHERE g.grantee <> c.relowner)
                   || COALESCE(' partition ' || pg_get_expr(c.relpartbound, c.oid), '')
            FROM pg_class c WHERE c.relnamespace = 'public'::regnamespace AND c.relkind IN ('r', 'p', 'v', 'm', 'S')
            """),
        // Parenthèses et espaces retirés : relu depuis le dump, PostgreSQL regroupe autrement les AND d'un CHECK (même règle)
        ("contrainte", "SELECT conrelid::regclass::text || ' ' || conname || ' ' || regexp_replace(pg_get_constraintdef(oid), '[() ]', '', 'g') FROM pg_constraint WHERE connamespace = 'public'::regnamespace"),
        ("index", "SELECT indexdef FROM pg_indexes WHERE schemaname = 'public'"),
        ("fonction", """
            SELECT pg_get_functiondef(p.oid) || ' ACL ' || (SELECT COALESCE(string_agg(CASE WHEN g.grantee = 0 THEN 'PUBLIC' ELSE g.grantee::regrole::text END || ':' || g.privilege_type, ',' ORDER BY 1), '') FROM aclexplode(COALESCE(p.proacl, acldefault('f', p.proowner))) g WHERE g.grantee <> p.proowner)
            FROM pg_proc p
            WHERE p.pronamespace = 'public'::regnamespace AND p.prokind IN ('f', 'p')
              AND NOT EXISTS (SELECT 1 FROM pg_depend d WHERE d.objid = p.oid AND d.deptype = 'e')
            """),
        ("vue", "SELECT c.relname || ' : ' || pg_get_viewdef(c.oid) FROM pg_class c WHERE c.relnamespace = 'public'::regnamespace AND c.relkind IN ('v', 'm')"),
        ("déclencheur", "SELECT pg_get_triggerdef(t.oid) FROM pg_trigger t JOIN pg_class c ON c.oid = t.tgrelid WHERE c.relnamespace = 'public'::regnamespace AND NOT t.tgisinternal"),
        ("règle", "SELECT tablename || ' ' || policyname || ' ' || permissive || ' ' || roles::text || ' ' || cmd || ' ' || COALESCE(qual, '') || ' ' || COALESCE(with_check, '') FROM pg_policies WHERE schemaname = 'public'"),
        ("extension", "SELECT extname FROM pg_extension"),
        ("rôle", "SELECT rolname || ' login=' || rolcanlogin || ' inherit=' || rolinherit FROM pg_roles WHERE rolname LIKE 'pharma\\_cloud\\_%'"),
        ("schéma", "SELECT nspname || ' ' || (SELECT COALESCE(string_agg(CASE WHEN g.grantee = 0 THEN 'PUBLIC' ELSE g.grantee::regrole::text END || ':' || g.privilege_type, ',' ORDER BY 1), '') FROM aclexplode(COALESCE(nspacl, acldefault('n', nspowner))) g WHERE g.grantee <> nspowner) FROM pg_namespace n0 WHERE nspname = 'public'")
    ];

    [FactBaseCentrale]
    public async Task L_init_du_central_donne_la_meme_base_que_les_scripts()
    {
        using var parScripts = BaseCentraleJetable.Creer();
        using var parInit = BaseCentraleJetable.CreerParInit();
        Assert.NotNull(parScripts);
        Assert.NotNull(parInit);
        await using var dbScripts = NpgsqlDataSource.Create(parScripts.Connexion);
        await using var dbInit = NpgsqlDataSource.Create(parInit.Connexion);

        var ecarts = new List<string>();
        foreach (var (rubrique, requete) in Rubriques)
            Comparer(rubrique, await Lire(dbScripts, requete), await Lire(dbInit, requete), ecarts);
        Comparer("données", await Donnees(dbScripts), await Donnees(dbInit), ecarts);

        if (ecarts.Count > 0)
            File.WriteAllLines(Path.Combine(Path.GetTempPath(), "init_central_ecarts.txt"), ecarts);   // détail complet pour le diagnostic
        Assert.True(ecarts.Count == 0,
            "L'init du central diffère des scripts (régénérer avec scripts/dev/generer_init_central.ps1) :\n" + string.Join("\n", ecarts.Take(15).Select(Court)));
    }

    [Fact]
    public void L_init_du_central_annonce_le_dernier_script()
    {
        var cloud = Path.Combine(Depot.Racine(), "database", "migration", "cloud");
        var dernier = Directory.GetFiles(cloud, "???_*.sql").Select(Path.GetFileName).Order(StringComparer.Ordinal).Last()![..3];
        var entete = File.ReadLines(Path.Combine(Depot.Racine(), "database", "init", "cloud", "02_schema_central.sql")).Take(20);
        Assert.Contains(entete, l => l.Contains($"001 à {dernier}"));
    }

    [Fact]
    public void L_init_du_central_ne_fige_aucune_cle_secrete()
    {
        // La clé des identifiants publics de Qarib (script 080) est propre à chaque central : jamais dans le dépôt
        var init = Path.Combine(Depot.Racine(), "database", "init", "cloud");
        Assert.DoesNotContain(File.ReadLines(Path.Combine(init, "02_schema_central.sql")), l => l.StartsWith("COPY public.vitrine_cle_id_public", StringComparison.Ordinal));
        Assert.Contains("INSERT INTO vitrine_cle_id_public (id, cle) VALUES (1, gen_random_bytes(32)) ON CONFLICT (id) DO NOTHING",
            File.ReadAllText(Path.Combine(init, "03_complements_central.sql")));
        // Idem pour la clé des codes de retrait de « ordonnance et réservation » (script 091)
        Assert.DoesNotContain(File.ReadLines(Path.Combine(init, "02_schema_central.sql")), l => l.StartsWith("COPY public.patient_cle_code", StringComparison.Ordinal));
        Assert.Contains("INSERT INTO patient_cle_code (id, cle) VALUES (1, gen_random_bytes(32)) ON CONFLICT (id) DO NOTHING",
            File.ReadAllText(Path.Combine(init, "03_complements_central.sql")));
    }

    private static void Comparer(string rubrique, List<string> scripts, List<string> init, List<string> ecarts)
    {
        ecarts.AddRange(scripts.Except(init).Select(e => $"{rubrique} seulement par les scripts : {e}"));
        ecarts.AddRange(init.Except(scripts).Select(e => $"{rubrique} seulement par l'init : {e}"));
    }

    private static string Court(string s) => s.Length > 300 ? s[..300] + "…" : s;

    private static async Task<List<string>> Lire(NpgsqlDataSource db, string requete)
    {
        var lignes = new List<string>();
        await using var cmd = db.CreateCommand(requete);
        await using var r = await cmd.ExecuteReaderAsync();
        // Fins de ligne normalisées : le texte d'une fonction garde celles du fichier source (CRLF sous Windows), l'init est en LF
        while (await r.ReadAsync()) lignes.Add(r.IsDBNull(0) ? "" : r.GetString(0).Replace("\r\n", "\n"));
        return lignes.Order(StringComparer.Ordinal).ToList();
    }

    /// <summary>Contenu de chaque table (hors partitions mensuelles), colonnes de date et d'heure exclues, résumé par une empreinte md5.</summary>
    private static async Task<List<string>> Donnees(NpgsqlDataSource db)
    {
        const string colonnes = """
            SELECT c.relname, string_agg(quote_ident(a.attname), ', ' ORDER BY a.attname)
            FROM pg_class c JOIN pg_attribute a ON a.attrelid = c.oid AND a.attnum > 0 AND NOT a.attisdropped
            WHERE c.relnamespace = 'public'::regnamespace AND c.relkind IN ('r', 'p') AND NOT c.relispartition
              AND a.atttypid NOT IN ('timestamptz'::regtype, 'timestamp'::regtype, 'date'::regtype)
              AND (c.relname, a.attname) NOT IN (('vitrine_cle_id_public', 'cle'), ('patient_cle_code', 'cle'))   -- tirées au sort à chaque installation (03_complements_central.sql)
            GROUP BY c.relname
            """;
        var tables = new List<(string Table, string Colonnes)>();
        await using (var cmd = db.CreateCommand(colonnes))
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync()) tables.Add((r.GetString(0), r.GetString(1)));
        var resultat = new List<string>();
        foreach (var (table, cols) in tables)
        {
            await using var cmd = db.CreateCommand(
                $"SELECT count(*) || ' ' || COALESCE(md5(string_agg(t::text, '|' ORDER BY t::text)), '') FROM (SELECT {cols} FROM \"{table}\") t");
            resultat.Add(table + " " + (string)(await cmd.ExecuteScalarAsync())!);
        }
        return resultat.Order(StringComparer.Ordinal).ToList();
    }
}
