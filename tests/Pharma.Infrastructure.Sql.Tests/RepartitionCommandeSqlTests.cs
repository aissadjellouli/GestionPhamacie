using Pharma.Application.Achats;
using Pharma.Domain.Commun;
using Pharma.Infrastructure.Achats;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>Revue n° 87 : répartition d'une commande sur plusieurs grossistes en une seule transaction.</summary>
[Trait("Categorie", "Sql")]
public sealed class RepartitionCommandeSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    [FactSql]
    public async Task Un_produit_bloque_n_ecrit_rien_et_le_renvoi_ne_double_aucune_quantite()
    {
        var d = copie.Donnees;
        var utilisateur = await d.UtilisateurAsync();
        var (g1, g2) = (await d.FournisseurAsync(), await d.FournisseurAsync());
        var (p1, p3) = (await d.ProduitAsync(), await d.ProduitAsync());
        await d.ExecuterAsync("UPDATE produit SET bloque_achat = true, motif_blocage = 'litige' WHERE id = @p", ("p", p3));
        var sut = new AchatsSql(copie.Source);

        var e = await Assert.ThrowsAsync<RegleMetierException>(() =>
            sut.RepartirAsync([new LigneARepartir(g1, p1, 10, 5m), new LigneARepartir(g2, p3, 8, 5m)], utilisateur));
        Assert.Contains("litige", e.Message);
        Assert.Equal(0, await d.LireAsync<long>(
            "SELECT count(*) FROM ligne_commande l JOIN commande_fournisseur c ON c.id = l.commande_id WHERE l.produit_id = @p", ("p", p1)));

        var bons = await sut.RepartirAsync([new LigneARepartir(g1, p1, 10, 5m)], utilisateur);
        Assert.Equal(10, await d.LireAsync<int>("SELECT qte_commandee FROM ligne_commande WHERE commande_id = @c AND produit_id = @p",
            ("c", bons[g1]), ("p", p1)));
        Assert.Equal(50m, await d.LireAsync<decimal>("SELECT montant_total FROM commande_fournisseur WHERE id = @c", ("c", bons[g1])));
    }
}
