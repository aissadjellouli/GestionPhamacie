using Npgsql;
using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Infrastructure.Lecture;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Lot 6 H2-6 (script 237) sur une vraie base : état relevé (jamais par-dessus une reprise faite) ; reprise en une transaction (fiche créée
/// ou fiche du même nom et de la même wilaya reprise, solde d'ouverture « reprise » compté dans le solde, historique en lecture, journal) ;
/// une seule reprise ; notée au central une fois ; historique paginé.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class RepriseLegereSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    [FactSql]
    public async Task Reprise_ecrite_une_fois_avec_soldes_d_ouverture_et_historique_en_lecture()
    {
        var sql = new RepriseLegereSql(copie.Source);
        var u = await copie.Donnees.UtilisateurAsync("Amina Benali");
        var w = await copie.Donnees.LireAsync<string>("SELECT min(code) FROM wilaya");
        var nomExistant = "Pharmacie Reprise " + Donnees.Suivant();
        var existant = await copie.Donnees.InsererAsync("INSERT INTO confrere (nom, wilaya_code, cree_par) VALUES (@n, @w, @u) RETURNING id",
            ("n", nomExistant), ("w", w), ("u", u));

        await sql.NoterEtatAsync(RegleRepriseLegere.Disponible, 2, 3);
        Assert.Equal((RegleRepriseLegere.Disponible, 2, 3, false), ((await sql.LireAsync()).Etat, (await sql.LireAsync()).Confreres, (await sql.LireAsync()).Lignes,
            (await sql.LireAsync()).NoteeCentral));

        // Revue du 2026-12-13 : une fiche du même nom déjà reliée à une AUTRE officine du central ne reçoit jamais le solde d'une officine reprise
        var nomRelie = "Pharmacie Reliee " + Donnees.Suivant();
        var relieeAilleurs = await copie.Donnees.InsererAsync(
            "INSERT INTO confrere (nom, wilaya_code, cree_par, officine_reseau, equipe_tracodex) VALUES (@n, @w, @u, @o, true) RETURNING id",
            ("n", nomRelie), ("w", w), ("u", u), ("o", Guid.NewGuid()));

        Guid a = Guid.NewGuid(), b = Guid.NewGuid(), h1 = Guid.NewGuid(), h2 = Guid.NewGuid(), r = Guid.NewGuid();
        var nomNouveau = "Pharmacie Nouvelle " + Donnees.Suivant();
        var nomHomonyme = "Pharmacie Homonyme " + Donnees.Suivant();
        var reprise = new RepriseCentrale("ok",
            [new(a, " " + nomExistant.ToUpperInvariant() + " ", "021", w, "Commune", "acceptee", 200m),
             new(b, nomNouveau, new string('9', 40), "ZZ", null, "retiree", -50m),
             // Deux confrères homonymes (même nom, même wilaya) : deux fiches, deux soldes, jamais mélangés
             new(h1, nomHomonyme, null, w, null, "retiree", 70m),
             new(h2, nomHomonyme, null, w, null, "acceptee", -30m),
             new(r, nomRelie, null, w, null, "acceptee", 40m)],
            [new(Guid.NewGuid(), a, "echange", "donne", DateTime.UtcNow.AddDays(-2), "DEM-2026-00001", 500m, "confirme", null, null, "SPASFON (2)", null),
             new(Guid.NewGuid(), a, "reglement", "recu", DateTime.UtcNow.AddDays(-1), null, 100m, "annonce", "especes", "R1", null, null),
             new(Guid.NewGuid(), b, "echange", "donne", DateTime.UtcNow, null, 300m, "conteste", null, null, null, "prix")]);
        var journal = new JournalDansTransaction("legere_reprise", "legere_reprise", 1, new Dictionary<string, object?> { ["confreres"] = 2 }, "stock.echanger");
        Assert.Equal(4, await sql.AppliquerAsync(reprise, u, journal));

        // Nom et wilaya uniques : le second homonyme reçoit « (2) »
        Assert.Equal(2L, await copie.Donnees.LireAsync<long>("SELECT count(*) FROM confrere WHERE nom IN (@n, @n || ' (2)')", ("n", nomHomonyme)));
        Assert.Equal(70m, await copie.Donnees.LireAsync<decimal>(
            "SELECT echange_solde(id, now() + interval '1 minute') FROM confrere WHERE nom = @n", ("n", nomHomonyme)));
        Assert.Equal(-30m, await copie.Donnees.LireAsync<decimal>(
            "SELECT echange_solde(id, now() + interval '1 minute') FROM confrere WHERE officine_reseau = @o", ("o", h2)));
        Assert.Equal(0m, await copie.Donnees.LireAsync<decimal>("SELECT echange_solde(@c, now() + interval '1 minute')", ("c", relieeAilleurs)));
        Assert.Equal(nomRelie + " (2)", await copie.Donnees.LireAsync<string>("SELECT nom FROM confrere WHERE officine_reseau = @o", ("o", r)));
        Assert.Equal(40m, await copie.Donnees.LireAsync<decimal>(
            "SELECT echange_solde(id, now() + interval '1 minute') FROM confrere WHERE officine_reseau = @o", ("o", r)));

        var nouveau = await copie.Donnees.LireAsync<long>("SELECT id FROM confrere WHERE nom = @n", ("n", nomNouveau));
        Assert.Equal("vide", await copie.Donnees.LireAsync<string>("SELECT COALESCE(wilaya_code, 'vide') FROM confrere WHERE id = @c", ("c", nouveau)));   // wilaya inconnue
        Assert.Equal(30, (await copie.Donnees.LireAsync<string>("SELECT telephone FROM confrere WHERE id = @c", ("c", nouveau))).Length);
        Assert.Equal(200m, await copie.Donnees.LireAsync<decimal>("SELECT echange_solde(@c, now() + interval '1 minute')", ("c", existant)));
        Assert.Equal(-50m, await copie.Donnees.LireAsync<decimal>("SELECT echange_solde(@c, now() + interval '1 minute')", ("c", nouveau)));
        Assert.Equal(2L, await copie.Donnees.LireAsync<long>("SELECT count(*) FROM echange_reglement WHERE mode = 'reprise' AND confrere_id IN (@a, @b)",
            ("a", existant), ("b", nouveau)));
        Assert.Equal(1L, await copie.Donnees.LireAsync<long>("SELECT count(*) FROM journal_audit WHERE action = 'legere_reprise' AND utilisateur_id = @u", ("u", u)));

        var h = await sql.HistoriqueAsync(existant, new DemandePage(1, 10));
        Assert.Equal(2, h.Total);
        Assert.Equal("annonce", h.Lignes[0].Etat);
        Assert.Equal("SPASFON (2)", h.Lignes[1].Detail);
        await Assert.ThrowsAsync<PostgresException>(() => copie.Donnees.ExecuterAsync("DELETE FROM legere_historique"));

        var l = await sql.LireAsync();
        Assert.Equal((RegleRepriseLegere.Faite, 5, 3, false), (l.Etat, l.Confreres, l.Lignes, l.NoteeCentral));   // 5 confrères repris
        await sql.NoterEtatAsync(RegleRepriseLegere.Aucune, null, null);   // jamais par-dessus une reprise faite
        Assert.Equal(RegleRepriseLegere.Faite, (await sql.LireAsync()).Etat);
        await Assert.ThrowsAsync<RegleMetierException>(() => sql.AppliquerAsync(reprise, u, journal));
        await sql.NoterCentralAsync();
        Assert.True((await sql.LireAsync()).NoteeCentral);
    }
}
