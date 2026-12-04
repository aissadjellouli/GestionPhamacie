using Microsoft.Extensions.Logging;
using Npgsql;
using Pharma.Cloud.Api.Conservation;
using BaseCentraleJetable = Pharma.Cloud.Tests.DescendantsMutuV1Tests.BaseCentraleJetable;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Conservation au central : journaux chaînés et lots bruts (script central 070), tables miroir et compléments (script central 071) :
/// service d'arrière-plan PurgeConservation, commandes --purge-journaux, --purger-journaux, --purge-miroir, --purger-miroir et --purger-lots
/// (verrou consultatif partagé avec le service), REINDEX des index BRIN par le rôle de l'API, tests SQL des scripts sur une base centrale jetable.
/// </summary>
public class PurgeConservationTests
{
    private const string Injoignable = "Host=127.0.0.1;Port=1;Database=inexistante;Username=personne;Password=x;Timeout=2;Pooling=false";

    [Fact]
    public void Delais_24_heures_apres_un_succes_une_heure_apres_un_echec()
    {
        Assert.Equal(TimeSpan.FromHours(24), PurgeConservation.ProchainDelai(true));
        Assert.Equal(TimeSpan.FromHours(1), PurgeConservation.ProchainDelai(false));
        Assert.InRange(PurgeConservation.TailleLot, 1, 1_000_000);
        Assert.InRange(PurgeConservation.TailleLotMiroir, 1, 1_000_000);
        Assert.Equal(3, PurgeConservation.IndexBrinJournaux.Length);
    }

    [Fact]
    public async Task Base_injoignable_trois_echecs_journalises_jamais_leves()
    {
        await using var db = NpgsqlDataSource.Create(Injoignable);
        var journal = new JournalMemoire();
        Assert.Null(await PurgeConservation.ExecuterAsync(db, journal, CancellationToken.None));
        Assert.Contains(journal.Messages, m => m.Niveau == LogLevel.Warning && m.Texte.Contains("lots bruts impossible", StringComparison.Ordinal));
        Assert.Contains(journal.Messages, m => m.Niveau == LogLevel.Warning && m.Texte.Contains("journaux impossible", StringComparison.Ordinal));
        Assert.Contains(journal.Messages, m => m.Niveau == LogLevel.Warning && m.Texte.Contains("tables miroir impossible", StringComparison.Ordinal));
        await Assert.ThrowsAnyAsync<NpgsqlException>(() => ConservationAdministration.PurgerLotsAsync(db, false));
    }

    [Fact]
    public async Task Service_demarre_sans_attendre_et_s_arrete_proprement()
    {
        await using var db = NpgsqlDataSource.Create(Injoignable);
        using var service = new PurgeConservation(db, new JournalMemoire<PurgeConservation>());
        var debut = DateTime.UtcNow;
        await service.StartAsync(CancellationToken.None);
        Assert.True(DateTime.UtcNow - debut < TimeSpan.FromSeconds(2), "le démarrage de l'hôte n'attend pas la purge");
        await service.StopAsync(CancellationToken.None);
    }

