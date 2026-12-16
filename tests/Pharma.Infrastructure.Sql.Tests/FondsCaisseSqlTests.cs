using Pharma.Domain.Caisse;
using Pharma.Infrastructure.Caisse;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>Script 260 sur la vraie base : fond réglé par poste, ouverture avec le fond compté par coupure.</summary>
[Trait("Categorie", "Sql")]
public sealed class FondsCaisseSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private Donnees D => copie.Donnees;

    private static Pharma.Application.Commun.JournalDansTransaction Journal(long id) =>
        new("ouverture_caisse", "session_caisse", id, new Dictionary<string, object?> { ["fond"] = 2530m }, null);

    [FactSql]
    public async Task Fond_par_poste_regle_modifie_puis_retire()
    {
        var employe = await D.UtilisateurAsync();
        var poste = $"Caisse fond {Donnees.Suivant()}";
        var sql = new FondsCaisseSql(copie.Source);
        Assert.Null(await sql.FondPosteAsync(poste));
        await sql.ReglerAsync(poste, 3000m, employe);
        await sql.ReglerAsync(poste, 3500m, employe);
        Assert.Equal(3500m, await sql.FondPosteAsync(poste));
        Assert.Contains(await sql.ListerAsync(), f => f.Poste == poste && f.Fond == 3500m);
        await sql.ReglerAsync(poste, null, employe);
        Assert.Null(await sql.FondPosteAsync(poste));
    }

    [FactSql]
    public async Task Ouverture_comptee_par_coupure_session_et_detail_dans_la_meme_transaction()
    {
        var employe = await D.UtilisateurAsync();
        var poste = $"Caisse comptage {Donnees.Suivant()}";
        var sql = new FondsCaisseSql(copie.Source);
        var comptage = Comptage.Depuis(new Dictionary<string, decimal> { ["b1000"] = 2, ["p100"] = 5, ["autres"] = 30 });
        var id = await sql.OuvrirAsync(employe, poste, comptage.Total, comptage, Journal);
        Assert.Equal(2530m, await D.LireAsync<decimal>("SELECT fond_caisse FROM session_caisse WHERE id = @s", ("s", id)));
        var detail = await sql.ComptageOuvertureAsync(id);
        Assert.Equal(["b1000", "p100", "autres"], detail.Select(l => l.Coupure));
        Assert.Equal(2530m, detail.Sum(l => l.Montant));
        Assert.Contains(await sql.ListerAsync(), f => f.Poste == poste && f.Fond is null);
        // Deuxième ouverture sur le même poste : refusée, aucun comptage orphelin
        await Assert.ThrowsAsync<Pharma.Domain.Commun.RegleMetierException>(() => sql.OuvrirAsync(employe, poste, comptage.Total, comptage, Journal));
        Assert.Equal(3L, await D.LireAsync<long>(
            "SELECT count(*) FROM comptage_ouverture_caisse c JOIN session_caisse s ON s.id = c.session_id WHERE s.poste = @p", ("p", poste)));
        // Journal écrit avec l'ouverture, une seule fois (revue du 2026-12-16)
        Assert.Equal(1L, await D.LireAsync<long>(
            "SELECT count(*) FROM journal_audit WHERE action = 'ouverture_caisse' AND table_cible = 'session_caisse' AND enregistrement_id = @s", ("s", id)));
    }

    [FactSql]
    public async Task Ouverture_annulee_si_le_journal_echoue_aucune_caisse_ouverte()
    {
        var employe = await D.UtilisateurAsync();
        var poste = $"Caisse journal {Donnees.Suivant()}";
        var sql = new FondsCaisseSql(copie.Source);
        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            sql.OuvrirAsync(employe, poste, 3000m, null, _ => throw new InvalidOperationException("journal en échec")));
        Assert.Equal(0L, await D.LireAsync<long>("SELECT count(*) FROM session_caisse WHERE poste = @p", ("p", poste)));
        // Sans comptage : ouverture simple, journal compris
        var id = await sql.OuvrirAsync(employe, poste, 3000m, null, Journal);
        Assert.Equal(3000m, await D.LireAsync<decimal>("SELECT fond_caisse FROM session_caisse WHERE id = @s", ("s", id)));
        Assert.Empty(await sql.ComptageOuvertureAsync(id));
    }

    [FactSql]
    public async Task Versement_au_coffre_propose_laisse_le_fond_du_poste()
    {
        var employe = await D.UtilisateurAsync();
        var (poste, autre) = ($"Caisse coffre {Donnees.Suivant()}", $"Caisse coffre {Donnees.Suivant()}");
        await new FondsCaisseSql(copie.Source).ReglerAsync(poste, 3000m, employe);
        var general = await D.LireAsync<decimal>("SELECT fond_caisse_defaut FROM parametre_caisse WHERE id = 1");
        foreach (var p in new[] { poste, autre })
            await D.ExecuterAsync("""
                INSERT INTO session_caisse (utilisateur_id, poste, fond_caisse, fermee_le, montant_attendu, montant_compte, ecart)
                VALUES (@u, @p, 3000, now(), 20000, 20000, 0)
                """, ("u", employe), ("p", p));
        Assert.Equal(17000m, await D.LireAsync<decimal>("SELECT propose FROM v_caisse_a_verser WHERE poste = @p", ("p", poste)));
        Assert.Equal(Math.Max(20000m - general, 0), await D.LireAsync<decimal>("SELECT propose FROM v_caisse_a_verser WHERE poste = @p", ("p", autre)));
    }
}
