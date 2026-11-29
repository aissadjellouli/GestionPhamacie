using Pharma.Domain.Achats;
using Pharma.Domain.Commun;

namespace Pharma.Domain.Tests;

/// <summary>
/// Commandes saisonnières (script 191) : dates des saisons (fixes, mobiles par le calendrier hégirien, corrigées), coefficient de saison,
/// bornes, avance, besoin et quantité, absence d'historique. Les valeurs attendues des dates de Ramadan et de l'Aïd sont celles du
/// calendrier Umm al-Qura (le jour annoncé en Algérie peut différer d'un jour : d'où la correction du titulaire).
/// </summary>
public class SaisonsTests
{
    private static DefinitionSaison Ramadan(int decalage = 0, int duree = 30) =>
        new("ramadan", "Ramadan", null, true, DefinitionSaison.Mobile, null, null, null, null, CalendrierSaisons.Ramadan, decalage, duree, null);

    private static DefinitionSaison Fixe(string code, int dm, int dj, int fm, int fj) =>
        new(code, code, null, true, DefinitionSaison.Fixe, dm, dj, fm, fj, null, null, null, null);

    // ---- Calendrier hégirien -------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData("ramadan", 1445, 2024, 3, 11)]
    [InlineData("ramadan", 1446, 2025, 3, 1)]
    [InlineData("aid_adha", 1446, 2025, 6, 6)]
    [InlineData("hadj", 1446, 2025, 5, 28)]
    public void Les_evenements_mobiles_sont_calcules_par_le_calendrier_Umm_al_Qura(string evenement, int anneeHegirienne, int a, int m, int j) =>
        Assert.Equal(new DateOnly(a, m, j), CalendrierSaisons.JourEvenement(evenement, anneeHegirienne));

    [Fact]
    public void Une_annee_hors_du_calendrier_ne_donne_aucune_date_jamais_une_date_inventee()
    {
        Assert.Null(CalendrierSaisons.JourEvenement("ramadan", 1700));
        Assert.Empty(CalendrierSaisons.Fenetres(Ramadan(), new DateOnly(2150, 1, 1), new DateOnly(2150, 12, 31)));
        Assert.Empty(CalendrierSaisons.Fenetres(Ramadan(), new DateOnly(1500, 1, 1), new DateOnly(1500, 12, 31)));
    }

