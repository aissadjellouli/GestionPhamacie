using Npgsql;
using Pharma.Application.Commun;
using Pharma.Application.SecondServeur;
using Pharma.Infrastructure.SecondServeur;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Rapport de bascule (script 189) : décision écrite comme à la promotion (DecisionsBasculeSql), sauts de compteurs, rapport créé une seule fois,
/// relu en liste paginée filtrée par période et en détail. Base jetable seulement, aucune promotion réelle.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class RapportsBasculeSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private static readonly DateTime T = new(2026, 11, 29, 12, 0, 0, DateTimeKind.Utc);

    private string Cnx() =>
        new NpgsqlConnectionStringBuilder(OutilsPostgres.ChaineConnexion()) { Database = copie.Nom, ApplicationName = "sql-test-rapport" }.ConnectionString;

    [FactSql]
    public async Task Rapport_cree_une_fois_apres_le_saut_relu_en_liste_filtree_et_en_detail()
    {
        await using var source = NpgsqlDataSource.Create(Cnx());
        // Promotion : première note puis timeline 2 (saut des compteurs, séquences R-, RC-, RG-, BS- comprises)
        await copie.Donnees.LireAsync<long>("SELECT count(*) FROM bascule_saut_promotion(1)");
        await copie.Donnees.LireAsync<long>("SELECT count(*) FROM bascule_saut_promotion(2)");
        var decision = new DecisionBascule(CasBascule.Promotion, "Promotion", T, 4, 3, 2, 0,
            [new RapportBascule("P1", false, T.AddSeconds(-10), T.AddSeconds(-110), true), new RapportBascule("P2", false, T.AddSeconds(-9), T.AddSeconds(-100), false)],
            new SondesBascule(false, false, T.AddSeconds(-120), T.AddSeconds(-115)), null, T.AddSeconds(-124), 1, "cas_1_injoignable_majorite");
        Assert.True(await new DecisionsBasculeSql(source).AjouterAsync(decision, 2));

        var depot = new RapportsBasculeSql(source);
        var rapport = await depot.CreerAsync(T, CasBascule.Promotion, 4, 3, 2);

        Assert.NotNull(rapport);
        Assert.Equal(T.AddSeconds(-120), rapport.PanneLeUtc);
        Assert.Equal(T, rapport.PromuLeUtc);
        Assert.Equal((4, 3, 2), (rapport.PostesConnus, rapport.PostesSignalants, rapport.SignalementsAuthentifies));
        Assert.Equal(4, rapport.EcartSecondes);   // dernière donnée 4 s avant la panne
        Assert.Contains(rapport.Sauts, s => s is { Compteur: "recu", Du: > 0 } && s.Au - s.Du + 1 == 1_000);
        Assert.Contains(rapport.Sauts, s => s.Compteur == "ticket" && s.Au - s.Du + 1 == 100_000);
        Assert.Contains(rapport.AFaire, a => a.Contains("F4"));

        // Un seul rapport par décision
        Assert.Null(await depot.CreerAsync(T, CasBascule.Promotion, 4, 3, 2));
        // Décision inconnue : aucun rapport
        Assert.Null(await depot.CreerAsync(T.AddDays(1), CasBascule.Promotion, 1, 1, 1));

        // Liste paginée, filtrée par période (jour de la promotion à l'heure d'Alger)
        var page = await depot.PageAsync(null, null, new DemandePage(1, 5));
        Assert.Equal(1, page.Total);
        Assert.Equal(rapport.Id, Assert.Single(page.Lignes).Id);
        Assert.Equal(1, (await depot.PageAsync(new DateOnly(2026, 11, 29), new DateOnly(2026, 11, 29), new DemandePage(1, 5))).Total);
        Assert.Equal(0, (await depot.PageAsync(new DateOnly(2026, 11, 30), null, new DemandePage(1, 5))).Total);
        Assert.Equal(0, (await depot.PageAsync(null, new DateOnly(2026, 11, 28), new DemandePage(1, 5))).Total);
        Assert.Equal(rapport.Id, (await depot.LireAsync(rapport.Id))!.Id);
        Assert.Null(await depot.LireAsync(-1));

        // Ajout seul
        await using var maj = copie.Verif.CreateCommand("UPDATE bascule_rapport SET cas = 'promotion'");
        await Assert.ThrowsAsync<PostgresException>(() => maj.ExecuteNonQueryAsync());
        await using var sup = copie.Verif.CreateCommand("DELETE FROM bascule_rapport");
        await Assert.ThrowsAsync<PostgresException>(() => sup.ExecuteNonQueryAsync());
    }
}