    [Fact]
    public async Task Fonction_de_purge_inconnue_refusee_et_commande_mal_formee()
    {
        await using var db = NpgsqlDataSource.Create(Injoignable);
        await Assert.ThrowsAsync<ArgumentException>(() => PurgeConservation.PurgerJournauxAsync(db, "cloud_autre; DROP", 10, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => PurgeConservation.PurgerMiroirAsync(db, "cloud_purger_journaux_lot", 10, CancellationToken.None));
        await Assert.ThrowsAsync<ArgumentException>(() => ConservationAdministration.ExecuterAsync(db, ["--purge-journaux", "oui"], new StringWriter()));
        await Assert.ThrowsAsync<ArgumentException>(() => ConservationAdministration.ExecuterAsync(db, ["--purge-miroir"], new StringWriter()));
        Assert.True(ConservationAdministration.Concerne("--purger-journaux") && ConservationAdministration.Concerne("--purger-miroir")
                    && !ConservationAdministration.Concerne("--purger-lots"));
        Assert.Contains("--purge-journaux", Pharma.Cloud.Api.ConsoleAdministration.Commandes);
        Assert.Contains("--purge-miroir", Pharma.Cloud.Api.ConsoleAdministration.Commandes);
        Assert.Contains("--purger-lots", Pharma.Cloud.Api.ConsoleAdministration.Commandes);
    }

    [FactBaseCentrale]
    public async Task Verrous_fermes_par_defaut_puis_purge_a_la_main_par_la_console()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;

        // Service : verrous fermés, rien n'est fait, passage réussi
        var journal = new JournalMemoire();
        var r = await PurgeConservation.ExecuterAsync(db, journal, ct);
        Assert.NotNull(r);
        Assert.Equal("ferme", r.Lots.Statut);
        Assert.Equal("ferme", r.Journaux.Statut);
        Assert.Equal(0, r.Journaux.Lots);
        Assert.Equal("ferme", r.Miroir.Statut);
        Assert.False(r.IndexReconstruits);
        Assert.Contains(journal.Messages, m => m.Niveau == LogLevel.Information && m.Texte.Contains("journaux ferme", StringComparison.Ordinal));

        // Données : une officine et 3 lignes d'audit datées avant la limite de conservation, 1 après (écrites par le propriétaire)
        var officine = Guid.NewGuid();
        await using (var cx = await db.OpenConnectionAsync(ct))
        {
            await using var lot = new NpgsqlBatch(cx);
            foreach (var sql in new[]
                     {
                         "INSERT INTO officine (id, libelle) VALUES ($1, 'Essai conservation')",
                         "SELECT set_config('app.officine_id', $1::text, false)",
                         """
                         INSERT INTO journal_audit (officine_id, id, sync_epoque, sync_numero, action, cree_le)
                         SELECT $1, k, 1, k, 'essai', CASE WHEN k = 4 THEN now() ELSE cloud_journal_conservation_limite() - make_interval(days => 10 - k) END
                         FROM generate_series(1, 4) k
                         """,
                         "SELECT set_config('app.officine_id', '', false) WHERE $1 IS NOT NULL"
                     })
            {
                var c = new NpgsqlBatchCommand(sql);
                c.Parameters.AddWithValue(officine);
                lot.BatchCommands.Add(c);
            }
            await lot.ExecuteNonQueryAsync(ct);
        }

        // Console : fermé → rien ; simulation → 3 lignes ; ouverture ; purge → 3 lignes, une ligne au journal de sécurité
        var sortie = new StringWriter();
        Assert.Equal(0, await ConservationAdministration.ExecuterAsync(db, ["--purger-journaux"], sortie, ct));
        Assert.Contains("fermée (défaut)", sortie.ToString());
        sortie = new StringWriter();
        Assert.Equal(0, await ConservationAdministration.ExecuterAsync(db, ["--purger-journaux", "--simulation"], sortie, ct));
        Assert.Contains($"{officine}  journal_audit : 3 ligne(s)", sortie.ToString());
        Assert.Contains("SIMULATION : 3 ligne(s) seraient purgées", sortie.ToString());
        sortie = new StringWriter();
        Assert.Equal(0, await ConservationAdministration.ExecuterAsync(db, ["--purge-journaux", "activer"], sortie, ct));
        Assert.Contains("OUVERTE", sortie.ToString());
        sortie = new StringWriter();
        Assert.Equal(0, await ConservationAdministration.ExecuterAsync(db, ["--purger-journaux"], sortie, ct));
        Assert.Contains($"{officine}  journal_audit : 3 ligne(s) purgée(s)", sortie.ToString());
        Assert.Contains("3 ligne(s) purgée(s) en 1 lot(s)", sortie.ToString());
        await using (var cmd = db.CreateCommand("""
            SELECT (SELECT count(*) FROM journal_securite WHERE officine_id = $1 AND evenement = 'journal_purge' AND detail LIKE 'journal_audit : 3 ligne(s) purgée(s)%')
                 + (SELECT count(*) FROM journal_securite WHERE evenement = 'reglage_purge_journaux')
            """))
        {
            cmd.Parameters.AddWithValue(officine);
            Assert.Equal(2L, await cmd.ExecuteScalarAsync(ct));
        }
        // Rejouée : plus rien
        sortie = new StringWriter();
        Assert.Equal(0, await ConservationAdministration.ExecuterAsync(db, ["--purger-journaux"], sortie, ct));
        Assert.Contains("0 ligne(s) purgée(s) en 0 lot(s)", sortie.ToString());

        // Service, verrous ouverts : lots bruts « ok » ; journaux en janvier seulement
        await using (var cmd = db.CreateCommand("SELECT cloud_regler_purge(true)")) await cmd.ExecuteNonQueryAsync(ct);
        r = await PurgeConservation.ExecuterAsync(db, journal, ct);
        Assert.NotNull(r);
        Assert.Equal("ok", r.Lots.Statut);
        await using (var cmd = db.CreateCommand("SELECT cloud_journal_purge_periode()"))
            Assert.Equal((bool)(await cmd.ExecuteScalarAsync(ct))! ? "termine" : "hors_periode", r.Journaux.Statut);
        Assert.Equal("ferme", r.Miroir.Statut);

        // Droits : l'API centrale ne reçoit que les deux purges automatiques
        await using (var cmd = db.CreateCommand("""
            SELECT has_function_privilege('pharma_cloud_api', 'cloud_purger_journaux_auto(integer)', 'EXECUTE')
               AND has_function_privilege('pharma_cloud_api', 'cloud_purger_lots_auto()', 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', 'cloud_purger_journaux_lot(integer)', 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', 'cloud_regler_purge_journaux(boolean)', 'EXECUTE')
               AND NOT has_table_privilege('pharma_cloud_api', 'cloud_journal_ancre', 'SELECT')
            """))
            Assert.Equal(true, await cmd.ExecuteScalarAsync(ct));
    }

