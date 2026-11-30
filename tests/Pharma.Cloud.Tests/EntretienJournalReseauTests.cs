using Microsoft.Extensions.Logging;
using Npgsql;
using Pharma.Cloud.Api.Reseau;
using BaseCentraleJetable = Pharma.Cloud.Tests.DescendantsMutuV1Tests.BaseCentraleJetable;

namespace Pharma.Cloud.Tests;

/// <summary>Entretien quotidien du journal des consultations du réseau (script central 069) par le service d'arrière-plan de l'API centrale.</summary>
public class EntretienJournalReseauTests
{
    [Fact]
    public void Delais_24_heures_apres_un_succes_une_heure_apres_un_echec()
    {
        Assert.Equal(TimeSpan.FromHours(24), EntretienJournalReseau.ProchainDelai(true));
        Assert.Equal(TimeSpan.FromHours(1), EntretienJournalReseau.ProchainDelai(false));
    }

    [Fact]
    public async Task Base_injoignable_echec_journalise_jamais_leve()
    {
        await using var db = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=inexistante;Username=personne;Password=x;Timeout=2;Pooling=false");
        var journal = new JournalMemoire();
        Assert.Null(await EntretienJournalReseau.ExecuterAsync(db, journal, CancellationToken.None));
        Assert.Contains(journal.Messages, m => m.Niveau == LogLevel.Warning && m.Texte.Contains("entretien impossible", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Service_demarre_sans_attendre_et_s_arrete_proprement()
    {
        await using var db = NpgsqlDataSource.Create("Host=127.0.0.1;Port=1;Database=inexistante;Username=personne;Password=x;Timeout=2;Pooling=false");
        using var service = new EntretienJournalReseau(db, new JournalMemoire<EntretienJournalReseau>());
        var debut = DateTime.UtcNow;
        await service.StartAsync(CancellationToken.None);
        Assert.True(DateTime.UtcNow - debut < TimeSpan.FromSeconds(2), "le démarrage de l'hôte n'attend pas l'entretien");
        await service.StopAsync(CancellationToken.None);
    }

    [FactBaseCentrale]
    public async Task Entretien_sur_une_base_jetable_partitions_des_7_prochains_jours_et_journal()
    {
        using var base_ = BaseCentraleJetable.Creer();
        Assert.NotNull(base_);
        await using var db = NpgsqlDataSource.Create(base_.Connexion);
        var journal = new JournalMemoire();
        var r = await EntretienJournalReseau.ExecuterAsync(db, journal, CancellationToken.None);
        Assert.NotNull(r);
        Assert.Equal("ok", r.Statut);
        Assert.Equal(0, r.PartitionsSupprimees);
        Assert.Contains(journal.Messages, m => m.Niveau == LogLevel.Information && m.Texte.Contains("entretien ok", StringComparison.Ordinal));
        await using (var cmd = db.CreateCommand("""
            SELECT count(*) FROM generate_series(0, 7) k
            WHERE to_regclass('public.reseau_consultation_detail_j' || to_char((now() AT TIME ZONE 'Africa/Algiers')::date + k, 'YYYYMMDD')) IS NOT NULL
            """))
            Assert.Equal(8L, await cmd.ExecuteScalarAsync());
        // Rejoué : rien de plus à créer
        var r2 = await EntretienJournalReseau.ExecuterAsync(db, journal, CancellationToken.None);
        Assert.NotNull(r2);
        Assert.Equal(0, r2.PartitionsCreees);
        // L'API centrale (pharma_cloud_api) a le droit de lancer l'entretien, et seulement lui parmi les fonctions du journal
        await using (var cmd = db.CreateCommand("""
            SELECT has_function_privilege('pharma_cloud_api', 'cloud_reseau_journal_entretenir()', 'EXECUTE')
               AND NOT has_function_privilege('pharma_cloud_api', 'cloud_reseau_journal_resumer(date)', 'EXECUTE')
               AND NOT has_table_privilege('pharma_cloud_api', 'reseau_consultation_detail', 'SELECT')
            """))
            Assert.Equal(true, await cmd.ExecuteScalarAsync());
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
