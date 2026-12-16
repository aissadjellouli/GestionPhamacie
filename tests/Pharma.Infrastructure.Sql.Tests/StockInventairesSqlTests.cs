using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Stock;
using Pharma.Infrastructure.Lecture;
using Xunit.Abstractions;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>Lot 3 : clôture et comptage d'inventaire (S1 à S3) sur une copie jetable.</summary>
[Trait("Categorie", "Sql")]
public sealed class StockInventairesSqlTests(CopieSql copie, ITestOutputHelper sortie) : IClassFixture<CopieSql>
{
    /// <summary>Inventaire de deux lots (stock 5, compté 4 et 7) et décisions « ajusté » calculées sur cette lecture.</summary>
    private async Task<(long Utilisateur, Donnees.InventaireEssai Inventaire, long[] Lots, DecisionLigne[] Decisions)> PreparerAsync()
    {
        sortie.WriteLine($"Copie : {copie.Nom}");
        var d = copie.Donnees;
        var utilisateur = await d.UtilisateurAsync();
        var lotA = await d.LotAsync(await d.ProduitAsync(), 5);
        var lotB = await d.LotAsync(await d.ProduitAsync(), 5);
        var inv = await d.InventaireAsync(utilisateur, (lotA, 4), (lotB, 7));
        var decisions = new[]
        {
            new DecisionLigne(inv.Lignes[0], -1, -100m, DecisionEcart.Ajuste, Compte: 4, Theorique: 5),
            new DecisionLigne(inv.Lignes[1], 2, 200m, DecisionEcart.Ajuste, Compte: 7, Theorique: 5),
        };
        return (utilisateur, inv, [lotA, lotB], decisions);
    }

