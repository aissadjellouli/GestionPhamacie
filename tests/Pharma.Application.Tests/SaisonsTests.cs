using Pharma.Application.Achats;
using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Domain.Achats;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>Réglages et données du calcul saisonnier en mémoire (script 191).</summary>
internal sealed class SaisonsEnMemoire : ISaisons
{
    public ParametresSaisons Parametres { get; set; } = new();
    public ReglagesStockSaison Stock { get; set; } = new(2, 7);
    public List<DefinitionSaison> Saisons { get; } =
    [
        new("ramadan", "Ramadan", null, true, DefinitionSaison.Mobile, null, null, null, null, CalendrierSaisons.Ramadan, 0, 30, null, 10),
        new("ete", "Été", null, false, DefinitionSaison.Fixe, 6, 1, 8, 31, null, null, null, null, 20)
    ];
    public List<CorrectionSaison> Corrections { get; } = [];
    public List<CoefficientFamille> Coefficients { get; } = [];
    public List<FamilleProduit> Familles { get; } = [new(FamilleProduit.Categorie, "dermo_cosmetique", "Dermo-cosmétique", 40), new(FamilleProduit.Categorie, "medicament", "Médicament", 900)];
    public List<ProduitPlanifie> Produits { get; } = [];
    public DateOnly? PremiereOfficine { get; set; } = new DateOnly(2019, 1, 1);
    /// <summary>Ventes d'un produit pour une fenêtre passée (null : le produit n'a pas de ligne : aucune vente sur la période de référence).</summary>
    public Func<long, FenetreHistorique, VentesFenetre?> Ventes { get; set; } = (_, _) => null;
    public int AppelsHistorique { get; private set; }
    public List<DernierAchatProduit> Derniers { get; } = [];
    public ParametresSaisons? ParametresEnregistres { get; private set; }
    public DefinitionSaison? SaisonEnregistree { get; private set; }
    public CorrectionSaison? CorrectionEnregistree { get; private set; }
    public IReadOnlyList<CoefficientFamille>? CoefficientsRemplaces { get; private set; }

    public Task<ParametresSaisons> ParametresAsync(CancellationToken ct = default) => Task.FromResult(Parametres);
    public Task<ReglagesStockSaison> ReglagesStockAsync(CancellationToken ct = default) => Task.FromResult(Stock);
    public Task<IReadOnlyList<DefinitionSaison>> SaisonsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<DefinitionSaison>>(Saisons.ToList());
    public Task<IReadOnlyList<CorrectionSaison>> CorrectionsAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CorrectionSaison>>(Corrections.ToList());
    public Task<IReadOnlyList<CoefficientFamille>> CoefficientsFamilleAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<CoefficientFamille>>(Coefficients.ToList());
    public Task<IReadOnlyList<FamilleProduit>> FamillesAsync(CancellationToken ct = default) => Task.FromResult<IReadOnlyList<FamilleProduit>>(Familles.ToList());
    public Task<IReadOnlyList<ProduitPlanifie>> ProduitsAsync(ParametresSaisons parametres, CancellationToken ct = default) => Task.FromResult<IReadOnlyList<ProduitPlanifie>>(Produits.ToList());
    public Task<DateOnly?> PremiereVenteOfficineAsync(CancellationToken ct = default) => Task.FromResult(PremiereOfficine);
    public Task<IReadOnlyList<VentesFenetre>> HistoriqueAsync(IReadOnlyList<FenetreHistorique> fenetres, CancellationToken ct = default)
    {
        AppelsHistorique++;
        var lignes = (from f in fenetres from p in Produits select Ventes(p.ProduitId, f)).Where(v => v is not null).Select(v => v!).ToList();
        return Task.FromResult<IReadOnlyList<VentesFenetre>>(lignes);
    }
    public Task<IReadOnlyList<DernierAchatProduit>> DerniersAchatsAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<DernierAchatProduit>>(Derniers.Where(d => produitIds.Contains(d.ProduitId)).ToList());
    public Task EnregistrerParametresAsync(ParametresSaisons p, CancellationToken ct = default) { ParametresEnregistres = p; return Task.CompletedTask; }
    public Task EnregistrerSaisonAsync(DefinitionSaison s, CancellationToken ct = default) { SaisonEnregistree = s; return Task.CompletedTask; }
    public Task EnregistrerCorrectionAsync(CorrectionSaison c, long utilisateurId, CancellationToken ct = default) { CorrectionEnregistree = c; return Task.CompletedTask; }
    public Task SupprimerCorrectionAsync(string saisonCode, int anneeHegirienne, CancellationToken ct = default) { CorrectionEnregistree = null; return Task.CompletedTask; }
    public Task RemplacerCoefficientsAsync(string saisonCode, IReadOnlyList<CoefficientFamille> coefficients, CancellationToken ct = default) { CoefficientsRemplaces = coefficients; return Task.CompletedTask; }
}

public class SaisonsTests
{
    // Aujourd'hui : 2026-01-05. Ramadan 1447 commence le 2026-02-18 (calendrier Umm al-Qura), soit dans 44 jours : l'avance de 30 jours n'a pas commencé.
    private static readonly DateOnly Aujourdhui = new(2026, 1, 5);