    [Fact]
    public void Ramadan_mobile_donne_sa_fenetre_de_30_jours_depuis_le_premier_jour()
    {
        var f = Assert.Single(CalendrierSaisons.Fenetres(Ramadan(), new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)));
        Assert.Equal(new DateOnly(2025, 3, 1), f.Debut);
        Assert.Equal(new DateOnly(2025, 3, 30), f.Fin);
        Assert.Equal(1446, f.Occurrence);
        Assert.False(f.Corrigee);
        Assert.Equal(new DateOnly(2025, 3, 1), f.EvenementCalcule);
        Assert.Equal(30, f.Jours);
    }

    [Fact]
    public void Le_jour_annonce_par_le_titulaire_remplace_le_jour_calcule_et_decale_la_saison()
    {
        var corrections = new Dictionary<int, DateOnly> { [1446] = new DateOnly(2025, 3, 2) };
        var f = Assert.Single(CalendrierSaisons.Fenetres(Ramadan(), new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), corrections));
        Assert.Equal(new DateOnly(2025, 3, 2), f.Debut);
        Assert.Equal(new DateOnly(2025, 3, 31), f.Fin);
        Assert.True(f.Corrigee);
        Assert.Equal(new DateOnly(2025, 3, 1), f.EvenementCalcule);   // le jour calculé reste connu pour afficher l'écart
    }

    [Fact]
    public void Une_correction_d_une_autre_annee_ne_change_pas_les_autres_annees()
    {
        var corrections = new Dictionary<int, DateOnly> { [1447] = new DateOnly(2026, 2, 19) };
        var f = Assert.Single(CalendrierSaisons.Fenetres(Ramadan(), new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31), corrections));
        Assert.Equal(new DateOnly(2025, 3, 1), f.Debut);
    }

    [Fact]
    public void Une_annee_civile_peut_contenir_deux_Ramadans()
    {
        var f = CalendrierSaisons.Fenetres(Ramadan(), new DateOnly(2030, 1, 1), new DateOnly(2030, 12, 31));
        Assert.Equal(2, f.Count);
        Assert.True(f[0].Debut < f[1].Debut);
        Assert.Equal(f[0].Occurrence + 1, f[1].Occurrence);
    }

    [Fact]
    public void Le_decalage_et_la_duree_deplacent_la_fenetre_Aid_el_Adha_une_semaine_avant()
    {
        var aid = new DefinitionSaison("aid_adha", "Aïd", null, true, DefinitionSaison.Mobile, null, null, null, null, CalendrierSaisons.AidAdha, -7, 10, null);
        var f = Assert.Single(CalendrierSaisons.Fenetres(aid, new DateOnly(2025, 1, 1), new DateOnly(2025, 12, 31)));
        Assert.Equal(new DateOnly(2025, 5, 30), f.Debut);
        Assert.Equal(new DateOnly(2025, 6, 8), f.Fin);
    }

    [Fact]
    public void Une_saison_fixe_a_ses_dates_et_l_hiver_passe_l_annee()
    {
        var ete = Assert.Single(CalendrierSaisons.Fenetres(Fixe("ete", 6, 1, 8, 31), new DateOnly(2026, 7, 1), new DateOnly(2026, 7, 2)));
        Assert.Equal((new DateOnly(2026, 6, 1), new DateOnly(2026, 8, 31)), (ete.Debut, ete.Fin));
        var hiver = Assert.Single(CalendrierSaisons.Fenetres(Fixe("hiver", 12, 1, 2, 29), new DateOnly(2027, 1, 15), new DateOnly(2027, 1, 16)));
        Assert.Equal((new DateOnly(2026, 12, 1), new DateOnly(2027, 2, 28)), (hiver.Debut, hiver.Fin));   // le 29 février absent est ramené au 28
        var bissextile = Assert.Single(CalendrierSaisons.Fenetres(Fixe("hiver", 12, 1, 2, 29), new DateOnly(2028, 1, 15), new DateOnly(2028, 1, 16)));
        Assert.Equal(new DateOnly(2028, 2, 29), bissextile.Fin);
    }

    [Fact]
    public void Les_fenetres_sont_celles_qui_touchent_la_periode_demandee()
    {
        var ete = Fixe("ete", 6, 1, 8, 31);
        Assert.Empty(CalendrierSaisons.Fenetres(ete, new DateOnly(2026, 9, 1), new DateOnly(2026, 9, 30)));
        Assert.Single(CalendrierSaisons.Fenetres(ete, new DateOnly(2026, 8, 31), new DateOnly(2026, 9, 30)));
        Assert.Equal(3, CalendrierSaisons.Fenetres(ete, new DateOnly(2024, 1, 1), new DateOnly(2026, 12, 31)).Count);
    }

    // ---- Coefficient ---------------------------------------------------------------------------------------------------------

    [Fact]
    public void Le_coefficient_d_une_annee_est_le_rapport_des_ventes_journalieres_de_la_saison_et_de_l_annee()
    {
        // 100 boîtes en 30 jours de saison (3,33 par jour) contre 600 sur 365 jours (1,64 par jour)
        var c = RegleSaisonniere.CoefficientAnnee(100, 30, 600);
        Assert.NotNull(c);
        Assert.Equal(2.03m, Math.Round(c!.Value, 2));
    }

    [Fact]
    public void Sans_vente_sur_les_douze_mois_il_n_y_a_pas_de_coefficient()
    {
        Assert.Null(RegleSaisonniere.CoefficientAnnee(10, 30, 0));
        Assert.Null(RegleSaisonniere.CoefficientAnnee(10, 0, 100));
    }

    [Fact]
    public void Le_coefficient_retenu_est_la_moyenne_des_annees_d_historique()
    {
        var r = RegleSaisonniere.Retenir([2.0m, 1.5m], null, null, new ParametresSaisons());
        Assert.NotNull(r);
        Assert.Equal(1.75m, r!.Valeur);
        Assert.Equal(RegleSaisonniere.SourceHistorique, r.Source);
        Assert.Equal(2, r.Annees);
        Assert.False(r.Borne);
    }

    [Fact]
    public void Le_coefficient_est_borne_pour_ne_pas_suivre_une_vente_exceptionnelle()
    {
        var haut = RegleSaisonniere.Retenir([8.4m], null, null, new ParametresSaisons());
        Assert.Equal((3.00m, 8.4m, true), (haut!.Valeur, haut.Brut, haut.Borne));
        var bas = RegleSaisonniere.Retenir([0.1m], null, null, new ParametresSaisons());
        Assert.Equal((0.50m, 0.1m), (bas!.Valeur, bas.Brut));
        var regle = RegleSaisonniere.Retenir([8.4m], null, null, new ParametresSaisons(CoefficientMax: 5m));
        Assert.Equal(5m, regle!.Valeur);
    }

    [Fact]
    public void Seules_les_annees_les_plus_recentes_comptent_dans_la_limite_reglee()
    {
        // Du plus récent au plus ancien : 2025 ×2, 2024 ×1, 2023 ×1 ; deux années d'historique : la moyenne de 2025 et 2024
        var r = RegleSaisonniere.Retenir([2.0m, 1.0m, 1.0m], null, null, new ParametresSaisons(AnneesHistorique: 2));
        Assert.Equal(1.5m, r!.Valeur);
        Assert.Equal(2, r.Annees);
    }

    [Fact]
    public void Sans_historique_le_coefficient_de_la_famille_s_applique_et_il_est_borne_lui_aussi()
    {
        var r = RegleSaisonniere.Retenir([], 1.8m, "Dermo-cosmétique", new ParametresSaisons());
        Assert.Equal((1.8m, RegleSaisonniere.SourceFamille, "Dermo-cosmétique"), (r!.Valeur, r.Source, r.Famille));
        Assert.Equal(3.00m, RegleSaisonniere.Retenir([], 9m, "X", new ParametresSaisons())!.Valeur);
    }

    [Fact]
    public void Sans_historique_ni_coefficient_de_famille_aucun_coefficient_n_est_invente()
    {
        Assert.Null(RegleSaisonniere.Retenir([], null, null, new ParametresSaisons()));
        Assert.Null(RegleSaisonniere.Retenir([], 0m, "X", new ParametresSaisons()));
    }

    [Fact]
    public void L_historique_exige_des_ventes_avant_la_periode_de_reference_et_assez_de_boites()
    {
        var ref0 = new DateOnly(2024, 4, 1);
        Assert.True(RegleSaisonniere.HistoriqueSuffisant(new DateOnly(2020, 1, 1), new DateOnly(2021, 1, 1), ref0, 50, 6));
        Assert.False(RegleSaisonniere.HistoriqueSuffisant(null, new DateOnly(2021, 1, 1), ref0, 50, 6));                       // aucune vente dans l'officine
        Assert.False(RegleSaisonniere.HistoriqueSuffisant(new DateOnly(2025, 1, 1), new DateOnly(2021, 1, 1), ref0, 50, 6));   // reprise récente : ventes absentes avant
        Assert.False(RegleSaisonniere.HistoriqueSuffisant(new DateOnly(2020, 1, 1), new DateOnly(2024, 6, 1), ref0, 50, 6));   // produit vendu depuis moins d'un an
        Assert.False(RegleSaisonniere.HistoriqueSuffisant(new DateOnly(2020, 1, 1), new DateOnly(2021, 1, 1), ref0, 5, 6));    // trop peu de boîtes
    }

    // ---- Avance, besoin, quantité --------------------------------------------------------------------------------------------

    [Fact]
    public void L_horizon_de_depart_est_de_30_jours_et_se_regle_de_7_a_90()
    {
        Assert.Equal(30, new ParametresSaisons().HorizonJours);
        Assert.Equal(90, RegleSaisonniere.Besoin(1m, 3m, new ParametresSaisons(HorizonJours: 90).HorizonJours) / 3);
        RegleSaisonniere.Verifier(new ParametresSaisons(HorizonJours: 7));
        RegleSaisonniere.Verifier(new ParametresSaisons(HorizonJours: 90));
        Assert.Equal("horizonJours", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(new ParametresSaisons(HorizonJours: 6))).Champ);
        Assert.Equal("horizonJours", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(new ParametresSaisons(HorizonJours: 91))).Champ);
    }

    [Fact]
    public void La_consommation_est_la_moyenne_sur_365_jours()
    {
        Assert.Equal(2m, RegleSaisonniere.ConsommationJour(730m, 365));
        Assert.Equal(0m, RegleSaisonniere.ConsommationJour(0m, 365));
        // Au-delà d'un an d'observation, la période reste de 365 jours
        Assert.Equal(2m, RegleSaisonniere.ConsommationJour(730m, 900));
    }

    [Fact]
    public void Un_produit_vendu_depuis_moins_d_un_an_prend_sa_periode_disponible_a_partir_de_60_jours()
    {
        Assert.Equal(60, RegleSaisonniere.JoursObservationMin);
        Assert.Equal(3m, RegleSaisonniere.ConsommationJour(180m, 60));       // 60 jours : le minimum
        Assert.Equal(1.5m, RegleSaisonniere.ConsommationJour(150m, 100));    // période disponible : 100 jours
        Assert.Null(RegleSaisonniere.ConsommationJour(180m, 59));            // un jour de moins : trop récent
        Assert.Null(RegleSaisonniere.ConsommationJour(500m, 0));
    }

    // ---- Rupture chez tous les grossistes en même temps ----------------------------------------------------------------------

    private static readonly DateTime Maintenant = new(2026, 1, 5, 9, 0, 0, DateTimeKind.Utc);
    private static DateTime Il_y_a(int jours) => Maintenant.AddDays(-jours);

    [Fact]
    public void Un_produit_d_un_seul_grossiste_garde_la_regle_de_sa_plus_longue_rupture()
    {
        RuptureChezGrossiste[] ruptures = [new(1, Il_y_a(40), Il_y_a(20)), new(1, Il_y_a(10), Il_y_a(8))];
        Assert.Equal(20, RegleSaisonniere.RuptureCommuneJours([1], ruptures, Maintenant, 365));
        Assert.Equal(20, RegleSaisonniere.RuptureCommuneJours([], ruptures, Maintenant, 365));   // grossiste connu par son historique de ruptures
        Assert.Equal(0, RegleSaisonniere.RuptureCommuneJours([1], [], Maintenant, 365));
    }

    [Fact]
    public void Un_grossiste_qui_a_le_produit_en_stock_supprime_l_urgence()
    {
        // Deux grossistes connus, rupture chez le seul grossiste 1 : aucun allongement
        Assert.Equal(0, RegleSaisonniere.RuptureCommuneJours([1, 2], [new(1, Il_y_a(40), Il_y_a(5))], Maintenant, 365));
        // Troisième grossiste jamais en rupture : aucun allongement non plus
        Assert.Equal(0, RegleSaisonniere.RuptureCommuneJours([1, 2, 3], [new(1, Il_y_a(40), null), new(2, Il_y_a(40), null)], Maintenant, 365));
    }

    [Fact]
    public void Plusieurs_grossistes_seule_la_rupture_commune_compte()
    {
        // Grossiste 1 en rupture du J-40 au J-5, grossiste 2 du J-30 au J-10 : commune du J-30 au J-10 = 20 jours
        RuptureChezGrossiste[] ruptures = [new(1, Il_y_a(40), Il_y_a(5)), new(2, Il_y_a(30), Il_y_a(10))];
        Assert.Equal(20, RegleSaisonniere.RuptureCommuneJours([1, 2], ruptures, Maintenant, 365));
        // Des ruptures qui ne se chevauchent pas : jamais en rupture partout en même temps
        Assert.Equal(0, RegleSaisonniere.RuptureCommuneJours([1, 2], [new(1, Il_y_a(40), Il_y_a(30)), new(2, Il_y_a(20), Il_y_a(10))], Maintenant, 365));
    }

    [Fact]
    public void Plusieurs_ruptures_par_grossiste_on_retient_la_plus_longue_periode_commune()
    {
        RuptureChezGrossiste[] ruptures =
        [
            new(1, Il_y_a(100), Il_y_a(50)), new(1, Il_y_a(20), null),      // grossiste 1 : une longue rupture, puis une rupture en cours
            new(2, Il_y_a(90), Il_y_a(70)), new(2, Il_y_a(15), null)        // grossiste 2 : 20 jours en commun avec la première, 15 jours avec la seconde
        ];
        Assert.Equal(20, RegleSaisonniere.RuptureCommuneJours([1, 2], ruptures, Maintenant, 365));
    }

    [Fact]
    public void Une_rupture_en_cours_chez_tous_compte_jusqu_a_aujourd_hui()
    {
        Assert.Equal(12, RegleSaisonniere.RuptureCommuneJours([1, 2], [new(1, Il_y_a(20), null), new(2, Il_y_a(12), null)], Maintenant, 365));
    }

    [Fact]
    public void Les_ruptures_terminees_avant_la_fenetre_reglee_sont_ignorees()
    {
        Assert.Equal(0, RegleSaisonniere.RuptureCommuneJours([1], [new(1, Il_y_a(40), Il_y_a(20))], Maintenant, 10));
        Assert.Equal(0, RegleSaisonniere.RuptureCommuneJours([1, 2], [new(1, Il_y_a(40), Il_y_a(20)), new(2, Il_y_a(40), Il_y_a(20))], Maintenant, 10));
    }

    [Fact]
    public void L_avance_par_defaut_est_d_un_mois()
    {
        var p = new ParametresSaisons();
        Assert.Equal(30, p.AvanceDefautJours);
        Assert.Equal(30, RegleSaisonniere.Avance(p.AvanceDefautJours, 0, 2, 2, p));
    }

    [Fact]
    public void L_avance_s_allonge_de_la_rupture_chez_le_grossiste_et_du_delai_long()
    {
        var p = new ParametresSaisons();
        Assert.Equal(30 + 20, RegleSaisonniere.Avance(30, 20, 2, 2, p));                // rupture de 20 jours
        Assert.Equal(30 + 3, RegleSaisonniere.Avance(30, 0, 5, 2, p));                  // délai du grossiste de 5 jours pour 2 jours standard
        Assert.Equal(30 + 20 + 3, RegleSaisonniere.Avance(30, 20, 5, 2, p));            // les deux ensemble
        Assert.Equal(30, RegleSaisonniere.Avance(30, 0, 1, 2, p));                      // un délai plus court que le standard n'avance pas moins
    }

    [Fact]
    public void L_allongement_du_a_la_rupture_est_plafonne_et_l_avance_totale_aussi()
    {
        var p = new ParametresSaisons(RupturePlafondJours: 30);
        Assert.Equal(30 + 30, RegleSaisonniere.Avance(30, 90, 2, 2, p));
        Assert.Equal(RegleSaisonniere.AvanceMaxJours, RegleSaisonniere.Avance(100, 30, 2, 2, p));
        Assert.Equal(30, RegleSaisonniere.Avance(30, 90, 2, 2, new ParametresSaisons(RupturePlafondJours: 0)));
    }

    [Fact]
    public void Le_besoin_est_la_consommation_fois_le_coefficient_sur_l_horizon_arrondi_au_dessus()
    {
        // 0,9 boîte par jour × 1,8 × 9 jours = 14,58 : 15 boîtes
        Assert.Equal(15, RegleSaisonniere.Besoin(0.9m, 1.8m, 9));
        Assert.Equal(0, RegleSaisonniere.Besoin(0m, 2m, 9));
    }

    [Fact]
    public void La_quantite_est_le_besoin_moins_le_stock_et_les_commandes_en_cours_jamais_negative()
    {
        Assert.Equal(11, RegleSaisonniere.Quantite(15, 4, 0));
        Assert.Equal(7, RegleSaisonniere.Quantite(15, 4, 4));
        Assert.Equal(0, RegleSaisonniere.Quantite(15, 20, 0));
        Assert.Equal(0, RegleSaisonniere.Quantite(15, 10, 10));
    }

    [Fact]
    public void Le_debut_de_preparation_est_le_debut_de_la_saison_moins_l_avance()
    {
        Assert.Equal(new DateOnly(2026, 1, 19), RegleSaisonniere.DebutPreparation(new DateOnly(2026, 2, 18), 30));
    }

    // ---- Textes --------------------------------------------------------------------------------------------------------------

    [Theory]
    [InlineData(28, "dans 4 semaines")]
    [InlineData(10, "dans 10 jours")]
    [InlineData(1, "demain")]
    [InlineData(0, "en cours")]
    [InlineData(-5, "en cours")]
    public void Le_delai_avant_la_saison_se_dit_en_semaines_ou_en_jours(int jours, string attendu)
    {
        var aujourdhui = new DateOnly(2026, 1, 20);
        var debut = aujourdhui.AddDays(jours);
        Assert.Equal(attendu, RegleSaisonniere.Delai(aujourdhui, debut, debut.AddDays(29)));
    }

    [Fact]
    public void L_alerte_dit_la_saison_le_delai_et_le_nombre_de_produits_a_renforcer()
    {
        Assert.Equal("Ramadan dans 4 semaines : 12 produits à renforcer", RegleSaisonniere.Alerte("Ramadan", "dans 4 semaines", 12));
        Assert.Equal("Été en cours : 1 produit à renforcer", RegleSaisonniere.Alerte("Été", "en cours", 1));
    }

    // ---- Contrôles -----------------------------------------------------------------------------------------------------------

    [Fact]
    public void Les_reglages_hors_limites_sont_refuses_avec_le_champ_en_cause()
    {
        Assert.Equal("coefficientMin", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(new ParametresSaisons(CoefficientMin: 1.5m))).Champ);
        Assert.Equal("coefficientMax", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(new ParametresSaisons(CoefficientMax: 0.9m))).Champ);
        Assert.Equal("avanceDefautJours", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(new ParametresSaisons(AvanceDefautJours: 200))).Champ);
        Assert.Equal("anneesHistorique", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(new ParametresSaisons(AnneesHistorique: 0))).Champ);
        Assert.Equal("ventesMinReference", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(new ParametresSaisons(VentesMinReference: 0))).Champ);
        Assert.Equal("horizonJours", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(new ParametresSaisons(HorizonJours: 5))).Champ);
        RegleSaisonniere.Verifier(new ParametresSaisons());
    }

    [Fact]
    public void Une_saison_mal_reglee_est_refusee()
    {
        Assert.Equal("mois", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(Fixe("x", 13, 1, 2, 1))).Champ);
        Assert.Equal("jour", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(Fixe("x", 1, 32, 2, 1))).Champ);
        Assert.Equal("duree", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(Ramadan(duree: 0))).Champ);
        Assert.Equal("decalage", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(Ramadan(decalage: 500))).Champ);
        Assert.Equal("avance", Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(Fixe("x", 1, 1, 2, 1) with { AvanceJours = 500 })).Champ);
        Assert.Throws<RegleMetierException>(() => RegleSaisonniere.Verifier(Ramadan() with { Evenement = "noel" }));
        RegleSaisonniere.Verifier(Ramadan());
        RegleSaisonniere.Verifier(Fixe("ete", 6, 1, 8, 31));
    }
}
