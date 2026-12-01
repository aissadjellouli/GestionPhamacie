using Pharma.Application.Commun;
using Pharma.Domain.Catalogue;
using Pharma.Infrastructure.Lecture;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Produits de l'indication (lot C, 2026-12-01) sur une vraie base : produits actifs d'une DCI, ajout sans doublon ni dépassement de
/// 20 indications par produit, retrait, liste filtrée avec le stock vendable, et libellé de l'indication rendu à la recherche du comptoir.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class IndicationsSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private Task<long> IndicationAsync(string libelle) =>
        copie.Donnees.InsererAsync("INSERT INTO indication (libelle) VALUES (@l) RETURNING id", ("l", libelle));

    private async Task<(string Dci, long Actif1, long Actif2, long Inactif)> ProduitsDciAsync()
    {
        var nom = $"DCI ESSAI LOT C {Guid.NewGuid():N}";
        var dci = await copie.Donnees.InsererAsync("INSERT INTO dci (nom) VALUES (@n) RETURNING id", ("n", nom));
        var (a, b, c) = (await copie.Donnees.ProduitAsync(), await copie.Donnees.ProduitAsync(), await copie.Donnees.ProduitAsync());
        await copie.Donnees.ExecuterAsync("UPDATE produit SET dci_id = @d WHERE id = ANY(@ids)", ("d", dci), ("ids", new[] { a, b, c }));
        await copie.Donnees.ExecuterAsync("UPDATE produit SET actif = false WHERE id = @id", ("id", c));
        return (nom, a, b, c);
    }

    [FactSql]
    public async Task Dci_ajout_sans_doublon_retrait_et_liste_avec_stock_vendable()
    {
        var sql = new IndicationsSql(copie.Source);
        var ind = await IndicationAsync($"Toux essai {Guid.NewGuid():N}");
        var (dci, a, b, inactif) = await ProduitsDciAsync();

        Assert.Null(await sql.ProduitsDeLaDciAsync("DCI ESSAI INCONNUE " + Guid.NewGuid().ToString("N")));
        Assert.Equal(new[] { a, b }, (await sql.ProduitsDeLaDciAsync(dci.ToLowerInvariant()))!.Order());   // casse ignorée, produit inactif écarté

        Assert.Equal(new[] { a, b }, (await sql.AjouterProduitsAsync(ind, [a, b])).Order());
        Assert.Empty(await sql.AjouterProduitsAsync(ind, [a]));   // déjà associé : rien
        var etats = await sql.EtatProduitsAsync(ind, [a, inactif]);
        Assert.Equal((1, true), etats.Where(e => e.ProduitId == a).Select(e => (e.NbIndications, e.Associe)).Single());
        Assert.Equal((0, false), etats.Where(e => e.ProduitId == inactif).Select(e => (e.NbIndications, e.Associe)).Single());

        // Stock vendable : le lot bloqué et le lot périmé ne comptent pas
        await copie.Donnees.LotAsync(a, 4);
        await copie.Donnees.LotAsync(a, 9, bloque: true);
        await copie.Donnees.LotAsync(a, 6, peremption: DateOnly.FromDateTime(DateTime.Today.AddDays(-1)));
        var page = await sql.ProduitsAsync(ind, null, new DemandePage(1, 10));
        Assert.Equal(2, page.Total);
        Assert.Equal(4, page.Lignes.Single(l => l.Id == a).Stock);
        Assert.Equal(dci, page.Lignes[0].Dci);
        var nomB = await copie.Donnees.LireAsync<string>("SELECT nom_commercial FROM produit WHERE id = @id", ("id", b));
        Assert.Equal(b, (await sql.ProduitsAsync(ind, nomB.ToUpperInvariant(), new DemandePage(1, 10))).Lignes.Single().Id);   // filtre sur le nom
        Assert.Equal(2, (await sql.ProduitsAsync(ind, dci[..12], new DemandePage(1, 10))).Total);                           // filtre sur la DCI

        Assert.Equal(new[] { b }, await sql.RetirerProduitsAsync(ind, [b, inactif]));
        Assert.Equal(1, (await sql.ProduitsAsync(ind, null, new DemandePage(1, 10))).Total);
    }

    [FactSql]
    public async Task Jamais_plus_de_vingt_indications_par_produit()
    {
        var sql = new IndicationsSql(copie.Source);
        var produit = await copie.Donnees.ProduitAsync();
        for (var i = 0; i < RegleIndication.ParProduitMax; i++)
            await sql.AjouterProduitsAsync(await IndicationAsync($"Essai plein {i} {Guid.NewGuid():N}"), [produit]);
        var deTrop = await IndicationAsync($"Essai de trop {Guid.NewGuid():N}");
        Assert.Empty(await sql.AjouterProduitsAsync(deTrop, [produit]));   // garde de la base, même sans le contrôle de l'application
        Assert.Equal(RegleIndication.ParProduitMax, (await sql.EtatProduitsAsync(deTrop, [produit])).Single().NbIndications);
    }

    [FactSql]
    public async Task Recherche_du_comptoir_rend_le_libelle_de_l_indication_trouvee()
    {
        var sql = new IndicationsSql(copie.Source);
        var cle = Guid.NewGuid().ToString("N")[..10];
        var ind = await IndicationAsync($"Fièvre {cle}");
        var desactivee = await IndicationAsync($"Fievre ancienne {cle}");
        await copie.Donnees.ExecuterAsync("UPDATE indication SET actif = false WHERE id = @id", ("id", desactivee));
        var produit = await copie.Donnees.ProduitAsync();
        await sql.AjouterProduitsAsync(ind, [produit]);
        await sql.AjouterProduitsAsync(desactivee, [produit]);

        var catalogue = new CatalogueLecture(copie.Source);
        var parTexte = await catalogue.ParIndicationAsync($"fievre {cle}", null, 10);   // accents ignorés ; indication désactivée jamais citée
        Assert.Equal((produit, $"Fièvre {cle}"), (parTexte.Single().Id, parTexte.Single().Indication));
        var parId = await catalogue.ParIndicationAsync(null, ind, 10);
        Assert.Equal($"Fièvre {cle}", parId.Single().Indication);
        Assert.Empty(await catalogue.ParIndicationAsync(null, desactivee, 10));

        Assert.Contains(await sql.ActivesAsync(), i => i.Id == ind && i.NbProduits == 1);
        Assert.DoesNotContain(await sql.ActivesAsync(), i => i.Id == desactivee);
    }
}
