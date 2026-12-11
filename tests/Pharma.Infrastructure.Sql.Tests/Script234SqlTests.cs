using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Commun;
using Pharma.Domain.Stock;
using Pharma.Domain.Ventes;
using Pharma.Infrastructure.Caisse;
using Pharma.Infrastructure.Lecture;
using Xunit.Abstractions;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Script 234 (décisions du titulaire du 2026-12-11) : boîtes identifiées gardées avec une instance d'ordonnance ; mouvements de stock
/// pendant le comptage d'un inventaire, pris en compte dans l'écart.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class Script234SqlTests(CopieSql copie, ITestOutputHelper sortie) : IClassFixture<CopieSql>
{
    private static JournalDansTransaction Journal(PriseEcrite e) =>
        new("instance_prise", "vente_instance", e.InstanceId, new Dictionary<string, object?>(), null);

    private static JournalDansTransaction JournalCloture(long id) =>
        new("instance_close", "vente_instance", id, new Dictionary<string, object?>(), null);

    /// <summary>Lot de 3 boîtes, toutes identifiées (en stock).</summary>
    private async Task<(long Utilisateur, long Patient, long Produit, long Lot, long[] Boites)> PreparerAsync()
    {
        sortie.WriteLine("Copie : " + copie.Nom);
        var d = copie.Donnees;
        var (utilisateur, patient, produit) = (await d.UtilisateurAsync(), await d.PatientAsync(), await d.ProduitAsync());
        var lot = await d.LotAsync(produit, 3);
        var n = Donnees.Suivant();
        await d.ExecuterAsync("""
            INSERT INTO boite (lot_id, gtin, numero_serie, reception_id, prix_achat_ht)
            SELECT l.id, '0' || lpad(@n::text, 13, '0'), 'S234-' || @n || '-' || g, l.reception_id, 0 FROM lot l, generate_series(1, 3) g WHERE l.id = @l
            """, ("n", n), ("l", lot));
        var boites = new List<long>();
        for (var i = 1; i <= 3; i++)
            boites.Add(await d.LireAsync<long>("SELECT id FROM boite WHERE numero_serie = @s", ("s", $"S234-{n}-{i}")));
        return (utilisateur, patient, produit, lot, boites.ToArray());
    }

    private static PriseAEcrire Prise(long patient, long produit, long lot, long utilisateur, int quantite, IReadOnlyList<long>? boites) =>
        new(patient, null, DateOnly.FromDateTime(DateTime.Today).AddDays(10), "ESSAI-234 boîtes",
            [new LignePriseAEcrire(produit, "Produit Essai", lot, "LOT-ESSAI", quantite, 100m, boites)], utilisateur, new ParametresInstance(), false);

    private Task<string> StatutAsync(long boite) => copie.Donnees.LireAsync<string>("SELECT statut FROM boite WHERE id = @b", ("b", boite));

    /// <summary>
    /// Avant : la boîte scannée prise en instance restait « en stock » en base (boîte fantôme) et rien ne la reliait à l'instance.
    /// Maintenant : « en_instance », reliée à la ligne, tracée ; rendue intacte : de nouveau en stock ; perdue : « perdue ».
    /// </summary>
    [FactSql]
    public async Task Boites_scannees_en_instance_puis_remises_en_stock_au_rendu_ou_perdues()
    {
        var (u, patient, produit, lot, boites) = await PreparerAsync();
        var sql = new VentesEnInstanceSql(copie.Source);

        var rendue = await sql.EcrirePriseAsync(Prise(patient, produit, lot, u, 1, [boites[0]]), Journal);
        var perdue = await sql.EcrirePriseAsync(Prise(await copie.Donnees.PatientAsync(), produit, lot, u, 1, [boites[1]]), Journal);
        Assert.Equal("en_instance", await StatutAsync(boites[0]));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>(
            "SELECT count(*)::int FROM vente_instance_boite vb JOIN vente_instance_ligne l ON l.id = vb.ligne_id WHERE l.instance_id = @i AND vb.boite_id = @b",
            ("i", rendue.InstanceId), ("b", boites[0])));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT count(*)::int FROM boite_evenement WHERE boite_id = @b AND type = 'instance'", ("b", boites[0])));
        Assert.Equal(1, await copie.Donnees.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lot)));

        var ligneRendue = await copie.Donnees.LireAsync<long>("SELECT id FROM vente_instance_ligne WHERE instance_id = @i", ("i", rendue.InstanceId));
        await sql.CloreAsync(new ClotureAEcrire(rendue.InstanceId, RegleInstance.Rendue, "ESSAI-234", new HashSet<long> { ligneRendue }, u),
            JournalCloture(rendue.InstanceId));
        Assert.Equal("en_stock", await StatutAsync(boites[0]));

        await sql.CloreAsync(new ClotureAEcrire(perdue.InstanceId, RegleInstance.Perdue, "ESSAI-234", new HashSet<long>(), u), JournalCloture(perdue.InstanceId));
        Assert.Equal("perdue", await StatutAsync(boites[1]));
        Assert.Equal(2, await copie.Donnees.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lot)));
    }

    [FactSql]
    public async Task Boite_deja_sortie_ou_d_un_autre_lot_refusee_rien_n_est_pris()
    {
        var (u, patient, produit, lot, boites) = await PreparerAsync();
        await copie.Donnees.ExecuterAsync("UPDATE boite SET statut = 'vendue' WHERE id = @b", ("b", boites[2]));
        var sql = new VentesEnInstanceSql(copie.Source);

        var e = await Assert.ThrowsAsync<RegleMetierException>(() => sql.EcrirePriseAsync(Prise(patient, produit, lot, u, 1, [boites[2]]), Journal));
        Assert.Equal("boites", e.Champ);
        var autreLot = await copie.Donnees.LotAsync(produit, 2);
        await Assert.ThrowsAsync<RegleMetierException>(() => sql.EcrirePriseAsync(Prise(patient, produit, autreLot, u, 1, [boites[0]]), Journal));
        Assert.Equal(3, await copie.Donnees.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lot)));
        Assert.Equal("en_stock", await StatutAsync(boites[0]));
    }

    /// <summary>Scan obligatoire (réglage du titulaire) : chaque boîte prise en instance doit être scannée, comme à la vente.</summary>
    [FactSql]
    public async Task Scan_obligatoire_exige_une_boite_scannee_par_boite_prise()
    {
        var (u, patient, produit, lot, boites) = await PreparerAsync();
        var sql = new VentesEnInstanceSql(copie.Source);
        await copie.Donnees.ExecuterAsync("INSERT INTO parametre_tracabilite (id, boite_obligatoire) VALUES (1, true) ON CONFLICT (id) DO UPDATE SET boite_obligatoire = true");
        try
        {
            var e = await Assert.ThrowsAsync<RegleMetierException>(() => sql.EcrirePriseAsync(Prise(patient, produit, lot, u, 2, [boites[0]]), Journal));
            Assert.Contains("doit être scannée", e.Message);
            await sql.EcrirePriseAsync(Prise(patient, produit, lot, u, 2, [boites[0], boites[1]]), Journal);
            Assert.Equal("en_instance", await StatutAsync(boites[1]));
        }
        finally
        {
            await copie.Donnees.ExecuterAsync("UPDATE parametre_tracabilite SET boite_obligatoire = false");
        }
    }

    /// <summary>
    /// Avant : une boîte comptée puis vendue pendant le comptage faisait un faux excédent (compte avec, stock relu sans). Maintenant la vente
    /// est notée sur la ligne et la question est posée ; la réponse est enregistrée une fois.
    /// </summary>
    [FactSql]
    public async Task Vente_pendant_le_comptage_notee_et_question_posee_jusqu_a_la_reponse()
    {
        var d = copie.Donnees;
        var u = await d.UtilisateurAsync();
        var lot = await d.LotAsync(await d.ProduitAsync(), 5);
        var inv = await d.InventaireAsync(u, (lot, 5));
        var mouvements = new MouvementsComptageSql(copie.Source);
        Assert.Empty(await mouvements.ListerAsync(inv.Id));

        // Vente de 2 boîtes après le premier compte, puis l'employé termine de compter (compte relu, théorique 3)
        await d.ExecuterAsync("INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (@l, 'vente', -2, 'ESSAI-234', @u)",
            ("l", lot), ("u", u));
        await d.ExecuterAsync("UPDATE lot SET quantite_disponible = 3 WHERE id = @l", ("l", lot));
        await new InventairesSql(copie.Source).EnregistrerComptageAsync(inv.Lignes[0], 5, null, u);

        var q = Assert.Single(await mouvements.ListerAsync(inv.Id));
        Assert.Equal(-2, q.Quantite);
        Assert.True(q.EnAttente);
        Assert.StartsWith("2 boîte(s) de ce lot vendue(s) pendant votre comptage", q.Question);

        await mouvements.RepondreAsync(inv.Id, q.Id, RegleMouvementsComptage.Comptees, 2, u,
            new JournalDansTransaction("inventaire_mouvement_pendant_comptage", "ligne_inventaire", inv.Lignes[0], new Dictionary<string, object?>(), null));
        var r = Assert.Single(await mouvements.ListerAsync(inv.Id));
        Assert.Equal(-2, r.Correction);   // 5 comptées − 2 vendues déjà comptées − 3 en stock = 0
        await Assert.ThrowsAsync<RegleMetierException>(() => mouvements.RepondreAsync(inv.Id, q.Id, RegleMouvementsComptage.NonComptees, 0, u,
            new JournalDansTransaction("x", null, null, null, null)));
    }

    [FactSql]
    public async Task Boite_identifiee_scannee_puis_vendue_comptee_automatiquement_et_figee_a_la_cloture()
    {
        var (u, _, _, lot, boites) = await PreparerAsync();
        var d = copie.Donnees;
        var inv = await d.InventaireAsync(u, (lot, 0));
        var sql = new InventairesSql(copie.Source);
        await sql.AjouterBoiteAsync(inv.Lignes[0], RegleInventaire.QuantiteMax, u, boites[0]);   // compte 1, boîte vue
        // Vente de la boîte scannée (même transaction : statut, événement, mouvement)
        await d.ExecuterAsync("""
            UPDATE boite SET statut = 'vendue' WHERE id = @b;
            INSERT INTO boite_evenement (boite_id, type, utilisateur_id) VALUES (@b, 'vente', @u);
            INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (@l, 'vente', -1, 'ESSAI-234', @u);
            UPDATE lot SET quantite_disponible = quantite_disponible - 1 WHERE id = @l;
            """, ("b", boites[0]), ("u", u), ("l", lot));
        await sql.AjouterBoiteAsync(inv.Lignes[0], RegleInventaire.QuantiteMax, u, boites[1]);   // compte 2, théorique relu 2

        var m = Assert.Single(await new MouvementsComptageSql(copie.Source).ListerAsync(inv.Id));
        Assert.True(m.Automatique);
        Assert.Equal(RegleMouvementsComptage.Comptees, m.Reponse);
        Assert.Equal(-1, m.Correction);

        await sql.TerminerAsync(inv.Id, [new Pharma.Application.Stock.DecisionLigne(inv.Lignes[0], -1, 0m, DecisionEcart.Ajuste, 2, 2)], u);
        Assert.Equal("comptees", await d.LireAsync<string>("SELECT reponse FROM ligne_inventaire_mouvement WHERE id = @m", ("m", m.Id)));
    }

    // ---- Relecture du 2026-12-11 : ordre vente / comptage, clôture sous verrou, instance échue sous verrou, base sans le 234 ----

    private static async Task ExecuterAsync(Npgsql.NpgsqlConnection cx, Npgsql.NpgsqlTransaction tx, string sql, params (string, object)[] p)
    {
        await using var cmd = new Npgsql.NpgsqlCommand(sql, cx, tx);
        foreach (var (n, v) in p) cmd.Parameters.AddWithValue(n, v);
        await cmd.ExecuteNonQueryAsync();
    }

    /// <summary>
    /// Avant : une vente commencée (non validée) avant un comptage n'était pas dans le stock relu par ce comptage, mais elle était datée
    /// du début de sa transaction, donc avant le compte : question posée, « oui » retirait la boîte une deuxième fois (lot à compte − 2).
    /// Maintenant : le comptage attend la vente (verrou du lot), le stock relu la contient, la question corrige une seule fois.
    /// </summary>
    [FactSql]
    public async Task Vente_en_cours_pendant_le_comptage_attendue_jamais_comptee_deux_fois()
    {
        var d = copie.Donnees;
        var u = await d.UtilisateurAsync();
        var lot = await d.LotAsync(await d.ProduitAsync(), 5);
        var inv = await d.InventaireAsync(u, (lot, 5));
        await using var vente = await copie.Verif.OpenConnectionAsync();
        await using var tx = await vente.BeginTransactionAsync();
        await ExecuterAsync(vente, tx, "INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (@l, 'vente', -1, 'ESSAI-234 ordre', @u)",
            ("l", lot), ("u", u));
        await ExecuterAsync(vente, tx, "UPDATE lot SET quantite_disponible = quantite_disponible - 1 WHERE id = @l", ("l", lot));

        var comptage = new InventairesSql(copie.Source).EnregistrerComptageAsync(inv.Lignes[0], 5, null, u);
        await Task.Delay(1500);
        Assert.False(comptage.IsCompleted);   // le comptage attend la validation de la vente
        await tx.CommitAsync();
        await comptage;

        Assert.Equal(4, await d.LireAsync<int>("SELECT theorique FROM ligne_inventaire WHERE id = @li", ("li", inv.Lignes[0])));
        Assert.True(await d.LireAsync<bool>(
            "SELECT m.le < li.compte_le FROM ligne_inventaire_mouvement m JOIN ligne_inventaire li ON li.id = m.ligne_id WHERE li.id = @li", ("li", inv.Lignes[0])));
        var mouvements = new MouvementsComptageSql(copie.Source);
        var q = Assert.Single(await mouvements.ListerAsync(inv.Id));
        await mouvements.RepondreAsync(inv.Id, q.Id, RegleMouvementsComptage.Comptees, 1, u,
            new JournalDansTransaction("inventaire_mouvement_pendant_comptage", "ligne_inventaire", inv.Lignes[0], new Dictionary<string, object?>(), null));
        Assert.Equal(-1, Assert.Single(await mouvements.ListerAsync(inv.Id)).Correction);   // écart : 5 − 1 − 4 = 0, la boîte n'est retirée qu'une fois
    }

    /// <summary>
    /// Avant : une vente qui commençait pendant l'enregistrement d'un compte était datée du début de sa transaction (avant le compte) alors
    /// que le stock relu ne la contenait pas : question posée à tort. Maintenant : le mouvement attend le compte et est daté après.
    /// </summary>
    [FactSql]
    public async Task Vente_pendant_l_enregistrement_du_compte_datee_apres_sans_question()
    {
        var d = copie.Donnees;
        var u = await d.UtilisateurAsync();
        var lot = await d.LotAsync(await d.ProduitAsync(), 5);
        var inv = await d.InventaireAsync(u, (lot, 5));
        await using var comptage = await copie.Verif.OpenConnectionAsync();
        await using var tx = await comptage.BeginTransactionAsync();
        await ExecuterAsync(comptage, tx, "SELECT 1 FROM lot WHERE id = @l FOR SHARE", ("l", lot));

        var vente = d.ExecuterAsync("""
            INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (@l, 'vente', -1, 'ESSAI-234 ordre', @u);
            UPDATE lot SET quantite_disponible = quantite_disponible - 1 WHERE id = @l;
            """, ("l", lot), ("u", u));
        await Task.Delay(1500);
        await ExecuterAsync(comptage, tx, "UPDATE ligne_inventaire SET compte_le = clock_timestamp() WHERE id = @li", ("li", inv.Lignes[0]));
        Assert.False(vente.IsCompleted);   // le mouvement attend la fin de l'enregistrement du compte
        await tx.CommitAsync();
        await vente;

        Assert.True(await d.LireAsync<bool>(
            "SELECT m.le > li.compte_le FROM ligne_inventaire_mouvement m JOIN ligne_inventaire li ON li.id = m.ligne_id WHERE li.id = @li", ("li", inv.Lignes[0])));
        Assert.Empty(await new MouvementsComptageSql(copie.Source).ListerAsync(inv.Id));
    }

    /// <summary>
    /// Avant : la clôture ne revérifiait pas les questions sous ses verrous ; un mouvement arrivé après le calcul des écarts était ignoré.
    /// Maintenant : question sans réponse ou correction changée : refus ; écart à jour : clôture.
    /// </summary>
    [FactSql]
    public async Task Cloture_reverifie_les_questions_et_corrections_sous_verrou()
    {
        var d = copie.Donnees;
        var u = await d.UtilisateurAsync();
        var lot = await d.LotAsync(await d.ProduitAsync(), 5);
        var inv = await d.InventaireAsync(u, (lot, 5));
        var sql = new InventairesSql(copie.Source);
        await d.ExecuterAsync("""
            INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (@l, 'vente', -1, 'ESSAI-234 clôture', @u);
            UPDATE lot SET quantite_disponible = 4 WHERE id = @l;
            """, ("l", lot), ("u", u));
        await sql.EnregistrerComptageAsync(inv.Lignes[0], 5, null, u);   // compte 5, stock relu 4, question en attente

        var attente = await Assert.ThrowsAsync<RegleMetierException>(() => sql.TerminerAsync(inv.Id,
            [new Pharma.Application.Stock.DecisionLigne(inv.Lignes[0], 1, 0m, DecisionEcart.Ajuste, 5, 4)], u));
        Assert.Equal(RegleMouvementsComptage.ChampQuestions, attente.Champ);

        var mouvements = new MouvementsComptageSql(copie.Source);
        var q = Assert.Single(await mouvements.ListerAsync(inv.Id));
        await mouvements.RepondreAsync(inv.Id, q.Id, RegleMouvementsComptage.Comptees, 1, u,
            new JournalDansTransaction("inventaire_mouvement_pendant_comptage", "ligne_inventaire", inv.Lignes[0], new Dictionary<string, object?>(), null));
        // Écart calculé sans la correction (−1) : refus ; écart à jour (5 − 1 − 4 = 0) : clôture
        var perimee = await Assert.ThrowsAsync<RegleMetierException>(() => sql.TerminerAsync(inv.Id,
            [new Pharma.Application.Stock.DecisionLigne(inv.Lignes[0], 1, 0m, DecisionEcart.Ajuste, 5, 4)], u));
        Assert.Contains("pendant la clôture", perimee.Message);
        await sql.TerminerAsync(inv.Id, [new Pharma.Application.Stock.DecisionLigne(inv.Lignes[0], 0, 0m, DecisionEcart.Conforme, 5, 4)], u);
        Assert.Equal("termine", await d.LireAsync<string>("SELECT statut FROM inventaire WHERE id = @i", ("i", inv.Id)));
    }

    /// <summary>
    /// Avant : à l'écriture, l'instance choisie et l'instance échue n'étaient pas revérifiées sous verrou (échue entre la lecture et
    /// l'écriture : boîtes ajoutées, refus de limite sans renvoi vers l'échue). Maintenant : mêmes refus que la lecture.
    /// </summary>
    [FactSql]
    public async Task Instance_devenue_echue_refusee_sous_verrou_et_limite_renvoie_vers_elle()
    {
        var (u, patient, produit, lot, _) = await PreparerAsync();
        var sql = new VentesEnInstanceSql(copie.Source);
        var prise = await sql.EcrirePriseAsync(Prise(patient, produit, lot, u, 1, null), Journal);
        await copie.Donnees.ExecuterAsync("UPDATE vente_instance SET date_limite = current_date - 1 WHERE id = @i", ("i", prise.InstanceId));

        var ajout = await Assert.ThrowsAsync<RegleMetierException>(() =>
            sql.EcrirePriseAsync(Prise(patient, produit, lot, u, 1, null) with { InstanceId = prise.InstanceId, Nouvelle = false }, Journal));
        Assert.Contains("a dépassé sa date limite", ajout.Message);
        var nouvelle = await Assert.ThrowsAsync<RegleMetierException>(() => sql.EcrirePriseAsync(Prise(patient, produit, lot, u, 1, null), Journal));
        Assert.Contains($"instance échue ({prise.Numero}", nouvelle.Message);
        Assert.Equal(2, await copie.Donnees.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lot)));
    }

    /// <summary>
    /// Avant : sur une base sans le script 234, des boîtes scannées à la prise faisaient échouer la base (erreur 500).
    /// Maintenant : scan non obligatoire : boîtes ignorées, seule la quantité sort ; scan obligatoire : refus clair.
    /// </summary>
    [FactSql]
    public async Task Base_sans_le_234_boites_ignorees_ou_refus_clair()
    {
        var (u, patient, produit, lot, boites) = await PreparerAsync();
        var d = copie.Donnees;
        var sql = new VentesEnInstanceSql(copie.Source);
        await d.ExecuterAsync("ALTER TABLE vente_instance_boite RENAME TO vente_instance_boite_essai");
        try
        {
            var prise = await sql.EcrirePriseAsync(Prise(patient, produit, lot, u, 1, [boites[0]]), Journal);
            Assert.Equal("en_stock", await StatutAsync(boites[0]));
            Assert.Equal(2, await d.LireAsync<int>("SELECT quantite_disponible FROM lot WHERE id = @l", ("l", lot)));

            await d.ExecuterAsync("INSERT INTO parametre_tracabilite (id, boite_obligatoire) VALUES (1, true) ON CONFLICT (id) DO UPDATE SET boite_obligatoire = true");
            var refus = await Assert.ThrowsAsync<RegleMetierException>(() =>
                sql.EcrirePriseAsync(Prise(patient, produit, lot, u, 1, [boites[1]]) with { InstanceId = prise.InstanceId, Nouvelle = false }, Journal));
            Assert.Contains("script 234", refus.Message);
            Assert.Equal("boites", refus.Champ);
        }
        finally
        {
            await d.ExecuterAsync("UPDATE parametre_tracabilite SET boite_obligatoire = false WHERE id = 1");
            await d.ExecuterAsync("ALTER TABLE vente_instance_boite_essai RENAME TO vente_instance_boite");
        }
    }
}