    private static ProduitPlanifie Produit(long id, string nom = "Produit", string categorie = "medicament", decimal conso = 3m, int stock = 10, int enCours = 4,
        int? delai = null, int rupture = 0, int jours = 365, int grossistes = 1, params string[] classes) =>
        new(id, $"{nom} {id}", categorie, classes, conso * jours, jours, stock, enCours, delai, rupture, grossistes);

    /// <summary>Vente d'une année : 2 boîtes par jour sur les 12 mois de référence, et <paramref name="parJourEnSaison"/> par jour pendant la saison.</summary>
    private static VentesFenetre Annee(long produit, FenetreHistorique f, decimal parJourEnSaison, DateOnly? premiere = null, decimal reference = 730m) =>
        new(produit, f.Index, parJourEnSaison * (f.Fin.DayNumber - f.Debut.DayNumber + 1), reference, premiere ?? new DateOnly(2020, 1, 1));

    private static (SaisonsEnMemoire Donnees, CalculerPlanSaisonnier Calcul) Banc(DateOnly? jour = null)
    {
        var d = new SaisonsEnMemoire();
        return (d, new CalculerPlanSaisonnier(d, new HorlogeFixe(jour ?? Aujourdhui), new CacheHistoriqueSaisons()));
    }

    // ---- Coefficient d'après les ventes de l'officine ------------------------------------------------------------------------

    [Fact]
    public async Task Le_coefficient_vient_des_ventes_de_l_officine_et_la_quantite_du_besoin_moins_stock_et_commandes_en_cours()
    {
        var (d, calcul) = Banc();
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, parJourEnSaison: 4m);   // 4 par jour en saison contre 2 sur l'année : coefficient 2
        var plan = await calcul.ExecuterAsync();