    private async Task VerifierEtatInchangeAsync(long utilisateur, Donnees.InventaireEssai inv, long[] lots, int compteLigne0)
    {
        var d = copie.Donnees;
        Assert.Equal("en_cours", await d.LireAsync<string>("SELECT statut FROM inventaire WHERE id = @i", ("i", inv.Id)));
        foreach (var lot in lots)
        {
            Assert.Equal(5, await d.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lot)));
            Assert.Equal(0, await d.LireAsync<long>("SELECT count(*) FROM mouvement_stock WHERE lot_id = @l AND type = 'ajustement_inventaire'", ("l", lot)));
        }
        Assert.Equal(compteLigne0, await d.LireAsync<int>("SELECT compte FROM ligne_inventaire WHERE id = @l", ("l", inv.Lignes[0])));
        Assert.Equal(2, await d.LireAsync<long>(
            "SELECT count(*) FROM ligne_inventaire WHERE inventaire_id = @i AND statut = 'compte' AND ecart IS NULL", ("i", inv.Id)));
        _ = utilisateur;
    }

    [FactSql]
    public async Task S1_Terminer_refuse_quand_un_comptage_a_change_depuis_le_calcul_des_decisions()
    {
        var (utilisateur, inv, lots, decisions) = await PreparerAsync();
        var sut = new InventairesSql(copie.Source);
        await sut.EnregistrerComptageAsync(inv.Lignes[0], 3, null, utilisateur);   // le compte passe de 4 à 3 après le calcul

        var erreur = await Assert.ThrowsAsync<RegleMetierException>(() => sut.TerminerAsync(inv.Id, decisions, utilisateur));

        Assert.Contains("Un comptage a changé", erreur.Message);
        await VerifierEtatInchangeAsync(utilisateur, inv, lots, compteLigne0: 3);
    }

    [FactSql]
    public async Task S1_Terminer_nominal_ajuste_les_lots_et_termine_l_inventaire()
    {
        var (utilisateur, inv, lots, decisions) = await PreparerAsync();
        var sut = new InventairesSql(copie.Source);

        await sut.TerminerAsync(inv.Id, decisions, utilisateur);

        Assert.Equal("termine", await copie.Donnees.LireAsync<string>("SELECT statut FROM inventaire WHERE id = @i", ("i", inv.Id)));
        Assert.Equal(4, await copie.Donnees.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lots[0])));
        Assert.Equal(7, await copie.Donnees.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lots[1])));
    }

    [FactSql]
    public async Task S2_Terminer_attend_le_comptage_en_cours_puis_refuse_si_le_compte_a_change()
    {
        var (utilisateur, inv, lots, decisions) = await PreparerAsync();
        var sut = new InventairesSql(copie.Source);
        await using var bloqueur = await Bloqueur.DemarrerAsync(copie);
        // Comptage en cours : l'inventaire est tenu FOR SHARE (comme EnregistrerComptageAsync)
        await bloqueur.ExecuterAsync("SELECT 1 FROM inventaire WHERE id = @i FOR SHARE", ("i", inv.Id));

        var cloture = Task.Run(() => sut.TerminerAsync(inv.Id, decisions, utilisateur));
        await bloqueur.AttendreBloquesAsync(1, TimeSpan.FromSeconds(5));
        Assert.False(cloture.IsCompleted, "la clôture aurait dû attendre le comptage en cours");
        await bloqueur.ExecuterAsync("UPDATE ligne_inventaire SET compte = 3, theorique = 5 WHERE id = @l", ("l", inv.Lignes[0]));
        await bloqueur.ValiderAsync();

        var erreur = await Assert.ThrowsAsync<RegleMetierException>(() => cloture.WaitAsync(TimeSpan.FromSeconds(10)));
        Assert.Contains("Un comptage a changé", erreur.Message);
        await VerifierEtatInchangeAsync(utilisateur, inv, lots, compteLigne0: 3);
    }

    [FactSql]
    public async Task S4_Vente_du_lot_pendant_un_comptage_sans_interblocage()
    {
        // Revue du 2026-12-16 : la vente tient le lot puis écrit, par le déclencheur du script 234, un mouvement rattaché à la ligne en cours
        // de comptage ; le comptage tient la ligne puis attend le lot. Avec FOR UPDATE sur la ligne : interblocage (40P01), l'un des deux annulé.
        var (utilisateur, inv, lots, _) = await PreparerAsync();
        var sut = new InventairesSql(copie.Source);
        await using var vente = await Bloqueur.DemarrerAsync(copie);
        await vente.ExecuterAsync("UPDATE lot SET quantite_disponible = quantite_disponible - 1 WHERE id = @l", ("l", lots[0]));

        var comptage = Task.Run(() => sut.EnregistrerComptageAsync(inv.Lignes[0], 3, null, utilisateur));
        await vente.AttendreBloquesAsync(1, TimeSpan.FromSeconds(5));   // le comptage tient la ligne et attend le lot
        await vente.ExecuterAsync("INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (@l, 'vente', -1, 'Vente essai', @u)",
            ("l", lots[0]), ("u", utilisateur));
        await vente.ValiderAsync();

        await comptage.WaitAsync(TimeSpan.FromSeconds(10));
        var d = copie.Donnees;
        Assert.Equal(3, await d.LireAsync<int>("SELECT compte FROM ligne_inventaire WHERE id = @l", ("l", inv.Lignes[0])));
        Assert.Equal(1L, await d.LireAsync<long>("SELECT count(*) FROM ligne_inventaire_mouvement WHERE ligne_id = @l", ("l", inv.Lignes[0])));
    }

    [FactSql]
    public async Task S3_Comptage_refuse_sur_un_inventaire_termine()
    {
        var (utilisateur, inv, _, _) = await PreparerAsync();
        await copie.Donnees.ExecuterAsync("UPDATE inventaire SET statut = 'termine', termine_le = now(), termine_par = @u WHERE id = @i",
            ("u", utilisateur), ("i", inv.Id));
        var sut = new InventairesSql(copie.Source);

        var erreur = await Assert.ThrowsAsync<RegleMetierException>(() => sut.EnregistrerComptageAsync(inv.Lignes[0], 9, null, utilisateur));

        Assert.Contains("plus en cours", erreur.Message);
        Assert.Equal(4, await copie.Donnees.LireAsync<int>("SELECT compte FROM ligne_inventaire WHERE id = @l", ("l", inv.Lignes[0])));
        Assert.Equal("compte", await copie.Donnees.LireAsync<string>("SELECT statut FROM ligne_inventaire WHERE id = @l", ("l", inv.Lignes[0])));
    }

    [FactSql]
    public async Task Boite_data_matrix_comptee_sur_son_lot_meme_n_de_lot_chez_deux_grossistes()
    {
        // Revue : même n° de lot fabricant reçu de deux grossistes ; la boîte (GTIN + série) est comptée sur SON lot, pas sur le plus garni
        var d = copie.Donnees;
        var gtin = $"0{Random.Shared.NextInt64(1_000_000_000_000L, 9_999_999_999_999L)}";
        var produit = await d.ProduitAsync();
        await d.ExecuterAsync("UPDATE produit SET code_barre = @c WHERE id = @p", ("c", gtin[1..]), ("p", produit));
        var gros = await d.LotAsync(produit, 50);
        var petit = await d.LotAsync(produit, 2);
        await d.ExecuterAsync("UPDATE lot SET numero_lot = 'LOTDUP', date_peremption = '2027-03-31' WHERE id IN (@a, @b)", ("a", gros), ("b", petit));
        await d.ExecuterAsync("""
            INSERT INTO boite (lot_id, gtin, numero_serie, reception_id, prix_achat_ht)
            SELECT id, @g, 'SERIE1', reception_id, 0 FROM lot WHERE id = @l
            """, ("g", gtin), ("l", petit));
        var sut = new InventairesSql(copie.Source);
        const char gs = (char)29;

        Assert.Equal(petit, await sut.LotParCodeAsync($"01{gtin}17270331" + $"10LOTDUP{gs}21SERIE1"));
        // Sans série, deux lots possibles : saisie à la main (jamais le lot le plus garni d'office)
        Assert.Null(await sut.LotParCodeAsync($"01{gtin}1727033110LOTDUP"));
    }

    [FactSql]
    public async Task Data_matrix_lu_en_partie_lot_et_peremption_non_lus_jamais_deduits()
    {
        // 2026-12-14 : AI inconnu sans séparateur (données en plus non lues) : le lot ne se cherche qu'avec ce qui a été lu
        var d = copie.Donnees;
        var gtin = $"0{Random.Shared.NextInt64(1_000_000_000_000L, 9_999_999_999_999L)}";
        var produit = await d.ProduitAsync();
        await d.ExecuterAsync("UPDATE produit SET code_barre = @c WHERE id = @p", ("c", gtin[1..]), ("p", produit));
        var mars = await d.LotAsync(produit, 3);
        var juin = await d.LotAsync(produit, 3);
        await d.ExecuterAsync("UPDATE lot SET numero_lot = 'LOTAMB', date_peremption = '2027-03-31' WHERE id = @l", ("l", mars));
        await d.ExecuterAsync("UPDATE lot SET numero_lot = 'LOTAMB', date_peremption = '2027-06-30' WHERE id = @l", ("l", juin));
        var sut = new InventairesSql(copie.Source);
        const char gs = (char)29;

        // Lot caché dans l'AI 240 : aucun lot désigné (saisie à la main), même si la péremption lue n'en désigne qu'un
        var lotCache = $"01{gtin}17270331240REF10LOTAMB";
        Assert.True(Gs1DataMatrix.DonneesNonLuesDans(lotCache));
        Assert.Null(await sut.LotParCodeAsync(lotCache));
        // Péremption cachée : deux lots de ce n° (deux dates) : aucun choisi d'office
        var peremptionCachee = $"01{gtin}10LOTAMB{gs}240REF17270331";
        Assert.True(Gs1DataMatrix.DonneesNonLuesDans(peremptionCachee));
        Assert.Null(await sut.LotParCodeAsync(peremptionCachee));
        // Péremption lue : le lot de cette date
        Assert.Equal(mars, await sut.LotParCodeAsync($"01{gtin}17270331" + $"10LOTAMB{gs}240REF"));
    }

    [FactSql]
    public async Task Script230_deux_employes_sur_la_meme_ligne_total_somme_et_chacun_son_compte()
    {
        // Ligne déjà comptée 4 par A avant le script 230 (sans compte d'employé) : reprise au nom de A, puis B ajoute le sien
        var d = copie.Donnees;
        var (a, b) = (await d.UtilisateurAsync("Employe A"), await d.UtilisateurAsync("Employe B"));
        var inv = await d.InventaireAsync(a, (await d.LotAsync(await d.ProduitAsync(), 9), 4));
        var ligne = inv.Lignes[0];
        var sut = new InventairesSql(copie.Source);

        await sut.EnregistrerComptageAsync(ligne, 3, null, b);                 // B saisit 3 : A garde 4, total 7
        Assert.Equal(7, await d.LireAsync<int>("SELECT compte FROM ligne_inventaire WHERE id = @l", ("l", ligne)));
        await sut.EnregistrerComptageAsync(ligne, 5, null, b);                 // B corrige le sien seulement : total 9
        Assert.Equal(9, await d.LireAsync<int>("SELECT compte FROM ligne_inventaire WHERE id = @l", ("l", ligne)));
        Assert.Equal(10, await sut.AjouterBoiteAsync(ligne, RegleInventaire.QuantiteMax, a));   // un scan de A : 5 pour A, total 10
        Assert.Equal(5, await d.LireAsync<int>("SELECT compte FROM ligne_inventaire_compte WHERE ligne_id = @l AND utilisateur_id = @u", ("l", ligne), ("u", a)));
        Assert.Equal(5, await d.LireAsync<int>("SELECT compte FROM ligne_inventaire_compte WHERE ligne_id = @l AND utilisateur_id = @u", ("l", ligne), ("u", b)));
        Assert.Null(await sut.AjouterBoiteAsync(ligne, 10, b));                // maximum de la ligne atteint : rien ajouté
        Assert.Equal(10, await d.LireAsync<int>("SELECT compte FROM ligne_inventaire WHERE id = @l", ("l", ligne)));

        var detail = await sut.DetailAsync(inv.Id);
        Assert.Equal([("Employe A", 5), ("Employe B", 5)], detail!.Lignes[0].Comptes!.Select(c => (c.Nom, c.Compte)));
        Assert.True(detail.Lignes[0].ProduitId > 0);
    }

    [FactSql]
    public async Task Script230_un_produit_tenu_par_un_seul_employe_jusqu_a_sa_liberation()
    {
        var d = copie.Donnees;
        var (a, b) = (await d.UtilisateurAsync("Employe Tenant"), await d.UtilisateurAsync("Employe Suivant"));
        var produit = await d.ProduitAsync();
        var inv = await d.InventaireAsync(a, (await d.LotAsync(produit, 3), 0));
        var equipe = new InventairesEquipeSql(copie.Source);

        Assert.Equal(a, (await equipe.ReserverAsync(inv.Id, produit, a)).UtilisateurId);
        Assert.Equal(("Employe Tenant", a), ((await equipe.ReserverAsync(inv.Id, produit, b)).Nom, (await equipe.ReserverAsync(inv.Id, produit, b)).UtilisateurId));
        var detail = await new InventairesSql(copie.Source).DetailAsync(inv.Id);
        Assert.Equal((a, "Employe Tenant"), (detail!.Lignes[0].TenuPar, detail.Lignes[0].TenuParNom));
        Assert.Equal(a, (await equipe.LibererAsync(inv.Id, produit))!.UtilisateurId);
        Assert.Null(await equipe.LibererAsync(inv.Id, produit));
        Assert.Equal(b, (await equipe.ReserverAsync(inv.Id, produit, b)).UtilisateurId);
    }
}