    [FactBaseCentrale]
    public async Task Tables_miroir_verrou_ferme_simulation_puis_purge_a_la_main_par_la_console()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;

        // Une officine : 3 connexions d'employé datées avant la limite, 1 après ; une vente ancienne et sa ligne (propriétaire)
        var officine = Guid.NewGuid();
        await using (var cx = await db.OpenConnectionAsync(ct))
        {
            await using var lot = new NpgsqlBatch(cx);
            foreach (var sql in new[]
                     {
                         "INSERT INTO officine (id, libelle) VALUES ($1, 'Essai conservation miroir')",
                         "SELECT set_config('app.officine_id', $1::text, false)",
                         """
                         INSERT INTO connexion_employe (officine_id, id, sync_epoque, sync_numero, cree_le)
                         SELECT $1, k, 1, k, CASE WHEN k = 4 THEN now() ELSE cloud_journal_conservation_limite() - make_interval(days => 10 - k) END
                         FROM generate_series(1, 4) k
                         """,
                         "INSERT INTO vente (officine_id, id, sync_epoque, sync_numero, numero, statut, date_vente) VALUES ($1, 1, 1, 10, 'T-000001', 'validee', cloud_journal_conservation_limite() - interval '2 years')",
                         "INSERT INTO ligne_vente (officine_id, id, sync_epoque, sync_numero, vente_id, quantite) VALUES ($1, 1, 1, 11, 1, 1)",
                         "SELECT set_config('app.officine_id', '', false) WHERE $1 IS NOT NULL"
                     })
            {
                var c = new NpgsqlBatchCommand(sql);
                c.Parameters.AddWithValue(officine);
                lot.BatchCommands.Add(c);
            }
            await lot.ExecuteNonQueryAsync(ct);
        }

