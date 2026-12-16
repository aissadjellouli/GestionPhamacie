using Pharma.Domain.Ventes;
using Pharma.Infrastructure.Chifa;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>Script 261 sur la vraie base : durée générale, réglage par produit, lecture pour la liste CHIFA, durée et posologie d'une vente.</summary>
[Trait("Categorie", "Sql")]
public sealed class TraitementsChifaSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private Donnees D => copie.Donnees;
    private static readonly PosologieChifa TroisParJour = new(1, "comprimé", 3);

    [FactSql]
    public async Task Duree_generale_et_reglage_par_produit_lus_par_la_liste_chifa()
    {
        var employe = await D.UtilisateurAsync();
        var produit = await D.ProduitAsync();
        var sql = new TraitementsChifaSql(copie.Source);

        await sql.ReglerDureeGeneraleAsync(7, employe);
        Assert.Equal(7, await sql.DureeGeneraleAsync());
        await sql.ReglerDureeGeneraleAsync(null, employe);
        Assert.Null(await sql.DureeGeneraleAsync());

        Assert.True(await sql.ReglerDefautAsync(produit, 10, TroisParJour, employe));
        Assert.True(await sql.ReglerDefautAsync(produit, 14, new PosologieChifa(0.5m, "sachet", 2), employe));   // mis à jour
        var defaut = await sql.DefautAsync(produit);
        Assert.Equal((14, new PosologieChifa(0.5m, "sachet", 2)), (defaut!.DureeJours!.Value, defaut.Posologie!));
        Assert.Contains(await sql.ListerDefautsAsync(), d => d.ProduitId == produit);

        await D.ExecuterAsync("UPDATE produit SET contenance = 20 WHERE id = @p", ("p", produit));
        var lu = Assert.Single(await new ProduitsControleChifaSql(copie.Source).LireAsync([produit], DateOnly.FromDateTime(DateTime.Today)));
        Assert.Equal((20, 14, new PosologieChifa(0.5m, "sachet", 2)), (lu.Contenance!.Value, lu.DureeDefaut!.Value, lu.PosologieDefaut!));

        Assert.True(await sql.ReglerDefautAsync(produit, null, null, employe));   // réglage retiré
        Assert.Null(await sql.DefautAsync(produit));
        Assert.False(await sql.ReglerDefautAsync(-1, 7, null, employe));   // produit introuvable
    }

    [FactSql]
    public async Task Duree_et_posologie_ecrites_avec_la_vente()
    {
        var employe = await D.UtilisateurAsync();
        var (p1, p2) = (await D.ProduitAsync(), await D.ProduitAsync(psychotrope: true));
        var vente = await SaisonsSqlTests.VenteAsync(copie, p1, employe, DateTime.UtcNow);
        await using (var cx = await copie.Source.OpenConnectionAsync())
        await using (var tx = await cx.BeginTransactionAsync())
        {
            await TraitementsChifaSql.EcrireVenteAsync(cx, tx, vente,
                [new TraitementChifa(p1, 10, TroisParJour, RegleTraitementChifa.SourceVendeur), new TraitementChifa(p2, 30, null, RegleTraitementChifa.SourceOrdonnance)],
                CancellationToken.None);
            await tx.CommitAsync();
        }
        var lus = await new TraitementsChifaSql(copie.Source).LireVenteAsync(vente);
        Assert.Equal(2, lus.Count);
        Assert.Contains(new TraitementChifa(p1, 10, TroisParJour, "vendeur"), lus);
        Assert.Contains(new TraitementChifa(p2, 30, null, "ordonnance"), lus);
    }
}
