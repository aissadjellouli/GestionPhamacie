using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Stock;
using Pharma.Infrastructure.Caisse;
using Pharma.Infrastructure.Lecture;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Vente au détail, suite (script 257) sur une copie jetable de la base : boîte identifiée ouverte puis épuisée puis rouverte par
/// l'annulation, refus d'ouvrir une boîte identifiée sans la scanner, unités comptées à l'inventaire, unités périmées sorties,
/// consommation comptée en boîtes.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class VenteDetailSuiteSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private const int Contenance = 20;
    private Donnees D => copie.Donnees;

    private Task<long> Compter(string sql, params (string Nom, object? Valeur)[] p) => D.LireAsync<long>(sql, p);

    private async Task<(int Boites, int Entamees)> LotAsync(long lot) =>
        (await D.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lot)),
         await D.LireAsync<int>("SELECT unites_entamees FROM lot WHERE id = @l", ("l", lot)));

    private async Task<(string Statut, int? Restantes)> BoiteAsync(long boite) =>
        (await D.LireAsync<string>("SELECT statut FROM boite WHERE id = @b", ("b", boite)),
         await D.LireAsync<int>("SELECT COALESCE(unites_restantes, -1) FROM boite WHERE id = @b", ("b", boite)) is var r && r >= 0 ? r : null);

    /// <summary>Lot de <paramref name="boites"/> boîtes, toutes identifiées (en stock), et une vente validée sans ligne.</summary>
    private async Task<(long Employe, long Lot, long[] Boites, VenteEssai Vente)> LotIdentifieAsync(int boites)
    {
        var employe = await D.UtilisateurAsync();
        var lot = await D.LotAsync(await D.ProduitAsync(), quantite: boites);
        var n = Donnees.Suivant();
        await D.ExecuterAsync("""
            INSERT INTO boite (lot_id, gtin, numero_serie, reception_id, prix_achat_ht)
            SELECT l.id, '0' || lpad(@n::text, 13, '0'), 'S257-' || @n || '-' || g, l.reception_id, 0 FROM lot l, generate_series(1, @k) g WHERE l.id = @l
            """, ("n", n), ("l", lot), ("k", boites));
        var ids = new long[boites];
        for (var i = 0; i < boites; i++)
            ids[i] = await D.LireAsync<long>("SELECT id FROM boite WHERE numero_serie = @s", ("s", $"S257-{n}-{i + 1}"));
        return (employe, lot, ids, await D.VenteValideeAsync(employe, []));
    }

    private Task<long> LigneAsync(VenteEssai vente, long lot, int unites) => D.LireAsync<long>(
        "INSERT INTO ligne_vente (vente_id, produit_id, lot_id, quantite, prix_unitaire, montant_patient, unites_par_boite) " +
        "SELECT @v, produit_id, id, @q, 5, 5 * @q, @c FROM lot WHERE id = @lot RETURNING id",
        ("v", vente.Id), ("q", unites), ("c", Contenance), ("lot", lot));

    private async Task SortirAsync(long lot, long ligne, int unites, long employe, long? boite)
    {
        await using var cx = await copie.Source.OpenConnectionAsync();
        await using var tx = await cx.BeginTransactionAsync();
        await VenteDetailSql.SortirAsync(cx, tx, lot, ligne, unites, Contenance, "V-ESSAI-257", employe, CancellationToken.None, boite);
        await tx.CommitAsync();
    }

    [FactSql]
    public async Task Boite_identifiee_scannee_ouverte_puis_epuisee_puis_rouverte_par_l_annulation()
    {
        var (employe, lot, boites, vente) = await LotIdentifieAsync(2);
        var b = boites[0];

        var premiere = await LigneAsync(vente, lot, 7);
        await SortirAsync(lot, premiere, 7, employe, b);
        Assert.Equal(("entamee", (int?)13), await BoiteAsync(b));
        Assert.Equal(Contenance, await D.LireAsync<int>("SELECT unites_par_boite FROM boite WHERE id = @b", ("b", b)));
        Assert.Equal((1, 13), await LotAsync(lot));
        Assert.Equal(1, await Compter("SELECT count(*) FROM boite_evenement WHERE boite_id = @b AND type = 'ouverture_detail'", ("b", b)));
        Assert.Equal(2, await Compter("SELECT count(*) FROM mouvement_detail WHERE boite_id = @b", ("b", b)));   // ouverture + vente
        Assert.Equal(0, await Compter("SELECT count(*) FROM boite WHERE id = @b AND ligne_vente_id IS NOT NULL", ("b", b)));

        // Sans scan : les unités de la boîte ouverte sont servies d'abord, jusqu'à épuisement
        var seconde = await LigneAsync(vente, lot, 13);
        await SortirAsync(lot, seconde, 13, employe, null);
        Assert.Equal(("vendue", (int?)0), await BoiteAsync(b));
        Assert.Equal((1, 0), await LotAsync(lot));

        await new AnnulationsVenteSql(copie.Source).AnnulerAsync(new Pharma.Application.Caisse.AnnulationAEcrire(
            vente.Id, "Erreur de saisie d'essai", employe, null, false, null, 0m, null, "POSTE-ESSAI-1"));
        Assert.Equal(("entamee", (int?)20), await BoiteAsync(b));   // les unités reviennent dans leur boîte d'origine
        Assert.Equal((1, 20), await LotAsync(lot));
        Assert.Equal("en_stock", (await BoiteAsync(boites[1])).Statut);
    }

    [FactSql]
    public async Task Ouvrir_une_boite_identifiee_sans_la_scanner_est_refuse_sans_rien_ecrire()
    {
        var (employe, lot, boites, vente) = await LotIdentifieAsync(2);
        var ligne = await LigneAsync(vente, lot, 3);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => SortirAsync(lot, ligne, 3, employe, null));
        Assert.Contains("scannez la boîte", e.Message);
        Assert.Equal((2, 0), await LotAsync(lot));
        Assert.Equal(2, await Compter("SELECT count(*) FROM boite WHERE lot_id = @l AND statut = 'en_stock'", ("l", lot)));
        Assert.Equal(0, await Compter("SELECT count(*) FROM mouvement_detail WHERE lot_id = @l", ("l", lot)));
    }

    [FactSql]
    public async Task Inventaire_des_unites_corrige_les_unites_entamees_et_vide_la_boite_manquante()
    {
        var (employe, lot, boites, vente) = await LotIdentifieAsync(2);
        await SortirAsync(lot, await LigneAsync(vente, lot, 15), 15, employe, boites[0]);   // boîte 0 : 5 restantes
        var inv = await D.InventaireAsync(employe, (lot, 1));
        var sql = new InventairesSql(copie.Source);

        await sql.EnregistrerUnitesAsync(inv.Lignes[0], 0, employe);   // la boîte ouverte est vide au comptage
        Assert.Equal(5, await D.LireAsync<int>("SELECT theorique_unites FROM ligne_inventaire WHERE id = @i", ("i", inv.Lignes[0])));

        await sql.TerminerAsync(inv.Id, [new DecisionLigne(inv.Lignes[0], 0, 0m, DecisionEcart.Ajuste, 1, 1, -5, -2.5m, 0, 5)], employe);
        Assert.Equal((1, 0), await LotAsync(lot));
        Assert.Equal(("manquante", (int?)0), await BoiteAsync(boites[0]));
        Assert.Equal(1, await Compter("SELECT count(*) FROM mouvement_detail WHERE lot_id = @l AND type = 'inventaire' AND unites = -5", ("l", lot)));
        Assert.Equal(-5, await D.LireAsync<int>("SELECT ecart_unites FROM ligne_inventaire WHERE id = @i", ("i", inv.Lignes[0])));
    }

    [FactSql]
    public async Task Un_comptage_d_unites_n_est_jamais_ecrase_il_est_efface_puis_refait()
    {
        var (employe, lot, boites, vente) = await LotIdentifieAsync(2);
        await SortirAsync(lot, await LigneAsync(vente, lot, 15), 15, employe, boites[0]);   // 5 restantes
        var inv = await D.InventaireAsync(employe, (lot, 1));
        var sql = new InventairesSql(copie.Source);

        await sql.EnregistrerUnitesAsync(inv.Lignes[0], 4, employe);
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => sql.EnregistrerUnitesAsync(inv.Lignes[0], 6, employe));
        Assert.Contains("déjà comptées (4)", e.Message);
        Assert.Equal(4, await D.LireAsync<int>("SELECT compte_unites FROM ligne_inventaire WHERE id = @i", ("i", inv.Lignes[0])));

        await sql.EnregistrerUnitesAsync(inv.Lignes[0], null, employe);
        Assert.Equal(0, await Compter("SELECT count(*) FROM ligne_inventaire WHERE id = @i AND (compte_unites IS NOT NULL OR theorique_unites IS NOT NULL)", ("i", inv.Lignes[0])));
        await sql.EnregistrerUnitesAsync(inv.Lignes[0], 6, employe);
        Assert.Equal(6, await D.LireAsync<int>("SELECT compte_unites FROM ligne_inventaire WHERE id = @i", ("i", inv.Lignes[0])));
    }

    [FactSql]
    public async Task Unites_perimees_sorties_sans_boite_entiere()
    {
        var (employe, lot, boites, vente) = await LotIdentifieAsync(2);
        await SortirAsync(lot, await LigneAsync(vente, lot, 4), 4, employe, boites[0]);   // 16 restantes
        await new SortiesStockSql(copie.Source).SortirAsync(new SortieStockAEcrire(lot, 0, "perime", "Essai 257", employe, Unites: 16));
        Assert.Equal((1, 0), await LotAsync(lot));
        Assert.Equal(("detruite", (int?)0), await BoiteAsync(boites[0]));
        Assert.Equal(1, await Compter("SELECT count(*) FROM mouvement_detail WHERE lot_id = @l AND type = 'perime' AND unites = -16", ("l", lot)));
        Assert.Equal("en_stock", (await BoiteAsync(boites[1])).Statut);
    }

    [FactSql]
    public async Task Unites_perimees_dans_le_rapport_des_sorties_valorisees_au_prix_d_une_unite()
    {
        var (employe, lot, boites, vente) = await LotIdentifieAsync(2);
        await D.ExecuterAsync("UPDATE lot SET prix_achat_ht = 100 WHERE id = @l", ("l", lot));
        await SortirAsync(lot, await LigneAsync(vente, lot, 4), 4, employe, boites[0]);   // 16 restantes
        await new SortiesStockSql(copie.Source).SortirAsync(new SortieStockAEcrire(lot, 0, "perime", "Essai 257 rapport", employe, Unites: 16));
        var jour = DateOnly.FromDateTime(DateTime.Today);
        var numero = await D.LireAsync<string>("SELECT numero_lot FROM lot WHERE id = @l", ("l", lot));
        var s = Assert.Single(await new RapportsSql(copie.Source).SortiesAsync(jour, jour), x => x.Lot == numero);
        Assert.Equal(("perime", 0, 16, 80.00m), (s.Motif, s.Quantite, s.Unites, s.Valeur!.Value));   // 100 DA ÷ 20 × 16
    }

    [FactSql]
    public async Task Contenance_figee_tant_que_des_boites_ouvertes_ont_des_unites_ou_que_le_produit_est_au_detail()
    {
        var (employe, lot, boites, vente) = await LotIdentifieAsync(2);
        var produit = await D.LireAsync<long>("SELECT produit_id FROM lot WHERE id = @l", ("l", lot));
        await D.ExecuterAsync("UPDATE produit SET contenance = 20 WHERE id = @p", ("p", produit));
        await SortirAsync(lot, await LigneAsync(vente, lot, 4), 4, employe, boites[0]);   // 16 unités entamées
        var contenances = new Pharma.Infrastructure.Catalogue.ContenancesManquantesSql(copie.Source);

        var e = await Assert.ThrowsAsync<RegleMetierException>(() => contenances.CorrigerAsync(produit, 20, 10));
        Assert.Equal("contenance", e.Champ);
        Assert.Equal(20, await D.LireAsync<int>("SELECT contenance FROM produit WHERE id = @p", ("p", produit)));

        // Unités sorties, mais produit autorisé au détail : toujours refusé ; autorisation retirée : permis
        await new SortiesStockSql(copie.Source).SortirAsync(new SortieStockAEcrire(lot, 0, "casse", "Essai 257", employe, Unites: 16));
        await D.ExecuterAsync("INSERT INTO produit_vente_detail (produit_id, modifie_par) VALUES (@p, @u)", ("p", produit), ("u", employe));
        await Assert.ThrowsAsync<RegleMetierException>(() => contenances.CorrigerAsync(produit, 20, 10));
        await D.ExecuterAsync("DELETE FROM produit_vente_detail WHERE produit_id = @p", ("p", produit));
        Assert.NotNull(await contenances.CorrigerAsync(produit, 20, 10));
    }

    [FactSql]
    public async Task Unites_vendues_comptees_en_boites_equivalentes() =>
        Assert.Equal(new[] { 0.5m, 3m, 3m }, new[]
        {
            await D.LireAsync<decimal>("SELECT boites_vendues(10, 20)"),
            await D.LireAsync<decimal>("SELECT boites_vendues(3, NULL)"),
            await D.LireAsync<decimal>("SELECT boites_vendues(3, 0)")
        });
}
