using Pharma.Infrastructure.Ordonnances;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Rapprochement d'une ligne d'ordonnance avec le catalogue (2026-12-16) sur une vraie base : le premier mot de la ligne doit ressembler au
/// nom du produit (un mot quelconque de la ligne ne suffit plus), et le dosage écrit, même sans unité (« 20 »), départage deux produits
/// de même nom.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class RapprochementOrdonnanceSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private async Task<long> ProduitAsync(string nom, string dosage)
    {
        var id = await copie.Donnees.ProduitAsync();
        await copie.Donnees.ExecuterAsync("UPDATE produit SET nom_commercial = @n, dosage = @d, actif = true WHERE id = @id",
            ("n", nom), ("d", dosage), ("id", id));
        return id;
    }

    [FactSql]
    public async Task Premier_mot_et_dosage_ecrit()
    {
        var sql = new RapprochementSql(copie.Source);
        var dix = await ProduitAsync("ZORVEXAQ", "10MG");
        var vingt = await ProduitAsync("ZORVEXAQ", "20MG");

        Assert.Equal(vingt, (await sql.RapprocherAsync("ZORVEXAQ 20", 3, 0.45))[0].ProduitId);       // « 20 » sans unité
        Assert.Equal(dix, (await sql.RapprocherAsync("ZORVEXAQ 10MG MG", 3, 0.45))[0].ProduitId);
        Assert.Equal(vingt, (await sql.RapprocherAsync("ZORVEXAO 20MG", 3, 0.45))[0].ProduitId);     // faute d'OCR sur le nom

        // Le nom au milieu d'une ligne d'en-tête ne suffit plus
        Assert.DoesNotContain(await sql.RapprocherAsync("CABINET ZORVEXAQ SPECIALISE", 3, 0.45), c => c.ProduitId == dix || c.ProduitId == vingt);
    }

    /// <summary>Revue du 2026-12-16 : DCI de plusieurs mots comparée en entier (« ACIDE FOLIQUE » : pas tous les « acide … »).</summary>
    [FactSql]
    public async Task Dci_de_plusieurs_mots_comparee_en_entier()
    {
        var sql = new RapprochementSql(copie.Source);
        async Task<long> AvecDciAsync(string nom, string dci)
        {
            var id = await ProduitAsync(nom, "5MG");
            var dciId = await copie.Donnees.LireAsync<long>(
                "INSERT INTO dci (nom) VALUES (@d) ON CONFLICT (nom) DO UPDATE SET nom = excluded.nom RETURNING id", ("d", dci));
            await copie.Donnees.ExecuterAsync("UPDATE produit SET dci_id = @dci WHERE id = @id", ("dci", dciId), ("id", id));
            return id;
        }
        var folique = await AvecDciAsync("QWFOLDEX", "acide zyfolique");
        var valpro = await AvecDciAsync("QWVALPEX", "acide zyvalproique");

        var trouves = await sql.RapprocherAsync("ACIDE ZYFOLIQUE", 3, 0.45);
        Assert.Equal(folique, trouves[0].ProduitId);
        Assert.True(trouves.FirstOrDefault(c => c.ProduitId == valpro) is not { } v || v.Score < trouves[0].Score);
    }
}