        // Fermé → rien ; simulation → 3 connexions, 1 vente (2 lignes avec sa ligne) ; ouverture ; purge → tout, journal de sécurité
        var sortie = new StringWriter();
        Assert.Equal(0, await ConservationAdministration.ExecuterAsync(db, ["--purger-miroir"], sortie, ct));
        Assert.Contains("fermée (défaut)", sortie.ToString());
        sortie = new StringWriter();
        Assert.Equal(0, await ConservationAdministration.ExecuterAsync(db, ["--purger-miroir", "--simulation"], sortie, ct));
        Assert.Contains($"{officine}  connexion_employe : 3 fiche(s), 3 ligne(s)", sortie.ToString());
        Assert.Contains($"{officine}  vente : 1 fiche(s), 2 ligne(s)", sortie.ToString());
        Assert.Contains("SIMULATION : 4 fiche(s) (5 ligne(s)) seraient purgées", sortie.ToString());
        sortie = new StringWriter();
        Assert.Equal(0, await ConservationAdministration.ExecuterAsync(db, ["--purge-miroir", "activer"], sortie, ct));
        Assert.Contains("OUVERTE", sortie.ToString());
        // Purge déjà en cours ailleurs (verrou consultatif tenu par une autre connexion) : rien ici
        await using (var autre = await db.OpenConnectionAsync(ct))
        {
            await using (var v = new NpgsqlCommand("SELECT pg_advisory_lock(hashtextextended('cloud_miroir_conservation', 0))", autre)) await v.ExecuteNonQueryAsync(ct);
            sortie = new StringWriter();
            Assert.Equal(0, await ConservationAdministration.ExecuterAsync(db, ["--purger-miroir"], sortie, ct));
            Assert.Contains("déjà en cours", sortie.ToString());
            await using var liberer = new NpgsqlCommand("SELECT pg_advisory_unlock_all()", autre);
            await liberer.ExecuteNonQueryAsync(ct);
        }
        sortie = new StringWriter();
        Assert.Equal(0, await ConservationAdministration.ExecuterAsync(db, ["--purger-miroir"], sortie, ct));
        Assert.Contains($"{officine}  vente : 1 fiche(s), 2 ligne(s) purgée(s)", sortie.ToString());
        Assert.Contains($"{officine}  connexion_employe : 3 fiche(s), 3 ligne(s) purgée(s)", sortie.ToString());
        Assert.Contains("4 fiche(s) (5 ligne(s)) purgée(s)", sortie.ToString());
        await using (var cmd = db.CreateCommand("""
            SELECT (SELECT count(*) FROM journal_securite WHERE officine_id = $1 AND evenement = 'miroir_purge')
                 + (SELECT count(*) FROM journal_securite WHERE evenement = 'reglage_purge_miroir')
            """))
        {
            cmd.Parameters.AddWithValue(officine);
            Assert.Equal(3L, await cmd.ExecuteScalarAsync(ct));
        }
        // Rejouée : passe déjà faite pour cette limite, plus rien
        sortie = new StringWriter();
        Assert.Equal(0, await ConservationAdministration.ExecuterAsync(db, ["--purger-miroir"], sortie, ct));
        Assert.Contains("0 fiche(s) (0 ligne(s)) purgée(s)", sortie.ToString());

