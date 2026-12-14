using Npgsql;

namespace Pharma.Patient.Tests;

/// <summary>Script 001 de la base « qarib_patient » : structure, contraintes, rejeu, droits du rôle applicatif, init, retour arrière.</summary>
[Collection("base")]
public class SchemaTests(FixtureBase fixture)
{
    private static readonly string[] Tables = ["compte", "blocage_numero", "appareil", "session", "consentement", "activation", "refus_compte", "message_patient"];

    private BaseJetable Base => fixture.Base ?? throw new InvalidOperationException();

    private static string Script001 => Path.Combine(Chemins.DossierPatient(), "001_schema_patient.sql");

    [FactBase]
    public void Les_huit_tables_existent_et_aucune_n_est_publique()
    {
        foreach (var t in Tables)
        {
            Assert.Equal(1L, Base.Scalaire<long>("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @t", ("t", t)));
            Assert.False(Base.Scalaire<bool>("SELECT has_table_privilege('public', @t, 'SELECT')", ("t", t)));
        }
    }

    [FactBase]
    public void Le_script_est_idempotent_et_ne_touche_pas_aux_donnees()
    {
        var hmac = new byte[32];
        Random.Shared.NextBytes(hmac);
        Base.Executer("INSERT INTO blocage_numero (telephone_hmac, motif, fin_le) VALUES (@h, 'cloture', now() + interval '1 day')", ("h", hmac));
        Base.Passer(Script001);
        Base.Passer(Script001);
        Assert.Equal(1L, Base.Scalaire<long>("SELECT count(*) FROM blocage_numero WHERE telephone_hmac = @h", ("h", hmac)));
        Base.Executer("DELETE FROM blocage_numero WHERE telephone_hmac = @h", ("h", hmac));
    }

    [FactBase]
    public void Telephone_ni_en_clair_ni_sans_empreinte_dans_le_schema()
    {
        // Aucune colonne « telephone » en texte : seulement le chiffré et l'empreinte (bytea)
        Assert.Equal(0L, Base.Scalaire<long>("SELECT count(*) FROM information_schema.columns WHERE table_schema = 'public' AND column_name IN ('telephone', 'numero', 'phone')"));
        Assert.Equal("bytea", Base.Scalaire<string>("SELECT data_type FROM information_schema.columns WHERE table_name = 'compte' AND column_name = 'telephone_chiffre'"));
        Assert.Equal("bytea", Base.Scalaire<string>("SELECT data_type FROM information_schema.columns WHERE table_name = 'compte' AND column_name = 'telephone_hmac'"));
        Assert.Equal("bytea", Base.Scalaire<string>("SELECT data_type FROM information_schema.columns WHERE table_name = 'session' AND column_name = 'jeton_hash'"));
        Assert.Equal("bytea", Base.Scalaire<string>("SELECT data_type FROM information_schema.columns WHERE table_name = 'activation' AND column_name = 'code_hash'"));
        Assert.Equal(0L, Base.Scalaire<long>("SELECT count(*) FROM information_schema.columns WHERE table_name IN ('session', 'activation') AND column_name IN ('jeton', 'code')"));
    }

    private static (string, object) Tel(byte[] v) => ("h", v);

    private static byte[] Octets(int n)
    {
        var b = new byte[n];
        Random.Shared.NextBytes(b);
        return b;
    }

    private void InsererCompte(Guid id, byte[]? hmac = null, string etat = "a_activer", string langue = "fr", string prenom = "Fatima", byte[]? chiffre = null, string? pseudo = null) =>
        Base.Executer("INSERT INTO compte (id, pseudonyme, telephone_chiffre, telephone_hmac, prenom, langue, etat) VALUES (@id, @p, @c, @h, @n, @l, @e)",
            ("id", id), ("p", pseudo ?? Guid.NewGuid().ToString("N")), ("c", chiffre ?? Octets(60)), ("h", hmac ?? Octets(32)), ("n", prenom), ("l", langue), ("e", etat));

