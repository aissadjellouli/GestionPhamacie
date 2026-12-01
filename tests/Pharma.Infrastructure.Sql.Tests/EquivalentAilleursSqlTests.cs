using Pharma.Application.Reseau;
using Pharma.Infrastructure.Lecture;
using Pharma.Infrastructure.Reseau;
using Pharma.Infrastructure.Securite;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// « Disponible ailleurs » malgré un équivalent en stock (script 202) sur une vraie base : stock VENDABLE seulement (lot bloqué ou périmé
/// jamais compté, même calcul que la vente), raison lue au journal d'audit par vendeur et par produit, nombre du jour, anomalie du contrôle
/// interne admise par la contrainte et regroupée sur sa clé.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class EquivalentAilleursSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private async Task<(long Rupture, long Equivalent)> ProduitsAsync()
    {
        var dci = await copie.Donnees.InsererAsync("INSERT INTO dci (nom) VALUES (@n) RETURNING id", ("n", $"DCI ESSAI 202 {Guid.NewGuid():N}"));
        var rupture = await copie.Donnees.ProduitAsync();
        var equivalent = await copie.Donnees.ProduitAsync();
        await using var cmd = copie.Source.CreateCommand("UPDATE produit SET dci_id = $1, dosage = '1 g', forme = 'comprimé' WHERE id = ANY($2)");
        cmd.Parameters.AddWithValue(dci);
        cmd.Parameters.AddWithValue(new[] { rupture, equivalent });
        await cmd.ExecuteNonQueryAsync();
        return (rupture, equivalent);
    }

    [FactSql]
    public async Task Equivalent_seulement_sur_du_stock_vendable()
    {
        var (rupture, equivalent) = await ProduitsAsync();
        var chercheur = new ChercheurEquivalent(new EquivalentsComptoirSql(copie.Source));
        Assert.Null(await chercheur.ExecuterAsync(rupture));
        await copie.Donnees.LotAsync(equivalent, 5, bloque: true);
        await copie.Donnees.LotAsync(equivalent, 7, peremption: DateOnly.FromDateTime(DateTime.Today.AddDays(-1)));
        Assert.Null(await chercheur.ExecuterAsync(rupture));   // lot bloqué et lot périmé : stock non vendable
        await copie.Donnees.LotAsync(equivalent, 3);
        var e = await chercheur.ExecuterAsync(rupture);
        Assert.Equal((equivalent, "1 g", "comprimé", 3), (e!.ProduitId, e.Dosage, e.Forme, e.Stock));
    }

    [FactSql]
    public async Task Liste_blanche_du_pharmacien_comptee_sur_du_stock_vendable_et_prioritaire()
    {
        var (rupture, exact) = await ProduitsAsync();
        var remplacant = await copie.Donnees.ProduitAsync();   // autre DCI, dosage et forme : seulement par la liste blanche
        await using (var lien = copie.Source.CreateCommand("INSERT INTO substitution_liste_blanche (produit_id, remplacant_id) VALUES ($1, $2)"))
        {
            lien.Parameters.AddWithValue(rupture);
            lien.Parameters.AddWithValue(remplacant);
            await lien.ExecuteNonQueryAsync();
        }
        var chercheur = new ChercheurEquivalent(new EquivalentsComptoirSql(copie.Source));
        await copie.Donnees.LotAsync(exact, 6);
        await copie.Donnees.LotAsync(remplacant, 4, bloque: true);
        Assert.Equal(exact, (await chercheur.ExecuterAsync(rupture))!.ProduitId);   // remplaçant en lot bloqué : non vendable
        await copie.Donnees.LotAsync(remplacant, 2);
        var e = await chercheur.ExecuterAsync(rupture);
        Assert.Equal((remplacant, 2), (e!.ProduitId, e.Stock));   // liste blanche d'abord
    }

    [FactSql]
    public async Task Raison_lue_au_journal_par_vendeur_et_produit_et_comptee_dans_la_journee()
    {
        var (rupture, autre) = await ProduitsAsync();
        var vendeur = await copie.Donnees.UtilisateurAsync("Karim Essai 202");
        var collegue = await copie.Donnees.UtilisateurAsync();
        var sql = new JustificationsEquivalentSql(copie.Source);
        var journal = new JournalSql(copie.Source);
        Assert.False(await sql.RecenteAsync(vendeur, rupture, RegleEquivalentAilleurs.ValiditeJustification));
        Assert.Equal((0, "Karim Essai 202"), await sql.DuJourAsync(vendeur));

        foreach (var _ in new[] { 1, 2 })
            await journal.EcrireAsync(vendeur, RegleEquivalentAilleurs.ActionJournal, "produit", rupture,
                new Dictionary<string, object?> { ["motif"] = "Le patient refuse l’équivalent" }, Pharma.Domain.Securite.Permissions.CaisseChercherMalgreEquivalent);
        Assert.True(await sql.RecenteAsync(vendeur, rupture, RegleEquivalentAilleurs.ValiditeJustification));
        Assert.False(await sql.RecenteAsync(collegue, rupture, RegleEquivalentAilleurs.ValiditeJustification));   // raison d'un autre vendeur
        Assert.False(await sql.RecenteAsync(vendeur, autre, RegleEquivalentAilleurs.ValiditeJustification));      // autre produit
        Assert.False(await sql.RecenteAsync(vendeur, rupture, TimeSpan.Zero));                                     // raison échue
        Assert.Equal(2, (await sql.DuJourAsync(vendeur)).Rang);
        Assert.Equal(0, (await sql.DuJourAsync(collegue)).Rang);
    }

    [FactSql]
    public async Task Anomalie_admise_par_la_contrainte_et_regroupee_sur_sa_cle()
    {
        var vendeur = await copie.Donnees.UtilisateurAsync();
        var sql = new JustificationsEquivalentSql(copie.Source);
        await sql.EnregistrerAnomalieAsync(vendeur, "n1", "attention", "première", 1);
        await sql.EnregistrerAnomalieAsync(vendeur, RegleEquivalentAilleurs.CleRegroupee, "urgent", "six", 6);
        await sql.EnregistrerAnomalieAsync(vendeur, RegleEquivalentAilleurs.CleRegroupee, "urgent", "sept", 7);
        await using var cmd = copie.Source.CreateCommand(
            "SELECT cle, niveau, message, valeur FROM alerte_surveillance WHERE type = $1 AND utilisateur_id = $2 ORDER BY cle");
        cmd.Parameters.AddWithValue(RegleEquivalentAilleurs.TypeAnomalie);
        cmd.Parameters.AddWithValue(vendeur);
        var lignes = new List<(string, string, string, decimal)>();
        await using (var r = await cmd.ExecuteReaderAsync())
            while (await r.ReadAsync()) lignes.Add((r.GetString(0), r.GetString(1), r.GetString(2), r.GetDecimal(3)));
        Assert.Equal([("n1", "attention", "première", 1m), ("regroupees", "urgent", "sept", 7m)], lignes);
    }
}
