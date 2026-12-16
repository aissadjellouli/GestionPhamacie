using Pharma.Domain.Commun;
using Pharma.Infrastructure.Caisse;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Vente au détail (script 256) sur une copie jetable de la base : ouverture d'une boîte, unités entamées, mouvements d'unités,
/// refus au-delà du lot sans rien écrire, annulation de la vente qui remet les unités.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class VenteDetailSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private const int Contenance = 20;
    private Donnees D => copie.Donnees;

    private Task<long> Compter(string sql, params (string Nom, object? Valeur)[] p) => D.LireAsync<long>(sql, p);

    private async Task<(int Boites, int Entamees)> LotAsync(long lot) =>
        (await D.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lot)),
         await D.LireAsync<int>("SELECT unites_entamees FROM lot WHERE id = @l", ("l", lot)));

    /// <summary>Vente validée sans ligne, puis une ligne au détail de <paramref name="unites"/> unités sur le lot.</summary>
    private async Task<(long Employe, long Lot, VenteEssai Vente, long Ligne)> VenteAuDetailAsync(int boites, int unites)
    {
        var employe = await D.UtilisateurAsync();
        var lot = await D.LotAsync(await D.ProduitAsync(), quantite: boites);
        var vente = await D.VenteValideeAsync(employe, []);
        var ligne = await D.LireAsync<long>(
            "INSERT INTO ligne_vente (vente_id, produit_id, lot_id, quantite, prix_unitaire, montant_patient, unites_par_boite) " +
            "SELECT @v, produit_id, id, @q, 5, 5 * @q, @c FROM lot WHERE id = @lot RETURNING id",
            ("v", vente.Id), ("q", unites), ("c", Contenance), ("lot", lot));
        return (employe, lot, vente, ligne);
    }

    private async Task SortirAsync(long lot, long ligne, int unites, long employe)
    {
        await using var cx = await copie.Source.OpenConnectionAsync();
        await using var tx = await cx.BeginTransactionAsync();
        await VenteDetailSql.SortirAsync(cx, tx, lot, ligne, unites, Contenance, "V-ESSAI", employe, CancellationToken.None);
        await tx.CommitAsync();
    }

    [FactSql]
    public async Task Une_boite_ouverte_sort_des_boites_et_ses_unites_restantes_sont_entamees()
    {
        var (employe, lot, _, ligne) = await VenteAuDetailAsync(boites: 2, unites: 7);
        await SortirAsync(lot, ligne, 7, employe);

        Assert.Equal((1, 13), await LotAsync(lot));
        Assert.Equal(1, await Compter("SELECT count(*) FROM mouvement_stock WHERE lot_id = @l AND type = 'ouverture_detail' AND quantite = -1", ("l", lot)));
        Assert.Equal(1, await Compter("SELECT count(*) FROM mouvement_detail WHERE lot_id = @l AND type = 'ouverture' AND unites = 20", ("l", lot)));
        Assert.Equal(1, await Compter("SELECT count(*) FROM mouvement_detail WHERE lot_id = @l AND type = 'vente' AND unites = -7 AND ligne_vente_id = @g",
            ("l", lot), ("g", ligne)));
        // lot.unites_entamees = somme des mouvements d'unités
        Assert.Equal(13, await Compter("SELECT sum(unites) FROM mouvement_detail WHERE lot_id = @l", ("l", lot)));
    }

    [FactSql]
    public async Task Les_unites_entamees_sont_servies_avant_d_ouvrir_une_nouvelle_boite()
    {
        var (employe, lot, _, ligne) = await VenteAuDetailAsync(boites: 2, unites: 7);
        await SortirAsync(lot, ligne, 7, employe);    // 1 boîte + 13
        await SortirAsync(lot, ligne, 10, employe);   // 1 boîte + 3, sans ouverture
        Assert.Equal((1, 3), await LotAsync(lot));
        await SortirAsync(lot, ligne, 5, employe);    // ouvre la dernière boîte : 0 + 18
        Assert.Equal((0, 18), await LotAsync(lot));
        Assert.Equal(2, await Compter("SELECT count(*) FROM mouvement_stock WHERE lot_id = @l AND type = 'ouverture_detail'", ("l", lot)));
    }

    [FactSql]
    public async Task Plus_d_unites_que_le_lot_refuse_sans_rien_ecrire()
    {
        var (employe, lot, _, ligne) = await VenteAuDetailAsync(boites: 1, unites: 21);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => SortirAsync(lot, ligne, 21, employe));
        Assert.Contains("Stock insuffisant", e.Message);
        Assert.Equal((1, 0), await LotAsync(lot));
        Assert.Equal(0, await Compter("SELECT count(*) FROM mouvement_detail WHERE lot_id = @l", ("l", lot)));
        Assert.Equal(0, await Compter("SELECT count(*) FROM mouvement_stock WHERE lot_id = @l AND type = 'ouverture_detail'", ("l", lot)));
    }

    [FactSql]
    public async Task L_annulation_de_la_vente_remet_les_unites_dans_la_boite_ouverte()
    {
        var (employe, lot, vente, ligne) = await VenteAuDetailAsync(boites: 2, unites: 7);
        await SortirAsync(lot, ligne, 7, employe);

        await new AnnulationsVenteSql(copie.Source).AnnulerAsync(new Pharma.Application.Caisse.AnnulationAEcrire(
            vente.Id, "Erreur de saisie d'essai", employe, null, false, null, 0m, null, "POSTE-ESSAI-1"));

        Assert.Equal("annulee", await D.LireAsync<string>("SELECT statut FROM vente WHERE id = @v", ("v", vente.Id)));
        Assert.Equal((1, 20), await LotAsync(lot));   // la boîte reste ouverte : ses 20 unités sont entamées
        Assert.Equal(1, await Compter("SELECT count(*) FROM mouvement_detail WHERE lot_id = @l AND type = 'annulation_vente' AND unites = 7", ("l", lot)));
        Assert.Equal(0, await Compter("SELECT count(*) FROM mouvement_stock WHERE lot_id = @l AND type = 'retour_client'", ("l", lot)));
    }
}