        var x = Assert.Single(plan.Produits);
        Assert.Equal(2.0m, Math.Round(x.Coefficient, 1));
        Assert.Equal(RegleSaisonniere.SourceHistorique, x.SourceCoefficient);
        // 3 boîtes par jour en moyenne sur l'année × 2 × 30 jours d'horizon = 180 ; moins le stock 10 et les 4 en commande : 166
        Assert.Equal(30, x.HorizonJours);
        Assert.Equal(166, x.Quantite);
        Assert.Equal("Ramadan", x.Saison);
        Assert.Contains("Ramadan du 18/02/2026 au 19/03/2026", x.Explication);
        Assert.Contains("3 années", x.Explication);   // les trois dernières années moyennées
        Assert.Contains("Consommation moyenne 3 boîte par jour (1095 boîtes vendues sur 365 jours) × 2 sur 30 jours = 180 boîtes", x.Explication);
        Assert.Contains("= 166 à commander", x.Explication);
    }

    [Fact]
    public async Task Le_coefficient_est_borne_aux_reglages_et_l_explication_le_dit()
    {
        var (d, calcul) = Banc();
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, parJourEnSaison: 20m);   // coefficient brut 10
        var x = Assert.Single((await calcul.ExecuterAsync()).Produits);
        Assert.Equal(3.00m, x.Coefficient);
        Assert.Contains("ramené de 10 à la borne 3", x.Explication);
        Assert.Equal(270 - 10 - 4, x.Quantite);   // 3 × 3 × 30 = 270
    }

    [Fact]
    public async Task Une_annee_sans_historique_suffisant_n_est_pas_prise_en_compte_et_la_famille_prend_le_relais()
    {
        var (d, calcul) = Banc();
        d.Produits.Add(Produit(1, categorie: "dermo_cosmetique"));
        d.Coefficients.Add(new CoefficientFamille("ramadan", FamilleProduit.Categorie, "dermo_cosmetique", 1.5m));
        d.Ventes = (p, f) => Annee(p, f, parJourEnSaison: 4m, reference: 3m);   // 3 boîtes seulement sur 12 mois : sous le minimum de 6
        var x = Assert.Single((await calcul.ExecuterAsync()).Produits);
        Assert.Equal((1.5m, RegleSaisonniere.SourceFamille), (x.Coefficient, x.SourceCoefficient));
        Assert.Contains("famille « Dermo-cosmétique »", x.Explication);
    }

    [Fact]
    public async Task Apres_une_reprise_sans_ventes_anterieures_la_famille_est_utilisee()
    {
        var (d, calcul) = Banc();
        d.PremiereOfficine = new DateOnly(2025, 12, 1);   // l'officine ne vend dans le logiciel que depuis décembre
        d.Produits.Add(Produit(1, categorie: "dermo_cosmetique"));
        d.Coefficients.Add(new CoefficientFamille("ramadan", FamilleProduit.Categorie, "dermo_cosmetique", 2m));
        d.Ventes = (p, f) => Annee(p, f, parJourEnSaison: 4m);
        var x = Assert.Single((await calcul.ExecuterAsync()).Produits);
        Assert.Equal(RegleSaisonniere.SourceFamille, x.SourceCoefficient);
    }

    [Fact]
    public async Task Sans_historique_ni_coefficient_de_famille_aucune_suggestion_saisonniere_et_le_produit_est_compte()
    {
        var (d, calcul) = Banc();
        d.Produits.Add(Produit(1));
        var plan = await calcul.ExecuterAsync();
        Assert.Empty(plan.Produits);
        var saison = Assert.Single(plan.Saisons);
        Assert.Equal(1, saison.SansCoefficient);
        Assert.Equal(0, saison.ARenforcer);
        Assert.Null(saison.Alerte);
    }

    [Fact]
    public async Task Le_coefficient_de_la_classe_suivie_l_emporte_sur_celui_de_la_categorie()
    {
        var (d, calcul) = Banc();
        d.Familles.Add(new FamilleProduit(FamilleProduit.Classe, "antibiotiques", "Antibiotiques", 30));
        d.Produits.Add(Produit(1, classes: ["antibiotiques"]));
        d.Coefficients.Add(new CoefficientFamille("ramadan", FamilleProduit.Categorie, "medicament", 1.2m));
        d.Coefficients.Add(new CoefficientFamille("ramadan", FamilleProduit.Classe, "antibiotiques", 2.2m));
        var x = Assert.Single((await calcul.ExecuterAsync()).Produits);
        Assert.Equal(2.2m, x.Coefficient);
        Assert.Contains("Antibiotiques", x.Explication);
    }

    [Fact]
    public async Task Un_coefficient_d_au_plus_un_ne_demande_aucun_renfort()
    {
        var (d, calcul) = Banc();
        d.Produits.Add(Produit(1, stock: 0, enCours: 0));
        d.Ventes = (p, f) => Annee(p, f, parJourEnSaison: 1m);   // moins qu'en moyenne : coefficient 0,5
        var plan = await calcul.ExecuterAsync();
        Assert.Empty(plan.Produits);
        Assert.Equal(0, Assert.Single(plan.Saisons).SansCoefficient);
    }

    [Fact]
    public async Task Un_produit_deja_couvert_par_le_stock_et_les_commandes_n_est_pas_a_renforcer()
    {
        var (d, calcul) = Banc();
        d.Produits.Add(Produit(1, stock: 200, enCours: 10));
        d.Ventes = (p, f) => Annee(p, f, parJourEnSaison: 4m);
        Assert.Empty((await calcul.ExecuterAsync()).Produits);
    }

    // ---- Avance --------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task L_avance_d_un_mois_n_a_pas_commence_quand_la_saison_est_dans_44_jours()
    {
        var (d, calcul) = Banc();
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        var x = Assert.Single((await calcul.ExecuterAsync()).Produits);
        Assert.Equal(30, x.AvanceJours);
        Assert.Equal(new DateOnly(2026, 1, 19), x.DebutPreparation);
        Assert.False(x.PreparationCommencee);
    }

    [Fact]
    public async Task Un_produit_en_rupture_chez_ses_grossistes_ou_a_delai_long_se_prepare_plus_tot()
    {
        var (d, calcul) = Banc();
        d.Produits.Add(Produit(1));                              // avance de 30 jours
        d.Produits.Add(Produit(2, rupture: 20));                 // + 20 jours : 50
        d.Produits.Add(Produit(3, rupture: 20, delai: 5));       // + 20 + 3 jours (5 jours de délai pour 2 en standard) : 53
        d.Ventes = (p, f) => Annee(p, f, 4m);
        var produits = (await calcul.ExecuterAsync()).Produits.ToDictionary(x => x.ProduitId);
        Assert.Equal((30, false), (produits[1].AvanceJours, produits[1].PreparationCommencee));
        Assert.Equal((50, true), (produits[2].AvanceJours, produits[2].PreparationCommencee));
        Assert.Equal((53, true), (produits[3].AvanceJours, produits[3].PreparationCommencee));
        Assert.Contains("+20 j : rupture chez son grossiste", produits[2].Explication);
        Assert.Contains("+3 j : délai du grossiste long", produits[3].Explication);
        // L'horizon du besoin est réglé (30 jours) : ni le délai du grossiste ni la sécurité ne le changent
        Assert.Equal((30, 30, 30), (produits[1].HorizonJours, produits[2].HorizonJours, produits[3].HorizonJours));
    }

    [Fact]
    public async Task L_avance_propre_a_la_saison_remplace_l_avance_par_defaut()
    {
        var (d, calcul) = Banc();
        d.Saisons[0] = d.Saisons[0] with { AvanceJours = 60 };
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        var x = Assert.Single((await calcul.ExecuterAsync()).Produits);
        Assert.Equal((60, true), (x.AvanceJours, x.PreparationCommencee));
    }

    // ---- Horizon, consommation annuelle, rupture chez tous les grossistes (décisions du 2026-11-29) ------------------------------

    [Fact]
    public async Task L_horizon_regle_par_le_titulaire_remplace_les_30_jours()
    {
        var (d, calcul) = Banc();
        d.Parametres = new ParametresSaisons(HorizonJours: 14);
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        var x = Assert.Single((await calcul.ExecuterAsync()).Produits);
        Assert.Equal(14, x.HorizonJours);
        Assert.Equal(3 * 2 * 14 - 10 - 4, x.Quantite);   // 3 boîtes par jour × coefficient 2 × 14 jours, moins stock et commandes en cours
        Assert.Contains("sur 14 jours", x.Explication);
    }

    [Fact]
    public async Task Le_besoin_part_de_la_consommation_moyenne_de_l_annee_pas_des_derniers_mois()
    {
        var (d, calcul) = Banc();
        // 730 boîtes sur 365 jours : 2 par jour, quelle que soit la répartition dans l'année (la saison précédente ne compte pas deux fois)
        d.Produits.Add(new ProduitPlanifie(1, "Produit 1", "medicament", [], 730m, 365, 0, 0, null, 0));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        var x = Assert.Single((await calcul.ExecuterAsync()).Produits);
        Assert.Equal((2m, 2m), (x.ConsoJour, Math.Round(x.Coefficient, 0)));
        Assert.Equal(2 * 2 * 30, x.Quantite);
    }

    [Fact]
    public async Task Un_produit_vendu_depuis_moins_d_un_an_prend_sa_periode_disponible_a_partir_de_60_jours()
    {
        var (d, calcul) = Banc();
        d.Produits.Add(Produit(1, jours: 60));    // 60 jours de ventes : le minimum, consommation moyenne sur 60 jours
        d.Produits.Add(Produit(2, jours: 59));    // un jour de moins : trop récent
        d.Ventes = (p, f) => Annee(p, f, 4m);
        var plan = await calcul.ExecuterAsync();
        var x = Assert.Single(plan.Produits);
        Assert.Equal((1L, 3m, 166), (x.ProduitId, x.ConsoJour, x.Quantite));
        Assert.Contains("(180 boîtes vendues sur 60 jours, période disponible du produit)", x.Explication);
        var saison = Assert.Single(plan.Saisons);
        Assert.Equal((1, 0), (saison.TropRecents, saison.SansCoefficient));   // le produit trop récent n'est pas non plus compté « sans coefficient »
    }

    [Fact]
    public async Task Un_produit_trop_recent_n_a_aucune_suggestion_meme_avec_un_coefficient_de_famille()
    {
        var (d, calcul) = Banc();
        d.Produits.Add(Produit(1, categorie: "dermo_cosmetique", jours: 30));
        d.Coefficients.Add(new CoefficientFamille("ramadan", FamilleProduit.Categorie, "dermo_cosmetique", 2m));
        var plan = await calcul.ExecuterAsync();
        Assert.Empty(plan.Produits);
        Assert.Equal(1, Assert.Single(plan.Saisons).TropRecents);
    }

    [Fact]
    public async Task L_explication_dit_rupture_chez_tous_les_grossistes_quand_le_produit_en_a_plusieurs()
    {
        var (d, calcul) = Banc();
        d.Produits.Add(Produit(1, rupture: 12, grossistes: 3));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        var x = Assert.Single((await calcul.ExecuterAsync()).Produits);
        Assert.Equal(42, x.AvanceJours);
        Assert.Contains("+12 j : rupture chez tous ses grossistes en même temps", x.Explication);
    }

    // ---- Saisons -------------------------------------------------------------------------------------------------------------

    [Fact]
    public async Task Une_saison_desactivee_ne_produit_rien()
    {
        var (d, calcul) = Banc();
        d.Saisons[0] = d.Saisons[0] with { Actif = false };
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        Assert.Same(PlanSaisonnier.Vide, await calcul.ExecuterAsync());
    }

    [Fact]
    public async Task Une_saison_plus_lointaine_que_l_avance_maximale_n_est_pas_calculee()
    {
        var (d, calcul) = Banc(new DateOnly(2025, 10, 1));   // Ramadan 2026 dans 140 jours
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        Assert.Empty((await calcul.ExecuterAsync()).Saisons);
    }

    [Fact]
    public async Task Le_jour_annonce_par_le_titulaire_decale_la_saison()
    {
        var (d, calcul) = Banc();
        d.Corrections.Add(new CorrectionSaison("ramadan", 1447, new DateOnly(2026, 2, 19)));
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        var plan = await calcul.ExecuterAsync();
        var saison = Assert.Single(plan.Saisons);
        Assert.Equal((new DateOnly(2026, 2, 19), true), (saison.Debut, saison.Corrigee));
        Assert.Equal(new DateOnly(2026, 1, 20), Assert.Single(plan.Produits).DebutPreparation);
    }

    [Fact]
    public async Task L_historique_est_garde_en_memoire_pour_le_jour_et_recalcule_quand_les_dates_changent()
    {
        var d = new SaisonsEnMemoire();
        var cache = new CacheHistoriqueSaisons();
        var calcul = new CalculerPlanSaisonnier(d, new HorlogeFixe(Aujourdhui), cache);
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        await calcul.ExecuterAsync();
        await calcul.ExecuterAsync();
        Assert.Equal(1, d.AppelsHistorique);   // les ventes de plusieurs années ne sont lues qu'une fois
        d.Corrections.Add(new CorrectionSaison("ramadan", 1446, new DateOnly(2025, 3, 2)));   // une année passée corrigée : autres fenêtres
        await calcul.ExecuterAsync();
        Assert.Equal(2, d.AppelsHistorique);
    }

    // ---- Liste « À commander » -----------------------------------------------------------------------------------------------

    private static (SuggestionsSaisonnieres Liste, AchatsEnMemoire Achats, SaisonsEnMemoire Donnees) BancListe(DateOnly? jour = null)
    {
        var (d, calcul) = Banc(jour);
        var achats = new AchatsEnMemoire();
        return (new SuggestionsSaisonnieres(achats, d, calcul), achats, d);
    }

    [Fact]
    public async Task La_saison_releve_la_quantite_d_un_produit_deja_a_commander_et_ajoute_les_autres()
    {
        var (liste, achats, d) = BancListe(new DateOnly(2026, 1, 25));   // dans 24 jours : l'avance de 30 jours a commencé
        d.Produits.Add(Produit(1));
        d.Produits.Add(Produit(2, stock: 0, enCours: 0));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        d.Derniers.Add(new DernierAchatProduit(2, 120m, 7, "Grossiste 7"));
        achats.Suggestions.Add(new SuggestionCommande(1, "Produit 1", "rupture", 0, 5, 100m, 7, "Grossiste 7"));

        var l = (await liste.ListerAsync()).ToDictionary(s => s.ProduitId);
        Assert.Equal(2, l.Count);
        Assert.Equal((166, 5, "Ramadan", "rupture"), (l[1].QteSuggeree, l[1].QteHabituelle, l[1].Saison, l[1].Statut));
        Assert.Contains("Ramadan", l[1].Explication);
        var ajoute = l[2];
        Assert.Equal((SuggestionsSaisonnieres.EtatSaison, 180, "Ramadan"), (ajoute.Statut, ajoute.QteSuggeree, ajoute.Saison));
        Assert.Equal((120m, 7L, "Grossiste 7"), (ajoute.DernierPrixHt, ajoute.DernierFournisseurId, ajoute.DernierFournisseur));
    }

    [Fact]
    public async Task La_saison_ne_baisse_jamais_la_quantite_habituelle()
    {
        var (liste, achats, d) = BancListe(new DateOnly(2026, 1, 25));
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        achats.Suggestions.Add(new SuggestionCommande(1, "Produit 1", "critique", 2, 200, null, null, null));
        var s = Assert.Single(await liste.ListerAsync());
        Assert.Equal((200, null, "Ramadan"), (s.QteSuggeree, s.QteHabituelle, s.Saison));
        Assert.Contains("plus grande", s.Explication);
    }

    [Fact]
    public async Task Avant_le_debut_de_la_preparation_la_liste_habituelle_est_inchangee()
    {
        var (liste, achats, d) = BancListe();   // 5 janvier : la préparation commence le 19
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        achats.Suggestions.Add(new SuggestionCommande(9, "Autre", "rupture", 0, 5, null, null, null));
        var s = Assert.Single(await liste.ListerAsync());
        Assert.Equal((9L, null), (s.ProduitId, s.Saison));
    }

    [Fact]
    public async Task La_page_filtre_l_etat_saison_et_donne_les_saisons_qui_approchent()
    {
        var (liste, achats, d) = BancListe(new DateOnly(2026, 1, 25));
        d.Produits.Add(Produit(1));
        d.Produits.Add(Produit(3));   // sans historique : compté « sans coefficient »
        d.Ventes = (p, f) => p == 1 ? Annee(p, f, 4m) : null;
        achats.Suggestions.Add(new SuggestionCommande(9, "Autre", "rupture", 0, 5, null, null, null));
        var lister = new ListerSuggestionsCommande(achats, liste);

        var toutes = await lister.PageAsync(null, null, null, new DemandePage(1, 10));
        Assert.Equal(2, toutes.Page.Total);
        var saison = await lister.PageAsync(null, "saison", null, new DemandePage(1, 10));
        Assert.Equal(1L, Assert.Single(saison.Page.Lignes).ProduitId);
        var info = Assert.Single(saison.Saisons!);
        Assert.Equal((1, 1), (info.ARenforcer, info.SansCoefficient));
        Assert.Equal("Ramadan dans 3 semaines : 1 produit à renforcer", info.Alerte);
        Assert.Single((await lister.PageAsync(null, "rupture", null, new DemandePage(1, 10))).Page.Lignes);
    }

    [Fact]
    public async Task Sans_le_service_saisonnier_la_liste_habituelle_est_servie_telle_quelle()
    {
        var achats = new AchatsEnMemoire();
        achats.Suggestions.Add(new SuggestionCommande(9, "Autre", "rupture", 0, 5, null, null, null));
        var s = Assert.Single(await new ListerSuggestionsCommande(achats).ExecuterAsync());
        Assert.Null(s.Saison);
    }

    // ---- Réglages ------------------------------------------------------------------------------------------------------------

    private static (EnregistrerParametresSaisons, SaisonsEnMemoire, JournalEspion) BancReglage(params string[] droits)
    {
        var d = new SaisonsEnMemoire();
        var journal = new JournalEspion();
        return (new EnregistrerParametresSaisons(d, new DroitsFactices(droits), journal), d, journal);
    }

    [Fact]
    public async Task Regler_les_saisons_exige_le_droit_admin_parametres()
    {
        var (enregistrer, d, _) = BancReglage(Permissions.AchatsCommander);
        await Assert.ThrowsAsync<DroitRefuseException>(() => enregistrer.ExecuterAsync(new ParametresSaisons(), 1));
        Assert.Null(d.ParametresEnregistres);
    }

    [Fact]
    public async Task Les_reglages_valides_sont_enregistres_et_inscrits_au_journal()
    {
        var (enregistrer, d, journal) = BancReglage(Permissions.AdminParametres);
        await enregistrer.ExecuterAsync(new ParametresSaisons(CoefficientMax: 4m, AvanceDefautJours: 45, HorizonJours: 60), 1);
        Assert.Equal((4m, 60), (d.ParametresEnregistres!.CoefficientMax, d.ParametresEnregistres.HorizonJours));
        Assert.Contains("saison_parametres", journal.Actions);
    }

    [Fact]
    public async Task Des_reglages_incoherents_sont_refuses_sans_rien_enregistrer()
    {
        var (enregistrer, d, _) = BancReglage(Permissions.AdminParametres);
        await Assert.ThrowsAsync<RegleMetierException>(() => enregistrer.ExecuterAsync(new ParametresSaisons(CoefficientMin: 2m), 1));
        await Assert.ThrowsAsync<RegleMetierException>(() => enregistrer.ExecuterAsync(new ParametresSaisons(HorizonJours: 6), 1));
        await Assert.ThrowsAsync<RegleMetierException>(() => enregistrer.ExecuterAsync(new ParametresSaisons(HorizonJours: 91), 1));
        Assert.Null(d.ParametresEnregistres);
    }

    [Fact]
    public async Task Une_saison_se_regle_sans_changer_son_nom_de_code_ni_sa_description()
    {
        var d = new SaisonsEnMemoire();
        var enregistrer = new EnregistrerSaison(d, new DroitsFactices(Permissions.AdminParametres), new JournalEspion());
        await enregistrer.ExecuterAsync(d.Saisons[1] with { Actif = true, Description = "ignorée", AvanceJours = 20 }, 1);
        Assert.Equal((true, 20, null), (d.SaisonEnregistree!.Actif, d.SaisonEnregistree.AvanceJours, d.SaisonEnregistree.Description));
        await Assert.ThrowsAsync<RegleMetierException>(() => enregistrer.ExecuterAsync(d.Saisons[1] with { Code = "inconnue" }, 1));
        await Assert.ThrowsAsync<RegleMetierException>(() => enregistrer.ExecuterAsync(d.Saisons[1] with { DebutMois = 14 }, 1));
    }

    [Fact]
    public async Task La_date_annoncee_se_corrige_dans_quelques_jours_et_seulement_pour_une_saison_mobile()
    {
        var d = new SaisonsEnMemoire();
        var corriger = new CorrigerEvenementSaison(d, new DroitsFactices(Permissions.AdminParametres), new JournalEspion());
        await corriger.CorrigerAsync("ramadan", 1447, new DateOnly(2026, 2, 19), 1);
        Assert.Equal(new CorrectionSaison("ramadan", 1447, new DateOnly(2026, 2, 19)), d.CorrectionEnregistree);
        // Trop loin du jour calculé (18/02/2026) : faute de frappe probable
        await Assert.ThrowsAsync<RegleMetierException>(() => corriger.CorrigerAsync("ramadan", 1447, new DateOnly(2026, 3, 18), 1));
        // Saison à dates fixes : elles se règlent directement
        await Assert.ThrowsAsync<RegleMetierException>(() => corriger.CorrigerAsync("ete", 1447, new DateOnly(2026, 6, 1), 1));
        await Assert.ThrowsAsync<RegleMetierException>(() => corriger.CorrigerAsync("ramadan", 1700, new DateOnly(2026, 6, 1), 1));
        await corriger.RetirerAsync("ramadan", 1447, 1);
        Assert.Null(d.CorrectionEnregistree);
    }

    [Fact]
    public async Task Corriger_une_date_exige_le_droit_admin_parametres()
    {
        var corriger = new CorrigerEvenementSaison(new SaisonsEnMemoire(), new DroitsFactices(Permissions.AchatsCommander), new JournalEspion());
        await Assert.ThrowsAsync<DroitRefuseException>(() => corriger.CorrigerAsync("ramadan", 1447, new DateOnly(2026, 2, 19), 1));
        await Assert.ThrowsAsync<DroitRefuseException>(() => corriger.RetirerAsync("ramadan", 1447, 1));
    }

    [Fact]
    public async Task Les_coefficients_de_famille_sont_controles_puis_remplaces()
    {
        var d = new SaisonsEnMemoire();
        var service = new CoefficientsFamilleSaison(d, new DroitsFactices(Permissions.AdminParametres), new JournalEspion());
        await service.EnregistrerAsync("ramadan", [new("x", FamilleProduit.Categorie, "dermo_cosmetique", 1.8m)], 1);
        Assert.Equal("ramadan", Assert.Single(d.CoefficientsRemplaces!).SaisonCode);   // le code de la saison est celui de la route
        await Assert.ThrowsAsync<RegleMetierException>(() => service.EnregistrerAsync("ramadan", [new("ramadan", FamilleProduit.Categorie, "inconnue", 1.8m)], 1));
        await Assert.ThrowsAsync<RegleMetierException>(() => service.EnregistrerAsync("ramadan", [new("ramadan", FamilleProduit.Categorie, "medicament", 0m)], 1));
        await Assert.ThrowsAsync<RegleMetierException>(() => service.EnregistrerAsync("ramadan", [new("ramadan", FamilleProduit.Categorie, "medicament", 21m)], 1));
        await Assert.ThrowsAsync<RegleMetierException>(() => service.EnregistrerAsync("ramadan",
            [new("ramadan", FamilleProduit.Categorie, "medicament", 1.5m), new("ramadan", FamilleProduit.Categorie, "medicament", 1.6m)], 1));
        await Assert.ThrowsAsync<RegleMetierException>(() => service.EnregistrerAsync("noel", [], 1));
        var sansDroit = new CoefficientsFamilleSaison(d, new DroitsFactices(Permissions.StockConsulter), new JournalEspion());
        await Assert.ThrowsAsync<DroitRefuseException>(() => sansDroit.EnregistrerAsync("ramadan", [], 1));
    }

    [Fact]
    public async Task Les_familles_listent_le_coefficient_regle_et_les_autres_sans_valeur()
    {
        var d = new SaisonsEnMemoire();
        d.Coefficients.Add(new CoefficientFamille("ramadan", FamilleProduit.Categorie, "dermo_cosmetique", 1.8m));
        d.Coefficients.Add(new CoefficientFamille("ete", FamilleProduit.Categorie, "medicament", 2m));
        var liste = await new CoefficientsFamilleSaison(d, new DroitsFactices(), new JournalEspion()).LireAsync("ramadan");
        Assert.Equal(1.8m, liste.Single(f => f.Code == "dermo_cosmetique").Coefficient);
        Assert.Null(liste.Single(f => f.Code == "medicament").Coefficient);   // le coefficient de l'été n'est pas celui de Ramadan
    }

    [Fact]
    public async Task L_ecran_de_reglage_donne_les_deux_prochaines_occurrences_des_saisons_mobiles()
    {
        var d = new SaisonsEnMemoire();
        d.Corrections.Add(new CorrectionSaison("ramadan", 1447, new DateOnly(2026, 2, 19)));
        var vue = await new ConsulterReglagesSaisons(d, new HorlogeFixe(Aujourdhui)).ExecuterAsync();
        var ramadan = vue.Saisons.Single(s => s.Saison.Code == "ramadan");
        Assert.Equal(2, ramadan.Prochaines.Count);
        Assert.Equal((1447, new DateOnly(2026, 2, 19), true), (ramadan.Prochaines[0].Occurrence, ramadan.Prochaines[0].Debut, ramadan.Prochaines[0].Corrigee));
        Assert.Equal(new DateOnly(2026, 2, 18), ramadan.Prochaines[0].EvenementCalcule);
        Assert.False(ramadan.Prochaines[1].Corrigee);
    }

    // ---- Alerte avant saison -------------------------------------------------------------------------------------------------

    private sealed class RappelsEnMemoire : ISaisonsRappelDepot
    {
        public HashSet<string> Faits { get; } = [];
        public Task<bool> RappelFaitAsync(string cle, CancellationToken ct = default) => Task.FromResult(Faits.Contains(cle));
        public Task<bool> NoterRappelAsync(string cle, CancellationToken ct = default) => Task.FromResult(Faits.Add(cle));
    }

    private sealed class AlertesEnMemoire : IAlertesTitulaire
    {
        public int Reponse { get; set; } = 1;
        public List<(string Objet, string Detail)> Saisons { get; } = [];
        public Task<int> SaisonAsync(string objet, string detail, CancellationToken ct = default) { Saisons.Add((objet, detail)); return Task.FromResult(Reponse); }
        public Task EcartCaisseAsync(string employe, string poste, decimal ecart, decimal seuilCaisse, CancellationToken ct = default, bool releve = false) => Task.CompletedTask;
        public Task LotBloqueAsync(string produit, string numeroLot, int boitesEnStock, int boitesVendues, CancellationToken ct = default) => Task.CompletedTask;
        public Task SauvegardeEnEchecAsync(bool disqueAbsent, string detail, CancellationToken ct = default) => Task.CompletedTask;
        public Task EcartsInventaireAsync(string rayon, int lignes, int boites, decimal valeur, CancellationToken ct = default) => Task.CompletedTask;
        public Task AnnulationsAsync(string poste, int annulations, int seuil, CancellationToken ct = default) => Task.CompletedTask;
        public Task LotDelaisseAsync(string message, bool urgent, CancellationToken ct = default) => Task.CompletedTask;
        public Task SurveillanceAsync(string message, bool urgent, CancellationToken ct = default) => Task.CompletedTask;
    }

    [Fact]
    public async Task L_alerte_avant_saison_part_une_seule_fois_par_saison_et_par_occurrence()
    {
        var (d, calcul) = Banc(new DateOnly(2026, 1, 25));
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        var alertes = new AlertesEnMemoire();
        var rappels = new RappelsSaisons(alertes, new RappelsEnMemoire(), calcul);
        Assert.Equal(1, await rappels.ExecuterAsync());
        Assert.Equal(0, await rappels.ExecuterAsync());
        var (objet, detail) = Assert.Single(alertes.Saisons);
        Assert.Equal("Ramadan dans 3 semaines : 1 produit à renforcer", objet);
        Assert.Contains("Produit 1", detail);
        Assert.Contains("Achats › Commandes › À commander", detail);
    }

    [Fact]
    public async Task Sans_destinataire_l_alerte_n_est_pas_notee_et_sera_retentee()
    {
        var (d, calcul) = Banc(new DateOnly(2026, 1, 25));
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        var alertes = new AlertesEnMemoire { Reponse = 0 };
        var depot = new RappelsEnMemoire();
        var rappels = new RappelsSaisons(alertes, depot, calcul);
        Assert.Equal(0, await rappels.ExecuterAsync());
        Assert.Empty(depot.Faits);
        alertes.Reponse = 1;
        Assert.Equal(1, await rappels.ExecuterAsync());
        Assert.Single(depot.Faits);
    }

    [Fact]
    public async Task Aucune_alerte_quand_rien_n_est_a_renforcer_maintenant()
    {
        var (d, calcul) = Banc();   // préparation pas encore commencée
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        var alertes = new AlertesEnMemoire();
        Assert.Equal(0, await new RappelsSaisons(alertes, new RappelsEnMemoire(), calcul).ExecuterAsync());
        Assert.Empty(alertes.Saisons);
        Assert.Empty(await new LireAlertesSaisons(calcul).ExecuterAsync());
    }

    [Fact]
    public async Task L_alerte_du_poste_liste_les_saisons_avec_des_produits_a_renforcer_la_plus_proche_d_abord()
    {
        var (d, calcul) = Banc(new DateOnly(2026, 5, 20));   // l'été commence le 1er juin ; Ramadan est passé
        d.Saisons[1] = d.Saisons[1] with { Actif = true };
        d.Produits.Add(Produit(1));
        d.Ventes = (p, f) => Annee(p, f, 4m);
        var alertes = await new LireAlertesSaisons(calcul).ExecuterAsync();
        Assert.Equal("ete", Assert.Single(alertes).Code);
        Assert.Equal("Été dans 12 jours : 1 produit à renforcer", alertes[0].Alerte);
    }

    // ---- Barre d'état du poste -----------------------------------------------------------------------------------------------

    private static readonly SaisonSuivieDto RamadanProche = new("ramadan", "Ramadan", new DateOnly(2026, 2, 18), new DateOnly(2026, 3, 19), false,
        "dans 4 semaines", 12, 3, 5, "Ramadan dans 4 semaines : 12 produits à renforcer");

    private static Pharma.Desktop.Services.AffichageBarre Barre(Func<string, bool> droits, IReadOnlyList<SaisonSuivieDto>? saisons) =>
        Pharma.Desktop.Services.PastillesBarre.Calculer(new Pharma.Desktop.Services.EtatBarre(true, new DateTime(2026, 1, 25, 10, 0, 0, DateTimeKind.Local), droits,
            new EtatPosteDto(true, new DateTime(2026, 1, 25, 6, 0, 0, DateTimeKind.Local), "reussie", null, null), Saisons: saisons));

    [Fact]
    public void La_barre_d_etat_annonce_la_saison_et_mene_a_la_liste_des_produits_a_renforcer()
    {
        var p = Assert.Single(Barre(d => d == "achats.commander", [RamadanProche]).Visibles);
        Assert.Equal("Ramadan dans 4 semaines : 12 à renforcer", p.Libelle);
        Assert.Equal("achats?onglet=commandes&vue=a-commander&etat=saison", p.Lien);
        Assert.Equal("Ramadan dans 4 semaines : 12 produits à renforcer", p.Titre);
        Assert.Null(p.Niveau);   // information : grise, jamais une anomalie
    }

    [Fact]
    public void La_barre_d_etat_ne_montre_l_alerte_de_saison_qu_a_qui_peut_commander_et_seulement_s_il_y_a_des_produits()
    {
        Assert.Empty(Barre(d => d == "stock.consulter", [RamadanProche]).Visibles);
        Assert.Empty(Barre(d => d == "achats.commander", null).Visibles);
        Assert.Empty(Barre(d => d == "achats.commander", []).Visibles);
        Assert.Empty(Barre(d => d == "achats.commander", [RamadanProche with { ARenforcer = 0, Alerte = null }]).Visibles);
    }
}
