using Npgsql;
using Pharma.Application.Commun;
using Pharma.Application.Vitrine;
using Pharma.Domain.Vitrine;
using Pharma.Infrastructure.Vitrine;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Tracodex Qarib (script 207) : aucune ligne au départ (rien n'est publié) ; semaine type réécrite (plages échangées acceptées en fin de
/// transaction, ligne inchangée non réécrite) ; fiche ; exception qui recouvre signalée sans rien enregistrer ; accord du titulaire, refusé
/// par la base pour un autre employé ; retrait ; journal écrit dans la même transaction.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class VitrineSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private static JournalDansTransaction J(string action) => new(action, "vitrine_publication", null, new Dictionary<string, object?>(), "vitrine.regler");

    [FactSql]
    public async Task Horaires_fiche_exceptions_accord_et_retrait()
    {
        var sql = new VitrineSql(copie.Source);
        var titulaire = await copie.Donnees.UtilisateurAsync();   // rôle de plus petit numéro : titulaire (rôle système)
        Assert.Equal(PublicationVitrine.Vide, await sql.LirePublicationAsync());
        Assert.Empty(await sql.LireHorairesAsync());

        await sql.EnregistrerHorairesAsync([new JourHoraire(7, [new PlageHoraire(480, 720), new PlageHoraire(900, 1140)])], "normal", titulaire, J("h1"));
        var avant = await DateAsync(7, 2);
        // Plages échangées entre la 1 et la 2 : état intermédiaire en chevauchement, accepté car contrôlé en fin de transaction
        await sql.EnregistrerHorairesAsync([new JourHoraire(7, [new PlageHoraire(480, 800), new PlageHoraire(900, 1140)]), new JourHoraire(1, [new PlageHoraire(0, 1440)])],
            "normal", titulaire, J("h2"));
        var h = await sql.LireHorairesAsync();
        Assert.Equal([1, 7], h.Select(j => j.Jour));
        Assert.Equal([new PlageHoraire(480, 800), new PlageHoraire(900, 1140)], h[1].Plages);
        Assert.Equal(avant, await DateAsync(7, 2));   // inchangée : pas réécrite, rien de plus au central
        Assert.Equal("normal", (await sql.LirePublicationAsync()).Feries);

        await sql.EnregistrerFicheAsync(RegleFichePublique.Verifier("Pharmacie Essai", "1 rue de l'Essai", "021000000", null), titulaire, J("f"));
        Assert.Equal("021000000", (await sql.LirePublicationAsync()).Fiche.Telephone1);

        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);
        var e = RegleExceptionVitrine.Verifier(aujourdhui, aujourdhui.AddDays(2), "horaires", [new PlageHoraire(480, 720)], "note locale", aujourdhui);
        var id = await sql.AjouterExceptionAsync(e, titulaire, J("e"));
        Assert.NotNull(id);
        Assert.Null(await sql.AjouterExceptionAsync(e with { Du = aujourdhui.AddDays(2), Au = aujourdhui.AddDays(3) }, titulaire, J("e2")));
        var lue = Assert.Single((await sql.ExceptionsAsync(true, aujourdhui, new DemandePage(1, 20))).Lignes);
        Assert.Equal([new PlageHoraire(480, 720)], lue.Plages);
        Assert.Equal("note locale", lue.Note);
        Assert.Empty((await sql.ExceptionsAsync(false, aujourdhui, new DemandePage(1, 20))).Lignes);

        // Accord : un employé non titulaire est refusé par la base (déclencheur), même si l'application était contournée
        var employe = await EmployeAsync();
        var refus = await Assert.ThrowsAsync<PostgresException>(() => sql.EnregistrerAccordAsync(1, new string('a', 64), employe, J("a0")));
        Assert.Equal("P0001", refus.SqlState);
        Assert.False((await sql.LirePublicationAsync()).Accord.Accord);
        await sql.EnregistrerAccordAsync(1, new string('a', 64), titulaire, J("vitrine_accord"));
        var a = (await sql.LirePublicationAsync()).Accord;
        Assert.Equal((true, 1, titulaire), (a.Accord, a.CharteVersion, a.AccordPar!.Value));
        Assert.True(await sql.RetirerAccordAsync(titulaire, J("vitrine_retrait")));
        Assert.False(await sql.RetirerAccordAsync(titulaire, J("vitrine_retrait")));
        Assert.NotNull((await sql.LirePublicationAsync()).Accord.RetraitLeUtc);
        Assert.True(await sql.RetirerExceptionAsync(id!.Value, titulaire, J("r")));
        Assert.False(await sql.RetirerExceptionAsync(id.Value, titulaire, J("r")));

        // Journal : une entrée par écriture réussie (les refus n'en écrivent pas)
        await using var cmd = copie.Verif.CreateCommand("SELECT count(*) FROM journal_audit WHERE action IN ('h1', 'h2', 'f', 'e', 'e2', 'a0', 'vitrine_accord', 'vitrine_retrait', 'r')");
        Assert.Equal(7L, await cmd.ExecuteScalarAsync());
    }

    private async Task<DateTime> DateAsync(int jour, int plage)
    {
        await using var cmd = copie.Verif.CreateCommand("SELECT modifie_le FROM vitrine_horaire WHERE jour = $1 AND plage = $2");
        cmd.Parameters.AddWithValue((short)jour);
        cmd.Parameters.AddWithValue((short)plage);
        return (DateTime)(await cmd.ExecuteScalarAsync())!;
    }

    private async Task<long> EmployeAsync()
    {
        await using var cmd = copie.Verif.CreateCommand("""
            INSERT INTO utilisateur (nom_complet, identifiant, mot_de_passe_hash, role_id)
            SELECT 'Vendeur Essai 207', 'vendeur207-' || substr(md5(random()::text), 1, 8), 'hash-essai', id FROM role WHERE NOT systeme ORDER BY id LIMIT 1
            RETURNING id
            """);
        return (long)(await cmd.ExecuteScalarAsync())!;
    }
}
