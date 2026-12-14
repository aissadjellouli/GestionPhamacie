using Npgsql;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;
using Pharma.Infrastructure.Caisse;
using Pharma.Infrastructure.Lecture;
using Xunit.Abstractions;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Petit lot du 2026-12-12 (script 238 et décisions du titulaire) : raison du lot à la prise en instance ; vente rendue en entier non
/// comptée sur l'ancienne ordonnance ; lot ouvert à l'inventaire ; question posée à l'employé qui a compté ; pharmacie fermée contrôlée
/// dans la transaction de l'écriture de stock ; acceptation non appliquée (fiche déjà reliée) ; légère passée au logiciel complet ;
/// fiches reprises reliées au central ; mouvements gelés.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class PetitLot20261212SqlTests(CopieSql copie, ITestOutputHelper sortie) : IClassFixture<CopieSql>
{
    private Donnees D => copie.Donnees;

    [FactSql]
    public async Task Raison_du_lot_ecrite_avec_la_ligne_d_instance()
    {
        sortie.WriteLine("Copie : " + copie.Nom);
        var (u, patient, produit) = (await D.UtilisateurAsync(), await D.PatientAsync(), await D.ProduitAsync());
        var lot = await D.LotAsync(produit, 4);
        var prise = new PriseAEcrire(patient, null, DateOnly.FromDateTime(DateTime.Today).AddDays(10), null,
            [new LignePriseAEcrire(produit, "Produit Essai", lot, "LOT-ESSAI", 1, 100m, null, Domain.Ventes.RaisonLot.Abimee)], u, new ParametresInstance(), false);
        var e = await new VentesEnInstanceSql(copie.Source).EcrirePriseAsync(prise,
            x => new JournalDansTransaction("instance_prise", "vente_instance", x.InstanceId, new Dictionary<string, object?>(), null));
        Assert.Equal("abimee", await D.LireAsync<string>("SELECT raison_lot FROM vente_instance_ligne WHERE instance_id = @i", ("i", e.InstanceId)));
    }

    /// <summary>Recommandation 7 des lots 3 à 5 : vente rendue par avoir dont TOUTES les boîtes sont revenues : plus comptée ; retour partiel : comptée.</summary>
    [FactSql]
    public async Task Vente_rendue_en_entier_non_comptee_sur_l_ancienne_ordonnance_retour_partiel_compte()
    {
        var (u, patient, produit) = (await D.UtilisateurAsync(), await D.PatientAsync(), await D.ProduitAsync());
        var lot = await D.LotAsync(produit, 10);
        var origine = await D.VenteValideeAsync(u, [new LigneEssai(lot, 1)], patient);
        var ordonnance = await D.InsererAsync("INSERT INTO ordonnance (patient_id, date_prescription, chemin_scan) VALUES (@p, current_date - 30, 'essai.pdf') RETURNING id",
            ("p", patient));
        await D.ExecuterAsync("UPDATE vente SET ordonnance_id = @o WHERE id = @v", ("o", ordonnance), ("v", origine.Id));
        var delivree = await D.VenteValideeAsync(u, [new LigneEssai(lot, 2)], patient);
        await D.ExecuterAsync("INSERT INTO delivrance_ancienne_ordonnance (ordonnance_id, vente_id, patient_id, par) VALUES (@o, @v, @p, @u)",
            ("o", ordonnance), ("v", delivree.Id), ("p", patient), ("u", u));
        var sql = new AnciennesOrdonnancesSql(copie.Source);
        async Task<int> Compteur() => (await sql.OrdonnanceAsync(ordonnance))!.Delivrances;
        Assert.Equal(1, await Compteur());

        var ligne = await D.LireAsync<long>("SELECT id FROM ligne_vente WHERE vente_id = @v", ("v", delivree.Id));
        var retour = await D.InsererAsync("INSERT INTO retour_client (vente_id, motif, utilisateur_id, valide_par) VALUES (@v, 'essai partiel', @u, @u) RETURNING id",
            ("v", delivree.Id), ("u", u));
        await D.ExecuterAsync("INSERT INTO retour_client_ligne (retour_id, ligne_vente_id, quantite, destination, montant) VALUES (@r, @l, 1, 'stock', 0)",
            ("r", retour), ("l", ligne));
        Assert.Equal(1, await Compteur());   // une boîte sur deux revenue : comptée

        await D.ExecuterAsync("INSERT INTO retour_client_ligne (retour_id, ligne_vente_id, quantite, destination, montant) VALUES (@r, @l, 1, 'stock', 0)",
            ("r", retour), ("l", ligne));
        Assert.Equal(0, await Compteur());   // toutes revenues : plus comptée
    }

    /// <summary>Recommandations 8 et 9 des lots 3 à 5 : vente vue dès l'ouverture du lot ; question à l'employé qui a compté.</summary>
    [FactSql]
    public async Task Vente_vue_des_l_ouverture_et_question_posee_a_l_employe_qui_a_compte()
    {
        var (a, b, produit) = (await D.UtilisateurAsync("Employé A Essai"), await D.UtilisateurAsync("Employé B Essai"), await D.ProduitAsync());
        var lot = await D.LotAsync(produit, 6);
        var inventaire = await D.InsererAsync("INSERT INTO inventaire (rayon, commence_par) VALUES (@r, @u) RETURNING id",
            ("r", "Rayon 238 " + Donnees.Suivant()), ("u", a));
        var ligne = await D.InsererAsync("INSERT INTO ligne_inventaire (inventaire_id, lot_id) VALUES (@i, @l) RETURNING id", ("i", inventaire), ("l", lot));
        var mouvements = new MouvementsComptageSql(copie.Source);
        await mouvements.NoterOuvertureAsync(ligne, a);
        await mouvements.NoterOuvertureAsync(ligne, a);   // une seule ouverture gardée
        Assert.Equal(1, await D.LireAsync<int>("SELECT count(*)::int FROM ligne_inventaire_ouverture WHERE ligne_id = @l", ("l", ligne)));

        // Vente pendant que A compte à la main (avant qu'il ait saisi) : notée dès l'ouverture
        await D.VenteValideeAsync(b, [new LigneEssai(lot, 1)]);
        await new InventairesSql(copie.Source).EnregistrerComptageAsync(ligne, 6, null, a);
        var q = Assert.Single(await mouvements.ListerAsync(inventaire));
        Assert.Equal(-1, q.Quantite);
        Assert.Equal([a], q.AttenduDe!.Select(x => x.Id));
        Assert.True(q.PourEmploye(a));
        Assert.False(q.PourEmploye(b));
        Assert.Equal("Employé A Essai", q.AttenduDeNoms);
        await D.ExecuterAsync("UPDATE inventaire SET statut = 'annule' WHERE id = @i", ("i", inventaire));
    }

    /// <summary>
    /// Point 4 de la relecture (« go point 4 » du 2026-12-12) : le lancement « pharmacie fermée » attend une écriture de stock en cours, puis
    /// toute écriture suivante est refusée par la base dans sa propre transaction ; l'ajustement d'un lot de la campagne passe.
    /// </summary>
    [FactSql]
    public async Task Pharmacie_fermee_le_lancement_attend_l_ecriture_en_cours_puis_la_base_refuse()
    {
        var (u, produit) = (await D.UtilisateurAsync(), await D.ProduitAsync());
        var lot = await D.LotAsync(produit, 5);
        await D.ExecuterAsync("UPDATE inventaire SET statut = 'annule' WHERE statut = 'en_cours'");

        await using var cx = await copie.Source.OpenConnectionAsync();
        await using var tx = await cx.BeginTransactionAsync();
        await using (var vente = new NpgsqlCommand("INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES ($1, 'vente', -1, 'ESSAI-238', $2)", cx, tx))
        {
            vente.Parameters.AddWithValue(lot);
            vente.Parameters.AddWithValue(u);
            await vente.ExecuteNonQueryAsync();
        }
        var campagnes = new CampagnesInventaireSql(copie.Source);
        var lancement = campagnes.CommencerAsync("fermee", u);
        await Task.Delay(800);
        Assert.False(lancement.IsCompleted);   // le lancement attend la fin de la vente commencée avant
        await tx.CommitAsync();
        var campagne = await lancement.WaitAsync(TimeSpan.FromSeconds(30));

        var refus = await Assert.ThrowsAsync<PostgresException>(() => D.ExecuterAsync(
            "INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (@l, 'vente', -1, 'ESSAI-238', @u)", ("l", lot), ("u", u)));
        Assert.Equal("P0001", refus.SqlState);
        Assert.StartsWith("Inventaire complet en cours, pharmacie fermée", refus.MessageText);

        var rayon = await D.InsererAsync("INSERT INTO inventaire (rayon, commence_par, campagne_id) VALUES (@r, @u, @c) RETURNING id",
            ("r", "Rayon 238 " + Donnees.Suivant()), ("u", u), ("c", campagne));
        await D.ExecuterAsync("INSERT INTO ligne_inventaire (inventaire_id, lot_id) VALUES (@i, @l)", ("i", rayon), ("l", lot));
        await D.ExecuterAsync("INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (@l, 'ajustement_inventaire', -1, 'ESSAI-238', @u)",
            ("l", lot), ("u", u));

        await campagnes.AnnulerAsync(campagne);
        await D.ExecuterAsync("INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES (@l, 'vente', -1, 'ESSAI-238', @u)",
            ("l", lot), ("u", u));
    }

    /// <summary>
    /// Recommandation 7 de H2-1 : acceptation non appliquée parce qu'une autre fiche est reliée à la même légère : la fiche le dit (journal
    /// une fois). Recommandation 1 de H2-6 : légère passée au logiciel complet : la fiche n'est plus « officine légère », reste reliée.
    /// </summary>
    [FactSql]
    public async Task Releve_acceptation_en_conflit_signalee_puis_legere_passee_remise_a_faux()
    {
        var u = await D.UtilisateurAsync();
        var (legere, relation) = (Guid.NewGuid(), Guid.NewGuid());
        var deja = await D.InsererAsync("INSERT INTO confrere (nom, cree_par, officine_reseau, equipe_tracodex) VALUES (@n, @u, @o, true) RETURNING id",
            ("n", "Fiche déjà reliée " + Donnees.Suivant()), ("u", u), ("o", legere));
        var attente = await D.InsererAsync(
            "INSERT INTO confrere (nom, cree_par, relation_legere, relation_etat, relation_maj) VALUES (@n, @u, @r, 'demandee', now()) RETURNING id",
            ("n", "Fiche en attente " + Donnees.Suivant()), ("u", u), ("r", relation));
        var sql = new DemandesConfrereReseauSql(copie.Source);
        var acceptee = new RelationLegereCentrale(relation, "acceptee", legere, "Légère Essai", null, "16", null, null, DateTime.UtcNow);
        Assert.Equal(1, await sql.AppliquerRelationsAsync([acceptee]));
        Assert.Equal(0, await sql.AppliquerRelationsAsync([acceptee]));   // déjà signalé : rien de plus
        Assert.Equal(deja, await D.LireAsync<long>("SELECT relation_conflit_id FROM confrere WHERE id = @c", ("c", attente)));
        Assert.Equal(1, await D.LireAsync<int>(
            "SELECT count(*)::int FROM journal_audit WHERE action = 'confrere_relation_legere_non_appliquee' AND enregistrement_id = @c", ("c", attente)));
        // La liste et la fiche nomment l'autre fiche (colonne de plus avant le total de la page)
        var nomAttente = await D.LireAsync<string>("SELECT nom FROM confrere WHERE id = @c", ("c", attente));
        var liste = await new EchangesOfficinesSql(copie.Source).ConfreresAsync(nomAttente, false, new DemandePage(1, 15));
        Assert.Equal(1, liste.Total);
        Assert.StartsWith("Fiche déjà reliée", liste.Lignes.Single().RelationConflit);

        // L'autre fiche déliée : la relève suivante applique l'acceptation et efface le conflit
        await D.ExecuterAsync("UPDATE confrere SET officine_reseau = NULL WHERE id = @c", ("c", deja));
        Assert.Equal(1, await sql.AppliquerRelationsAsync([acceptee]));
        Assert.True(await D.LireAsync<bool>("SELECT officine_legere AND relation_conflit_id IS NULL FROM confrere WHERE id = @c", ("c", attente)));

        // Légère passée au logiciel complet : fiche gardée reliée, plus « officine légère »
        Assert.Equal(1, await sql.AppliquerRelationsAsync([acceptee with { Passee = true }]));
        Assert.True(await D.LireAsync<bool>(
            "SELECT NOT officine_legere AND officine_reseau = @o AND relation_etat = 'acceptee' FROM confrere WHERE id = @c", ("c", attente), ("o", legere)));
        Assert.Equal(0, await sql.AppliquerRelationsAsync([acceptee with { Passee = true }]));
        // Relation retirée ensuite : fiche déliée (plus de demande en ligne)
        Assert.Equal(1, await sql.AppliquerRelationsAsync([acceptee with { Etat = "retiree", Passee = true, RetireePar = "equipee" }]));
        Assert.True(await D.LireAsync<bool>("SELECT officine_reseau IS NULL FROM confrere WHERE id = @c", ("c", attente)));
    }

    /// <summary>Recommandations 2 et 5 de H2-6 : fiches reprises reliées au central si la relation était acceptée ; nombre gelé gardé.</summary>
    [FactSql]
    public async Task Reprise_relie_les_fiches_dont_la_relation_etait_acceptee_et_garde_le_nombre_gele()
    {
        var u = await D.UtilisateurAsync();
        await D.ExecuterAsync("DELETE FROM legere_reprise");
        var sql = new RepriseLegereSql(copie.Source);
        await sql.NoterEtatAsync(RegleRepriseLegere.Disponible, 2, 1, default, 3);
        Assert.Equal(3, (await sql.LireAsync()).Geles);

        var (a, b) = (Guid.NewGuid(), Guid.NewGuid());
        var reprise = new RepriseCentrale("ok",
            [new ConfrereRepris(a, "Pharmacie Reliée " + Donnees.Suivant(), null, "16", null, "acceptee", 0m),
             new ConfrereRepris(b, "Pharmacie Retirée " + Donnees.Suivant(), null, "31", null, "retiree", 0m)],
            [new LigneReprise(Guid.NewGuid(), a, "echange", "donne", DateTime.UtcNow, "DEM-2026-00001", 10m, "confirme", null, null, null, null)]);
        await sql.AppliquerAsync(reprise, u, new JournalDansTransaction("legere_reprise", "legere_reprise", 1, new Dictionary<string, object?>(), null));
        Assert.Equal(1, await D.LireAsync<int>("SELECT count(*)::int FROM confrere WHERE officine_reseau = @o", ("o", a)));
        Assert.Equal(0, await D.LireAsync<int>("SELECT count(*)::int FROM confrere WHERE officine_reseau = @o", ("o", b)));
    }
}
