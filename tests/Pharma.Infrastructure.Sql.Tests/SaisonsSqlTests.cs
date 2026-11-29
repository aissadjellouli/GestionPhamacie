using Pharma.Application.Achats;
using Pharma.Domain.Achats;
using Pharma.Infrastructure.Achats;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Commandes saisonnières (script 191) sur une copie jetable : réglages de départ et écritures, coefficients par famille, lecture des produits
/// (stock vendable, commandes en cours, délai du catalogue, rupture chez un grossiste, produit bloqué à l'achat), historique des ventes par saison,
/// et le plan complet de bout en bout (coefficient d'après les ventes, famille sans historique, produit sans coefficient).
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class SaisonsSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private SaisonsSql Depot => new(copie.Source);

    [FactSql]
    public async Task Les_reglages_de_depart_sont_ceux_de_la_decision_du_titulaire()
    {
        var p = await Depot.ParametresAsync();
        Assert.Equal(new ParametresSaisons(0.50m, 3.00m, 30, 365, 30, 3, 6), p);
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
        await Depot.EnregistrerParametresAsync(new ParametresSaisons(0.6m, 4m, 45, 200, 20, 2, 10));
        Assert.Equal(new ParametresSaisons(0.6m, 4m, 45, 200, 20, 2, 10), await Depot.ParametresAsync());

        var printemps = (await Depot.SaisonsAsync()).Single(s => s.Code == "printemps");
        await Depot.EnregistrerSaisonAsync(printemps with { Actif = true, DebutMois = 2, DebutJour = 15, AvanceJours = 40 });
        var relu = (await Depot.SaisonsAsync()).Single(s => s.Code == "printemps");
        Assert.Equal((true, 2, 15, 40), (relu.Actif, relu.DebutMois!.Value, relu.DebutJour!.Value, relu.AvanceJours!.Value));

        // Passer une saison fixe en saison mobile remet à vide les dates fixes (la base exige l'un ou l'autre jeu de colonnes)
        await Depot.EnregistrerSaisonAsync(relu with { TypeDates = DefinitionSaison.Mobile, Evenement = "aid_adha", DecalageJours = -5, DureeJours = 8, AvanceJours = null });
        var mobile = (await Depot.SaisonsAsync()).Single(s => s.Code == "printemps");
        Assert.Equal(("mobile", "aid_adha", -5, 8, null, null), (mobile.TypeDates, mobile.Evenement, mobile.DecalageJours, mobile.DureeJours, mobile.DebutMois, mobile.AvanceJours));

        await Assert.ThrowsAnyAsync<Exception>(() => Depot.EnregistrerParametresAsync(new ParametresSaisons(CoefficientMin: 2m)));   // la base refuse aussi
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

    private async Task<long> VenteAsync(long produit, long utilisateur, DateTime quand, int quantite = 1, string statut = "validee")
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
        await VenteAsync(p1, u, DateTime.UtcNow.AddDays(-10), 18);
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
        Assert.Equal(0.2m, Math.Round(x.ConsoJour, 1));   // 18 boîtes sur 90 jours
        Assert.Equal("medicament", x.Categorie);

        // La rupture n'est plus comptée hors de la fenêtre réglée (10 jours : la rupture a pris fin il y a 20 jours)
        Assert.Equal(0, Assert.Single(await Depot.ProduitsAsync(new ParametresSaisons(RuptureFenetreJours: 10)), p => p.ProduitId == p1).RuptureLaPlusLongueJours);
    }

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
        // Le produit sans historique ne se vend que depuis 30 jours
        for (var j = 1; j <= 30; j++) await VenteAsync(sansHistorique, u, DateTime.UtcNow.AddDays(-j), 2);
        for (var j = 1; j <= 30; j++) await VenteAsync(sansCoefficient, u, DateTime.UtcNow.AddDays(-j), 2);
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
    }

    private sealed class HorlogeSql(DateOnly aujourdhui) : Pharma.Application.Commun.IHorloge
    {
        public DateTime MaintenantUtc => aujourdhui.ToDateTime(new TimeOnly(9, 0), DateTimeKind.Utc);
        public DateOnly Aujourdhui => aujourdhui;
    }
}
