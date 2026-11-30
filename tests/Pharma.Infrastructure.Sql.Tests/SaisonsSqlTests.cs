using Pharma.Application.Achats;
using Pharma.Domain.Achats;
using Pharma.Infrastructure.Achats;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Commandes saisonnières (script 191) sur une copie jetable : réglages de départ et écritures, coefficients par famille, lecture des produits
/// (stock vendable, commandes en cours, délai du catalogue, rupture chez un grossiste, produit bloqué à l'achat), historique des ventes par saison,
/// et rupture chez tous les grossistes. Le plan complet de bout en bout est dans <see cref="SaisonsPlanSqlTests"/> (copie à part).
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class SaisonsSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private SaisonsSql Depot => new(copie.Source);

    [FactSql]
    public async Task Les_reglages_de_depart_sont_ceux_de_la_decision_du_titulaire()
    {
        var p = await Depot.ParametresAsync();
        Assert.Equal(new ParametresSaisons(0.50m, 3.00m, 30, 365, 30, 3, 6, 30), p);   // horizon de 30 jours (script 193)
        var saisons = await Depot.SaisonsAsync();
        Assert.Equal(8, saisons.Count);
        Assert.Equal(["ete", "hiver", "ramadan"], saisons.Where(s => s.Actif).Select(s => s.Code).Order(StringComparer.Ordinal).ToArray());
        var ramadan = saisons.Single(s => s.Code == "ramadan");
        Assert.Equal(("mobile", "ramadan", 0, 30), (ramadan.TypeDates, ramadan.Evenement, ramadan.DecalageJours, ramadan.DureeJours));
        Assert.Equal((6, 1, 8, 31), (saisons.Single(s => s.Code == "ete").DebutMois!.Value, saisons.Single(s => s.Code == "ete").DebutJour!.Value,
            saisons.Single(s => s.Code == "ete").FinMois!.Value, saisons.Single(s => s.Code == "ete").FinJour!.Value));
        Assert.Equal(8, saisons.Select(s => s.Ordre).Distinct().Count());
    }

    [FactSql]
    public async Task Les_reglages_et_les_saisons_s_enregistrent_et_se_relisent()
    {
        await Depot.EnregistrerParametresAsync(new ParametresSaisons(0.6m, 4m, 45, 200, 20, 2, 10, 60));
        Assert.Equal(new ParametresSaisons(0.6m, 4m, 45, 200, 20, 2, 10, 60), await Depot.ParametresAsync());

        var printemps = (await Depot.SaisonsAsync()).Single(s => s.Code == "printemps");
        await Depot.EnregistrerSaisonAsync(printemps with { Actif = true, DebutMois = 2, DebutJour = 15, AvanceJours = 40 });
        var relu = (await Depot.SaisonsAsync()).Single(s => s.Code == "printemps");
        Assert.Equal((true, 2, 15, 40), (relu.Actif, relu.DebutMois!.Value, relu.DebutJour!.Value, relu.AvanceJours!.Value));

        // Passer une saison fixe en saison mobile remet à vide les dates fixes (la base exige l'un ou l'autre jeu de colonnes)
        await Depot.EnregistrerSaisonAsync(relu with { TypeDates = DefinitionSaison.Mobile, Evenement = "aid_adha", DecalageJours = -5, DureeJours = 8, AvanceJours = null });
        var mobile = (await Depot.SaisonsAsync()).Single(s => s.Code == "printemps");
        Assert.Equal(("mobile", "aid_adha", -5, 8, null, null), (mobile.TypeDates, mobile.Evenement, mobile.DecalageJours, mobile.DureeJours, mobile.DebutMois, mobile.AvanceJours));

        await Assert.ThrowsAnyAsync<Exception>(() => Depot.EnregistrerParametresAsync(new ParametresSaisons(CoefficientMin: 2m)));   // la base refuse aussi
        await Assert.ThrowsAnyAsync<Exception>(() => Depot.EnregistrerParametresAsync(new ParametresSaisons(HorizonJours: 6)));
        await Assert.ThrowsAnyAsync<Exception>(() => Depot.EnregistrerParametresAsync(new ParametresSaisons(HorizonJours: 91)));
    }

    [FactSql]
    public async Task La_date_annoncee_s_enregistre_se_remplace_et_se_retire()
    {
        var utilisateur = await copie.Donnees.UtilisateurAsync();
        await Depot.EnregistrerCorrectionAsync(new CorrectionSaison("ramadan", 1447, new DateOnly(2026, 2, 19)), utilisateur);
        await Depot.EnregistrerCorrectionAsync(new CorrectionSaison("ramadan", 1447, new DateOnly(2026, 2, 20)), utilisateur);
        var c = Assert.Single(await Depot.CorrectionsAsync());
        Assert.Equal(new CorrectionSaison("ramadan", 1447, new DateOnly(2026, 2, 20)), c);
        await Depot.SupprimerCorrectionAsync("ramadan", 1447);
        Assert.Empty(await Depot.CorrectionsAsync());
    }

    [FactSql]
    public async Task Les_coefficients_de_famille_sont_remplaces_par_saison_sur_les_categories_et_les_classes()
    {
        var familles = await Depot.FamillesAsync();
        Assert.Contains(familles, f => f is { Type: "categorie", Code: "dermo_cosmetique" });
        Assert.Contains(familles, f => f is { Type: "classe", Code: "antibiotiques" });

        await Depot.RemplacerCoefficientsAsync("hiver",
        [
            new("hiver", FamilleProduit.Categorie, "dermo_cosmetique", 1.8m),
            new("hiver", FamilleProduit.Classe, "antibiotiques", 2.4m)
        ]);
        await Depot.RemplacerCoefficientsAsync("ete", [new("ete", FamilleProduit.Categorie, "hygiene", 1.3m)]);
        var tous = await Depot.CoefficientsFamilleAsync();
        Assert.Equal(3, tous.Count);
        Assert.Equal(2.4m, tous.Single(x => x is { SaisonCode: "hiver", Type: "classe" }).Coefficient);

        // Remplacer : ce qui n'est plus donné disparaît, les autres saisons restent
        await Depot.RemplacerCoefficientsAsync("hiver", []);
        Assert.Equal(["ete"], (await Depot.CoefficientsFamilleAsync()).Select(x => x.SaisonCode).Distinct().ToArray());
        await Depot.RemplacerCoefficientsAsync("ete", []);
    }

    private Task<long> VenteAsync(long produit, long utilisateur, DateTime quand, int quantite = 1, string statut = "validee") =>
        VenteAsync(copie, produit, utilisateur, quand, quantite, statut);

    internal static async Task<long> VenteAsync(CopieSql copie, long produit, long utilisateur, DateTime quand, int quantite = 1, string statut = "validee")
    {
        var numero = $"V-SAISON-{Donnees.Suivant()}";
        var vente = await copie.Donnees.InsererAsync(
            "INSERT INTO vente (numero, date_vente, utilisateur_id, type, montant_total, part_patient, statut) VALUES (@n, @d, @u, 'libre', 100, 100, @s) RETURNING id",
            ("n", numero), ("d", quand), ("u", utilisateur), ("s", statut));
        // Une ligne de produit porte toujours un lot (contrainte ck_ligne_vente_produit_ou_prestation) : le premier lot du produit, sinon un lot vide
        var lot = await copie.Donnees.InsererAsync("SELECT coalesce(min(id), 0) FROM lot WHERE produit_id = @p", ("p", produit));
        if (lot == 0) lot = await copie.Donnees.LotAsync(produit, 0);
        await copie.Donnees.ExecuterAsync("INSERT INTO ligne_vente (vente_id, produit_id, lot_id, quantite, prix_unitaire, montant_patient) VALUES (@v, @p, @l, @q, 100, 100)",
            ("v", vente), ("p", produit), ("l", lot), ("q", quantite));
        return vente;
    }

    [FactSql]
    public async Task Les_produits_a_planifier_portent_stock_commandes_delai_et_rupture()
    {
        var u = await copie.Donnees.UtilisateurAsync();
        var gros = await copie.Donnees.FournisseurAsync();
        var p1 = await copie.Donnees.ProduitAsync();      // vendu, stock vendable 12 (le lot bloqué et le lot périmé ne comptent pas)
        var p2 = await copie.Donnees.ProduitAsync();      // jamais vendu : absent
        var p3 = await copie.Donnees.ProduitAsync();      // vendu mais bloqué à l'achat : absent
        var p4 = await copie.Donnees.ProduitAsync();      // vendu, vente annulée seulement : absent
        await copie.Donnees.LotAsync(p1, 12);
        await copie.Donnees.LotAsync(p1, 7, bloque: true);
        await copie.Donnees.LotAsync(p1, 5, peremption: DateOnly.FromDateTime(DateTime.Today).AddDays(-3));
        await copie.Donnees.ExecuterAsync("UPDATE produit SET bloque_achat = true, motif_blocage = 'Essai' WHERE id = @p", ("p", p3));
        await VenteAsync(p1, u, DateTime.UtcNow.AddDays(-100), 10);   // 18 boîtes sur les 100 jours depuis sa première vente
        await VenteAsync(p1, u, DateTime.UtcNow.AddDays(-10), 8);
        await VenteAsync(p3, u, DateTime.UtcNow.AddDays(-10), 9);
        await VenteAsync(p4, u, DateTime.UtcNow.AddDays(-10), 9, statut: "annulee");

        // Commandes : un brouillon (10 boîtes), une reçue en partie (20 commandées, 8 reçues : 12 restent), une annulée (ignorée)
        async Task Commande(string statut, int commandee, int recue)
        {
            var c = await copie.Donnees.InsererAsync("INSERT INTO commande_fournisseur (fournisseur_id, numero, statut) VALUES (@f, @n, @s) RETURNING id",
                ("f", gros), ("n", $"CMD-SAISON-{Donnees.Suivant()}"), ("s", statut));
            await copie.Donnees.ExecuterAsync("INSERT INTO ligne_commande (commande_id, produit_id, qte_commandee, qte_recue, prix_achat_ht) VALUES (@c, @p, @q, @r, 50)",
                ("c", c), ("p", p1), ("q", commandee), ("r", recue));
        }
        await Commande("brouillon", 10, 0);
        await Commande("recue_partielle", 20, 8);
        await Commande("annulee", 99, 0);

        // Catalogue d'un grossiste : délai de 6 jours ; rupture de 20 jours terminée
        await copie.Donnees.ExecuterAsync("INSERT INTO catalogue_grossiste (fournisseur_id, produit_id, prix_ht, disponible, delai_jours) VALUES (@f, @p, 50, true, 6)", ("f", gros), ("p", p1));
        await copie.Donnees.ExecuterAsync("INSERT INTO rupture_grossiste (fournisseur_id, produit_id, debut, fin) VALUES (@f, @p, now() - interval '40 days', now() - interval '20 days')",
            ("f", gros), ("p", p1));

        var produits = await Depot.ProduitsAsync(new ParametresSaisons());
        var x = Assert.Single(produits, p => p.ProduitId == p1);
        Assert.DoesNotContain(produits, p => p.ProduitId == p2 || p.ProduitId == p3 || p.ProduitId == p4);
        Assert.Equal(12, x.Stock);
        Assert.Equal(22, x.EnCours);
        Assert.Equal(6, x.DelaiGrossisteJours);
        Assert.Equal(20, x.RuptureLaPlusLongueJours);
        Assert.Equal(18m, x.Ventes);
        Assert.InRange(x.JoursObservation, 99, 101);   // jours depuis la première vente (période disponible du produit)
        Assert.Equal(0.18m, Math.Round(x.ConsoJour!.Value, 2));
        Assert.Equal("medicament", x.Categorie);

        // La rupture n'est plus comptée hors de la fenêtre réglée (10 jours : la rupture a pris fin il y a 20 jours)
        Assert.Equal(0, Assert.Single(await Depot.ProduitsAsync(new ParametresSaisons(RuptureFenetreJours: 10)), p => p.ProduitId == p1).RuptureLaPlusLongueJours);
    }

    [FactSql]
    public async Task Les_ventes_sont_celles_des_365_derniers_jours_et_la_periode_ne_depasse_pas_un_an()
    {
        var u = await copie.Donnees.UtilisateurAsync();
        var ancien = await copie.Donnees.ProduitAsync();      // vendu depuis longtemps : 365 jours d'observation, seules les ventes de l'année comptent
        var recent = await copie.Donnees.ProduitAsync();      // vendu depuis 70 jours seulement
        var tresRecent = await copie.Donnees.ProduitAsync();  // vendu depuis 20 jours : présent, mais sans consommation (moins de 60 jours)
        var oublie = await copie.Donnees.ProduitAsync();      // dernière vente il y a plus d'un an : absent
        await VenteAsync(ancien, u, DateTime.UtcNow.AddDays(-500), 50);
        await VenteAsync(ancien, u, DateTime.UtcNow.AddDays(-200), 30);
        await VenteAsync(ancien, u, DateTime.UtcNow.AddDays(-5), 5);
        await VenteAsync(recent, u, DateTime.UtcNow.AddDays(-70), 7);
        await VenteAsync(recent, u, DateTime.UtcNow.AddDays(-3), 3);
        await VenteAsync(tresRecent, u, DateTime.UtcNow.AddDays(-20), 40);
        await VenteAsync(oublie, u, DateTime.UtcNow.AddDays(-400), 20);

        var produits = await Depot.ProduitsAsync(new ParametresSaisons());
        var a = Assert.Single(produits, x => x.ProduitId == ancien);
        Assert.Equal((35m, 365), (a.Ventes, a.JoursObservation));   // 30 + 5 boîtes ; la vente d'il y a 500 jours est hors de l'année
        Assert.Equal(35m / 365m, a.ConsoJour);
        var r = Assert.Single(produits, x => x.ProduitId == recent);
        Assert.Equal(10m, r.Ventes);
        Assert.InRange(r.JoursObservation, 69, 71);
        Assert.NotNull(r.ConsoJour);
        var t = Assert.Single(produits, x => x.ProduitId == tresRecent);
        Assert.Null(t.ConsoJour);   // moins de 60 jours de ventes
        Assert.DoesNotContain(produits, x => x.ProduitId == oublie);
    }

    [FactSql]
    public async Task La_rupture_n_allonge_l_avance_que_chez_tous_les_grossistes_connus_en_meme_temps()
    {
        var u = await copie.Donnees.UtilisateurAsync();
        var g1 = await copie.Donnees.FournisseurAsync();
        var g2 = await copie.Donnees.FournisseurAsync();
        var seul = await copie.Donnees.ProduitAsync();       // un seul grossiste, rupture de 20 jours : règle d'origine
        var un = await copie.Donnees.ProduitAsync();         // deux grossistes, rupture chez un seul : aucun allongement
        var deux = await copie.Donnees.ProduitAsync();       // deux grossistes en rupture ensemble pendant 15 jours
        foreach (var produit in new[] { seul, un, deux }) await VenteAsync(produit, u, DateTime.UtcNow.AddDays(-100), 10);
        async Task Catalogue(long f, long produit) =>
            await copie.Donnees.ExecuterAsync("INSERT INTO catalogue_grossiste (fournisseur_id, produit_id, prix_ht, disponible) VALUES (@f, @p, 50, true)", ("f", f), ("p", produit));
        async Task Rupture(long f, long produit, int debut, int? fin) =>
            await copie.Donnees.ExecuterAsync("INSERT INTO rupture_grossiste (fournisseur_id, produit_id, debut, fin) VALUES (@f, @p, now() - make_interval(days => @d), CASE WHEN @e::int IS NULL THEN NULL ELSE now() - make_interval(days => @e::int) END)",
                ("f", f), ("p", produit), ("d", debut), ("e", (object?)fin ?? DBNull.Value));
        await Catalogue(g1, seul);
        await Rupture(g1, seul, 40, 20);
        await Catalogue(g1, un); await Catalogue(g2, un);
        await Rupture(g1, un, 40, 5);
        await Catalogue(g1, deux); await Catalogue(g2, deux);
        await Rupture(g1, deux, 40, 5);
        await Rupture(g2, deux, 20, null);

        var produits = await Depot.ProduitsAsync(new ParametresSaisons());
        Assert.Equal((20, 1), (produits.Single(x => x.ProduitId == seul).RuptureLaPlusLongueJours, produits.Single(x => x.ProduitId == seul).Grossistes));
        Assert.Equal((0, 2), (produits.Single(x => x.ProduitId == un).RuptureLaPlusLongueJours, produits.Single(x => x.ProduitId == un).Grossistes));
        Assert.Equal((15, 2), (produits.Single(x => x.ProduitId == deux).RuptureLaPlusLongueJours, produits.Single(x => x.ProduitId == deux).Grossistes));
    }
}