        // Service : tables miroir en janvier seulement ; droits de l'API
        var r = await PurgeConservation.ExecuterAsync(db, new JournalMemoire(), ct);
        Assert.NotNull(r);
        await using (var cmd = db.CreateCommand("SELECT cloud_journal_purge_periode()"))
            Assert.Equal((bool)(await cmd.ExecuteScalarAsync(ct))! ? "termine" : "hors_periode", r.Miroir.Statut);
        await using (var cmd = db.CreateCommand("""
            SELECT has_function_privilege('pharma_cloud_api', 'cloud_purger_miroir_auto(integer)', 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', 'cloud_purger_miroir_lot(integer)', 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', 'cloud_regler_purge_miroir(boolean)', 'EXECUTE')
               AND NOT has_table_privilege('pharma_cloud_api', 'cloud_miroir_ancre', 'SELECT')
            """))
            Assert.Equal(true, await cmd.ExecuteScalarAsync(ct));
    }

    [FactBaseCentrale]
    public async Task Purger_lots_a_la_console_prend_le_verrou_du_service_et_reindex_brin_par_le_role_de_l_api()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var ct = CancellationToken.None;

        // Effacement désactivé : « ferme » ; simulation possible sans verrou
        Assert.Equal("ferme", (await ConservationAdministration.PurgerLotsAsync(db, false, ct)).Statut);
        Assert.Equal("ok", (await ConservationAdministration.PurgerLotsAsync(db, true, ct)).Statut);
        await using (var cmd = db.CreateCommand("SELECT cloud_regler_purge(true)")) await cmd.ExecuteNonQueryAsync(ct);
        // Verrou consultatif du service tenu par une autre connexion : la console et le service s'effacent
        await using (var autre = await db.OpenConnectionAsync(ct))
        {
            await using (var v = new NpgsqlCommand($"SELECT pg_advisory_lock(hashtextextended('{ConservationAdministration.VerrouLots}', 0))", autre))
                await v.ExecuteNonQueryAsync(ct);
            Assert.Equal("deja_en_cours", (await ConservationAdministration.PurgerLotsAsync(db, false, ct)).Statut);
            Assert.Equal("deja_en_cours", (await PurgeConservation.PurgerLotsAsync(db, ct)).Statut);
            await using var liberer = new NpgsqlCommand("SELECT pg_advisory_unlock_all()", autre);
            await liberer.ExecuteNonQueryAsync(ct);
        }
        Assert.Equal("ok", (await ConservationAdministration.PurgerLotsAsync(db, false, ct)).Statut);

        // REINDEX CONCURRENTLY des trois index BRIN par le rôle de l'API (droit MAINTAIN du script 071), hors transaction
        await using (var cx = await db.OpenConnectionAsync(ct))
        {
            await using (var role = new NpgsqlCommand("SET ROLE pharma_cloud_api", cx)) await role.ExecuteNonQueryAsync(ct);
            await PurgeConservation.ReconstruireIndexBrinAsync(cx, ct);
            await using var refus = new NpgsqlCommand("REINDEX INDEX CONCURRENTLY public.ix_conservation_ligne_vente_vente", cx);
            var e = await Assert.ThrowsAsync<PostgresException>(() => refus.ExecuteNonQueryAsync(ct));
            Assert.Equal("42501", e.SqlState);   // droit MAINTAIN sur les journaux seulement
            await using var retour = new NpgsqlCommand("RESET ROLE", cx);
            await retour.ExecuteNonQueryAsync(ct);
        }
        await using (var cmd = db.CreateCommand("""
            SELECT count(*) FROM pg_index x JOIN pg_class c ON c.oid = x.indexrelid
            WHERE c.relname IN ('ix_journal_vente_conservation', 'ix_journal_registre_psychotrope_conservation', 'ix_journal_audit_conservation') AND x.indisvalid
            """))
            Assert.Equal(3L, await cmd.ExecuteScalarAsync(ct));
    }

    [FactBaseCentrale]
    public void Tests_sql_des_scripts_070_071_et_073_et_du_027_sur_une_base_jetable()
    {
        // Transaction annulée : chaque fichier finit par « tous réussis » ou psql échoue (ON_ERROR_STOP)
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        foreach (var t in new[] { "070_conservation_journaux_chaines_tests.sql", "071_conservation_tables_miroir_tests.sql",
                     "073_conservation_paiements_remises_ruptures_registre_tests.sql", "027_depart_effacement_elements_techniques_tests.sql",
                     "012_verification_integrite_central_tests.sql", "023_integrite_verification_branches_tests.sql" })
            base_.Rejouer(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "tests", t));
    }

    private class JournalMemoire : ILogger
    {
        public List<(LogLevel Niveau, string Texte)> Messages { get; } = [];
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Messages.Add((logLevel, formatter(state, exception)));
    }

    private sealed class JournalMemoire<T> : JournalMemoire, ILogger<T>;
}
