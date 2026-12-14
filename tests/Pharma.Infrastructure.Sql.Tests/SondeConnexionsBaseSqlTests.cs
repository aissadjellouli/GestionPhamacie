using Npgsql;
using System.Reflection;
using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.SecondServeur;
using Pharma.Application.SecuriteBase;
using Pharma.Infrastructure.SecuriteBase;
using Xunit.Abstractions;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Script 241, sonde des connexions hors API, sur une vraie base : la connexion du pool de l'API qui lit pg_stat_activity ne doit jamais
/// être relevée « hors API » aux passages suivants (défaut constaté à l'essai réel du 2026-12-13 : la session qui lisait était retirée de la
/// liste, donc oubliée du registre, puis signalée au passage suivant).
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class SondeConnexionsBaseSqlTests(CopieSql copie, ITestOutputHelper sortie) : IClassFixture<CopieSql>
{
    [FactSql]
    public async Task Les_connexions_du_pool_de_l_API_ne_sont_jamais_relevees_hors_API()
    {
        sortie.WriteLine("Copie : " + copie.Nom);
        var chaine = new NpgsqlConnectionStringBuilder(OutilsPostgres.ChaineConnexion()) { Database = copie.Nom, MaxPoolSize = 3 }.ConnectionString;
        await using var sourceApi = RegistreSessionsApi.CreerSource(chaine);
        var depot = new SecuriteBaseSql(sourceApi);
        var sonde = new SurveillerConnexionsBase(depot, RegistreSessionsApi.Commun, new JournalMuet(),
            Muet<IAlertesTitulaire>.Creer(), new EtatSondeBase(), new HorlogeReelle());

        // Plusieurs passages, avec des connexions du pool prises en parallèle : chacune est tour à tour la session qui lit
        for (var i = 0; i < 6; i++)
        {
            await using (var c1 = await sourceApi.OpenConnectionAsync())
            await using (var c2 = await sourceApi.OpenConnectionAsync())
            {
                await sonde.ExecuterAsync();
            }
            await sonde.ExecuterAsync();
        }

        var relevees = await copie.Donnees.LireAsync<long>(
            "SELECT count(*) FROM connexion_base_externe WHERE application = @a", ("a", NomsApplicationBase.ApiEcart));
        Assert.Equal(0L, relevees);
    }

    [Fact]
    public void Registre_garde_une_session_ouverte_apres_le_debut_du_releve()
    {
        // Connexion ouverte par le pool entre le relevé de pg_stat_activity et l'oubli : absente du relevé mais bien ouverte, elle reste connue
        var t = new DateTime(2026, 12, 13, 10, 0, 0, DateTimeKind.Utc);
        var registre = new RegistreSessionsApi();
        registre.Noter(1, t.AddMinutes(-10));
        registre.Noter(2, t.AddSeconds(1));
        registre.Oublier(new HashSet<int>(), t.AddSeconds(-3));
        Assert.False(registre.Connue(1, t.AddMinutes(-10)));
        Assert.True(registre.Connue(2, t.AddSeconds(1)));
    }

    private sealed class HorlogeReelle : IHorloge
    {
        public DateTime MaintenantUtc => DateTime.UtcNow;
        public DateOnly Aujourdhui => DateOnly.FromDateTime(DateTime.Now);
    }

    private sealed class JournalMuet : IJournalSysteme
    {
        public Task EcrireAsync(string action, string? tableCible, IReadOnlyDictionary<string, object?> details, CancellationToken ct = default) =>
            Task.CompletedTask;
    }

    /// <summary>Double qui ne fait rien (méthodes asynchrones terminées tout de suite).</summary>
    public class Muet<T> : DispatchProxy where T : class
    {
        public static T Creer() => Create<T, Muet<T>>();

        protected override object? Invoke(MethodInfo? methode, object?[]? args) =>
            methode?.ReturnType == typeof(Task) ? Task.CompletedTask : null;
    }
}