    [FactBase]
    public void Contraintes_du_compte()
    {
        var id = Guid.NewGuid();
        InsererCompte(id);
        Assert.Throws<PostgresException>(() => InsererCompte(Guid.NewGuid(), etat: "inconnu"));
        Assert.Throws<PostgresException>(() => InsererCompte(Guid.NewGuid(), langue: "de"));
        Assert.Throws<PostgresException>(() => InsererCompte(Guid.NewGuid(), prenom: "   "));
        Assert.Throws<PostgresException>(() => InsererCompte(Guid.NewGuid(), prenom: new string('a', 41)));
        Assert.Throws<PostgresException>(() => InsererCompte(Guid.NewGuid(), hmac: Octets(16)));
        Assert.Throws<PostgresException>(() => InsererCompte(Guid.NewGuid(), chiffre: Octets(5)));
        Assert.Throws<PostgresException>(() => InsererCompte(Guid.NewGuid(), pseudo: "PAS-HEXA"));
        Base.Executer("DELETE FROM compte WHERE id = @id", ("id", id));
    }

    [FactBase]
    public void Empreinte_du_telephone_et_pseudonyme_sont_uniques()
    {
        var hmac = Octets(32);
        var pseudo = Convert.ToHexStringLower(Octets(16));
        var a = Guid.NewGuid();
        InsererCompte(a, hmac, pseudo: pseudo);
        var e1 = Assert.Throws<PostgresException>(() => InsererCompte(Guid.NewGuid(), hmac));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, e1.SqlState);
        var e2 = Assert.Throws<PostgresException>(() => InsererCompte(Guid.NewGuid(), pseudo: pseudo));
        Assert.Equal(PostgresErrorCodes.UniqueViolation, e2.SqlState);
        Base.Executer("DELETE FROM compte WHERE id = @id", ("id", a));
    }

    [FactBase]
    public void Un_seul_appareil_actif_par_compte_et_un_seul_consentement_actif_par_type()
    {
        var id = Guid.NewGuid();
        InsererCompte(id);
        Base.Executer("INSERT INTO appareil (id, compte_id) VALUES (@a, @c)", ("a", Guid.NewGuid()), ("c", id));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO appareil (id, compte_id) VALUES (@a, @c)", ("a", Guid.NewGuid()), ("c", id)));
        Base.Executer("UPDATE appareil SET revoque_le = now() WHERE compte_id = @c", ("c", id));
        Base.Executer("INSERT INTO appareil (id, compte_id) VALUES (@a, @c)", ("a", Guid.NewGuid()), ("c", id));

        // Script 008 : un consentement exige un texte enregistré (type, version, langue)
        Base.Executer("INSERT INTO texte_consentement (type, version, langue, texte, empreinte) VALUES ('ordonnance', 'v1', 'fr', 'Texte v1', repeat('0', 64)), ('ordonnance', 'v2', 'fr', 'Texte v2', repeat('0', 64)) ON CONFLICT DO NOTHING");
        Base.Executer("INSERT INTO consentement (compte_id, type, version, langue) VALUES (@c, 'ordonnance', 'v1', 'fr')", ("c", id));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO consentement (compte_id, type, version, langue) VALUES (@c, 'ordonnance', 'v2', 'fr')", ("c", id)));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO consentement (compte_id, type, version, langue) VALUES (@c, 'autre', 'v1', 'fr')", ("c", id)));
        Base.Executer("UPDATE consentement SET retire_le = now() WHERE compte_id = @c", ("c", id));
        Base.Executer("INSERT INTO consentement (compte_id, type, version, langue) VALUES (@c, 'ordonnance', 'v2', 'fr')", ("c", id));
        Base.Executer("DELETE FROM compte WHERE id = @id", ("id", id));   // cascade
        Assert.Equal(0L, Base.Scalaire<long>("SELECT count(*) FROM consentement WHERE compte_id = @c", ("c", id)));
        Assert.Equal(0L, Base.Scalaire<long>("SELECT count(*) FROM appareil WHERE compte_id = @c", ("c", id)));
    }

    [FactBase]
    public void Contraintes_des_blocages_et_des_refus()
    {
        var h = Octets(32);
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO blocage_numero (telephone_hmac, motif, fin_le) VALUES (@h, 'autre', now() + interval '1 day')", Tel(h)));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO blocage_numero (telephone_hmac, motif, debut_le, fin_le) VALUES (@h, 'cloture', now(), now() - interval '1 day')", Tel(h)));
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO blocage_numero (telephone_hmac, motif, fin_le) VALUES (@h, 'cloture', now() + interval '1 day')", ("h", Octets(8))));
        // « illisible » n'est jamais compté : refusé par la table des refus comptés
        Assert.Throws<PostgresException>(() => Base.Executer("INSERT INTO refus_compte (telephone_hmac, motif) VALUES (@h, 'illisible')", Tel(h)));
        Base.Executer("INSERT INTO refus_compte (telephone_hmac, motif) VALUES (@h, 'expiree')", Tel(h));
        Base.Executer("DELETE FROM refus_compte WHERE telephone_hmac = @h", Tel(h));
    }

    [FactBase]
    public void Le_role_applicatif_lit_et_ecrit_mais_ne_definit_rien()
    {
        using var cx = new NpgsqlConnection(Base.ConnexionApplicative);
        cx.Open();
        using (var qui = new NpgsqlCommand("SELECT current_user", cx)) Assert.Equal("qarib_patient_app", (string)qui.ExecuteScalar()!);
        var h = Octets(32);
        using (var ecrire = new NpgsqlCommand("INSERT INTO blocage_numero (telephone_hmac, motif, fin_le) VALUES (@h, 'cloture', now() + interval '1 day')", cx))
        {
            ecrire.Parameters.AddWithValue("h", h);
            Assert.Equal(1, ecrire.ExecuteNonQuery());
        }
        using (var supprimer = new NpgsqlCommand("DELETE FROM blocage_numero WHERE telephone_hmac = @h", cx))
        {
            supprimer.Parameters.AddWithValue("h", h);
            Assert.Equal(1, supprimer.ExecuteNonQuery());
        }
        foreach (var ddl in new[] { "CREATE TABLE intrus (x int)", "DROP TABLE blocage_numero", "ALTER TABLE compte ADD COLUMN x int", "TRUNCATE compte", "CREATE INDEX x ON compte (prenom)", "DROP ROLE qarib_patient_app" })
        {
            using var c = new NpgsqlCommand(ddl, cx);
            var e = Assert.Throws<PostgresException>(() => c.ExecuteNonQuery());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, e.SqlState);
        }
        // Le rôle est commun au serveur PostgreSQL : sa connexion est posée par l'administrateur à l'installation (hors dépôt), donc
        // on vérifie la règle dans les scripts (jamais de LOGIN ni de mot de passe), pas l'état du serveur local (2026-12-05)
        var scripts = File.ReadAllText(Script001) + File.ReadAllText(Path.Combine(Chemins.DossierPatient(), "..", "..", "init", "qarib", "01_schema_patient.sql"));
        Assert.Contains("CREATE ROLE qarib_patient_app NOLOGIN", scripts);
        Assert.DoesNotMatch(@"(?i)ALTER\s+ROLE\s+qarib_patient_app\s+[^;]*\bLOGIN\b|\bPASSWORD\s+'", scripts);
        Assert.False(Base.Scalaire<bool>("SELECT rolsuper OR rolcreatedb OR rolcreaterole FROM pg_roles WHERE rolname = 'qarib_patient_app'"));
    }

    [FactBase]
    public void Le_role_applicatif_ne_possede_aucun_objet()
    {
        Assert.Equal(0L, Base.Scalaire<long>("SELECT count(*) FROM pg_class c JOIN pg_roles r ON r.oid = c.relowner WHERE r.rolname = 'qarib_patient_app'"));
    }

    [Fact]
    public void L_init_est_la_suite_des_scripts_001_003_004_005_006_007_008_et_009()
    {
        // L'init du service patient est la suite des scripts, dans l'ordre (à régénérer à chaque nouveau script ; 002 réservé au lot Z)
        var init = File.ReadAllText(Path.Combine(Chemins.DossierPatient(), "..", "..", "init", "qarib", "01_schema_patient.sql"));
        Assert.Equal(File.ReadAllText(Script001) + "\n" + File.ReadAllText(Path.Combine(Chemins.DossierPatient(), "003_ordonnances_relais.sql")) + "\n"
            + File.ReadAllText(Path.Combine(Chemins.DossierPatient(), "004_reservations_non_retirees.sql")) + "\n"
            + File.ReadAllText(Path.Combine(Chemins.DossierPatient(), "005_limites_envoi.sql"))
            + "\n" + File.ReadAllText(Path.Combine(Chemins.DossierPatient(), "006_interrupteur_envois.sql"))
            + "\n" + File.ReadAllText(Path.Combine(Chemins.DossierPatient(), "007_demandes_tracodex.sql"))
            + "\n" + File.ReadAllText(Path.Combine(Chemins.DossierPatient(), "008_consentements_empreinte_texte.sql"))
            + "\n" + File.ReadAllText(Path.Combine(Chemins.DossierPatient(), "009_carnet_operations.sql")), init);
    }

    [Fact]
    public void Le_script_ne_contient_ni_mot_de_passe_ni_connexion_ni_nom_prive()
    {
        var texte = File.ReadAllText(Script001);
        // Hors commentaires : aucune instruction PASSWORD, aucun rôle avec connexion
        var code = string.Join(Environment.NewLine, texte.ReplaceLineEndings().Split(Environment.NewLine).Where(l => !l.TrimStart().StartsWith("--", StringComparison.Ordinal)));
        Assert.DoesNotContain("PASSWORD", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("LOGIN", code.Replace("NOLOGIN", ""), StringComparison.Ordinal);
        Assert.Contains("NOLOGIN", code);
        Assert.DoesNotContain("pharmacie_dev", texte);
        Assert.DoesNotContain("pharmacie_test", texte);
    }

    [FactBase]
    public void Init_et_scripts_donnent_la_meme_structure()
    {
        using var viaInit = BaseJetable.Creer(Path.Combine(Chemins.DossierPatient(), "..", "..", "init", "qarib", "01_schema_patient.sql"));
        const string signature = "SELECT string_agg(table_name || '.' || column_name || ':' || data_type || ':' || is_nullable, ',' ORDER BY table_name, column_name) FROM information_schema.columns WHERE table_schema = 'public'";
        Assert.Equal(Base.Scalaire<string>(signature), viaInit.Scalaire<string>(signature));
        const string index = "SELECT string_agg(indexname, ',' ORDER BY indexname) FROM pg_indexes WHERE schemaname = 'public'";
        Assert.Equal(Base.Scalaire<string>(index), viaInit.Scalaire<string>(index));
    }

    [FactBase]
    public void Le_retour_arriere_supprime_les_tables_et_se_rejoue()
    {
        using var b = BaseJetable.Creer(Script001);
        var retour = Path.Combine(Chemins.DossierPatient(), "retour", "001_schema_patient_retour.sql");
        b.Passer(retour);
        foreach (var t in Tables)
            Assert.Equal(0L, b.Scalaire<long>("SELECT count(*) FROM information_schema.tables WHERE table_schema = 'public' AND table_name = @t", ("t", t)));
        b.Passer(retour);        // rejouable
        b.Passer(Script001);     // et le script repasse après le retour
        Assert.Equal(1L, b.Scalaire<long>("SELECT count(*) FROM information_schema.tables WHERE table_name = 'compte'"));
    }
}