/// <summary>
/// Plan saisonnier complet de bout en bout, sur sa propre copie jetable : le plan compte tous les produits vendus de l'officine
/// (« sans coefficient », « trop récents »), donc les produits laissés par les autres tests des saisons fausseraient ces comptes.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class SaisonsPlanSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private SaisonsSql Depot => new(copie.Source);

    private Task<long> VenteAsync(long produit, long utilisateur, DateTime quand, int quantite = 1) =>
        SaisonsSqlTests.VenteAsync(copie, produit, utilisateur, quand, quantite);

    [FactSql]
    public async Task Le_plan_de_bout_en_bout_donne_coefficient_famille_et_produits_sans_coefficient()
    {
        var u = await copie.Donnees.UtilisateurAsync();
        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);
        var debut = aujourdhui.AddDays(20);
        var fin = debut.AddDays(29);
        // Saison d'essai à dates fixes qui commence dans 20 jours et dure 30 jours (avance de 30 jours : la préparation a commencé)
        await Depot.EnregistrerSaisonAsync(new DefinitionSaison("hiver", "Hiver", null, true, DefinitionSaison.Fixe, debut.Month, debut.Day, fin.Month, fin.Day, null, null, null, null));
        foreach (var autre in new[] { "ete", "ramadan" })
        {
            var s = (await Depot.SaisonsAsync()).Single(x => x.Code == autre);
            await Depot.EnregistrerSaisonAsync(s with { Actif = false });
        }

        var avecHistorique = await copie.Donnees.ProduitAsync();
        var sansHistorique = await copie.Donnees.ProduitAsync();
        var sansCoefficient = await copie.Donnees.ProduitAsync();
        await copie.Donnees.LotAsync(avecHistorique, 5);
        await copie.Donnees.LotAsync(sansHistorique, 3);
        await copie.Donnees.LotAsync(sansCoefficient, 3);
        await copie.Donnees.ExecuterAsync("UPDATE produit SET categorie = 'dermo_cosmetique' WHERE id = @p", ("p", sansHistorique));

        // Historique : 1 200 jours de ventes, 2 boîtes par jour, 4 par jour pendant la saison de chacune des 5 dernières années
        await copie.Donnees.ExecuterAsync("""
            WITH jours AS (SELECT (current_date - g)::date AS jour FROM generate_series(1, 1200) g),
            ventes AS (
                INSERT INTO vente (numero, date_vente, utilisateur_id, type, montant_total, part_patient, statut)
                SELECT 'V-HIST-' || to_char(jour, 'YYYYMMDD'), jour + time '11:00', @u, 'libre', 100, 100, 'validee' FROM jours RETURNING id, numero, date_vente)
            INSERT INTO ligne_vente (vente_id, produit_id, lot_id, quantite, prix_unitaire, montant_patient)
            SELECT v.id, @p, (SELECT min(id) FROM lot WHERE produit_id = @p), CASE WHEN EXISTS (SELECT 1 FROM generate_series(0, 5) k
                                               WHERE v.date_vente::date BETWEEN (@debut::date - k * interval '1 year')::date AND (@fin::date - k * interval '1 year')::date) THEN 4 ELSE 2 END, 100, 100
            FROM ventes v
            """, ("u", u), ("p", avecHistorique), ("debut", debut), ("fin", fin));
        // Le produit sans historique ne se vend que depuis 70 jours (au moins 60 : sa consommation moyenne se calcule sur la période disponible)
        for (var j = 1; j <= 70; j++) await VenteAsync(sansHistorique, u, DateTime.UtcNow.AddDays(-j), 2);
        for (var j = 1; j <= 70; j++) await VenteAsync(sansCoefficient, u, DateTime.UtcNow.AddDays(-j), 2);
        // Un produit vendu depuis 20 jours seulement : trop récent, aucune suggestion et l'écran le signale
        var tropRecent = await copie.Donnees.ProduitAsync();
        await copie.Donnees.LotAsync(tropRecent, 3);
        for (var j = 1; j <= 20; j++) await VenteAsync(tropRecent, u, DateTime.UtcNow.AddDays(-j), 2);
        await Depot.RemplacerCoefficientsAsync("hiver", [new("hiver", FamilleProduit.Categorie, "dermo_cosmetique", 1.5m)]);

        var calcul = new CalculerPlanSaisonnier(Depot, new HorlogeSql(aujourdhui), new CacheHistoriqueSaisons());
        var plan = await calcul.ExecuterAsync();

        var saison = Assert.Single(plan.Saisons);
        Assert.Equal((debut, fin), (saison.Debut, saison.Fin));
        var a = Assert.Single(plan.Produits, p => p.ProduitId == avecHistorique);
        Assert.Equal(RegleSaisonniere.SourceHistorique, a.SourceCoefficient);
        Assert.InRange(a.Coefficient, 1.5m, 2.3m);   // 4 par jour en saison contre un peu plus de 2 en moyenne sur l'année
        Assert.True(a.PreparationCommencee);
        Assert.Contains("2 années", a.Explication.Replace("3 années", "2 années"));   // deux ou trois années d'historique selon la date du jour
        var f = Assert.Single(plan.Produits, p => p.ProduitId == sansHistorique);
        Assert.Equal((RegleSaisonniere.SourceFamille, 1.5m), (f.SourceCoefficient, f.Coefficient));
        Assert.DoesNotContain(plan.Produits, p => p.ProduitId == sansCoefficient);
        Assert.Equal(1, saison.SansCoefficient);   // le produit sans historique ni coefficient de famille est signalé, sans suggestion
        Assert.Equal(1, saison.TropRecents);       // le produit vendu depuis moins de 60 jours aussi, à part
        Assert.DoesNotContain(plan.Produits, p => p.ProduitId == tropRecent);
        Assert.Equal(30, f.HorizonJours);
    }

    private sealed class HorlogeSql(DateOnly aujourdhui) : Pharma.Application.Commun.IHorloge
    {
        public DateTime MaintenantUtc => aujourdhui.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc);
        public DateOnly Aujourdhui => aujourdhui;
    }
}
