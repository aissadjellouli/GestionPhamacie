using Pharma.Desktop.Services;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Tracodex Qarib au poste (lots E1 et E3) : règles d'affichage sans interface. États et motifs (mêmes valeurs que l'API locale), compte à rebours,
/// pastille de la barre d'état, saisie des lignes, saisie du réglage, flux « qarib_file », routes absentes du serveur de l'officine.
/// </summary>
public class QaribPosteTests
{
    private static readonly DateTimeOffset Maintenant = new(2026, 12, 4, 10, 0, 0, TimeSpan.FromHours(1));

    private static DemandeQaribDto Demande(string etat, DateTimeOffset? priseJusqua = null) =>
        new("D1", 1, "Patient 4F2A", "Fatima", etat, Maintenant.AddMinutes(-5), Maintenant.AddMinutes(25), Maintenant.AddDays(7), null, priseJusqua, null, null);

    [Fact]
    public void Les_etats_et_les_motifs_ont_les_valeurs_de_l_API_locale()
    {
        Assert.Equal(["a_juger", "prise", "jugee_conforme", "effacee"], RegleQaribPoste.Etats.Select(e => e.Id));
        Assert.Equal(["illisible", "expiree", "incomplete", "psychotrope_sensible", "falsification"], RegleQaribPoste.MotifsRefus.Select(m => m.Id));
        Assert.Equal(["falsification", "trafic", "usurpation", "autre"], RegleQaribPoste.MotifsSignalement.Select(m => m.Id));
        Assert.All(RegleQaribPoste.Etats, e => Assert.False(string.IsNullOrWhiteSpace(RegleQaribPoste.LibelleEtat(e.Id))));
        Assert.Equal("inconnu", RegleQaribPoste.LibelleEtat("inconnu"));
    }

    [Fact]
    public void Seul_le_motif_illisible_n_est_pas_compte_contre_le_patient()
    {
        Assert.False(RegleQaribPoste.MotifCompte("illisible"));
        foreach (var m in new[] { "expiree", "incomplete", "psychotrope_sensible", "falsification" }) Assert.True(RegleQaribPoste.MotifCompte(m));
        Assert.False(RegleQaribPoste.MotifCompte("inconnu"));
        Assert.Equal("Psychotrope ou produit sensible", RegleQaribPoste.LibelleMotif("psychotrope_sensible"));
        Assert.Equal("Trafic", RegleQaribPoste.LibelleMotif("trafic"));
        Assert.Equal("", RegleQaribPoste.LibelleMotif(null));
    }

    [Fact]
    public void Une_demande_se_prend_si_elle_est_a_juger_ou_si_son_verrou_est_echu()
    {
        Assert.True(RegleQaribPoste.Prenable(Demande("a_juger"), Maintenant));
        Assert.False(RegleQaribPoste.Prenable(Demande("prise", Maintenant.AddMinutes(10)), Maintenant));
        Assert.True(RegleQaribPoste.Prenable(Demande("prise", Maintenant.AddMinutes(-1)), Maintenant));
        Assert.False(RegleQaribPoste.Prenable(Demande("jugee_conforme"), Maintenant));
        Assert.False(RegleQaribPoste.Prenable(Demande("effacee"), Maintenant));
        Assert.True(RegleQaribPoste.ATraiter("a_juger") && RegleQaribPoste.ATraiter("prise"));
        Assert.False(RegleQaribPoste.ATraiter("effacee"));
    }

    [Theory]
    [InlineData(0, "échue", "urgent")]
    [InlineData(-5, "échue", "urgent")]
    [InlineData(1, "1 min", "attention")]
    [InlineData(10, "10 min", "attention")]
    [InlineData(11, "11 min", null)]
    [InlineData(30, "30 min", null)]
    [InlineData(75, "1 h 15", null)]
    [InlineData(180, "3 h 00", null)]
    public void Le_compte_a_rebours_arrondit_au_dessus_et_alerte_sous_dix_minutes(int minutes, string texte, string? niveau)
    {
        var (t, n) = RegleQaribPoste.CompteARebours(Maintenant.AddMinutes(minutes), Maintenant);
        Assert.Equal((texte, niveau), (t, n));
    }

    [Fact]
    public void Sans_echeance_le_compte_a_rebours_est_un_tiret()
    {
        Assert.Equal(("—", null), RegleQaribPoste.CompteARebours(null, Maintenant));
        // Les secondes comptent pour une minute entière : 10 min 30 s restent « 11 min »
        Assert.Equal("11 min", RegleQaribPoste.CompteARebours(Maintenant.AddSeconds(630), Maintenant).Texte);
    }

    [Fact]
    public void Le_numero_court_reprend_les_six_derniers_caracteres()
    {
        Assert.Equal("EF1234", RegleQaribPoste.NumeroCourt("abcdef1234"));
        Assert.Equal("AB", RegleQaribPoste.NumeroCourt("ab"));
    }

    [Fact]
    public void La_pastille_de_la_barre_dit_le_nombre_a_juger_sans_donnee_du_patient()
    {
        Assert.Null(RegleQaribPoste.TextePastille(0));
        Assert.Equal("1 ordonnance Qarib à juger", RegleQaribPoste.TextePastille(1));
        Assert.Equal("4 ordonnances Qarib à juger", RegleQaribPoste.TextePastille(4));
    }

    private static AffichageBarre Barre(int? aJuger, params string[] droits) =>
        PastillesBarre.Calculer(new EtatBarre(true, new DateTime(2026, 12, 4, 10, 0, 0, DateTimeKind.Local), droits.Contains, null, null, null, null, null,
            null, null, null, aJuger));

    [Fact]
    public void La_pastille_Qarib_ouvre_la_file_pour_qui_la_voit_et_seulement_s_il_y_a_une_ordonnance()
    {
        var p = Assert.Single(Barre(3, "patients.consulter").Visibles);
        Assert.Equal("qarib", p.Cle);
        Assert.Equal("3 ordonnances Qarib à juger", p.Libelle);
        Assert.Equal("patients/qarib", p.Lien);
        Assert.Null(p.Niveau);
        Assert.Empty(Barre(0, "patients.consulter").Visibles);
        Assert.Empty(Barre(null, "patients.consulter").Visibles);
        Assert.Empty(Barre(3, "caisse.vendre", "patients.juger").Visibles);   // sans « patients.consulter » : pas de file, pas de pastille
    }

    [Fact]
    public void Le_flux_des_postes_reconnait_la_sorte_qarib_file()
    {
        var l = new LectureFlux();
        string?[] lus = [.. new[] { "event: qarib_file", "data: 3", "", "event: autre", "data: 1", "" }.Select(l.Lire)];
        Assert.Equal(["qarib_file"], lus.OfType<string>());
    }

    // ---- Désignation des lignes ----
    private static RegleQaribPoste.LigneSaisie Ligne(long id = 1, string qte = "1", bool stock = true, string prix = "") =>
        new() { ProduitId = id, Nom = "Produit " + id, QuantiteTexte = qte, EnStock = stock, PrixTexte = prix };

    [Theory]
    [InlineData("1", 1)]
    [InlineData(" 12 ", 12)]
    [InlineData("999", 999)]
    [InlineData("0", null)]
    [InlineData("1000", null)]
    [InlineData("-3", null)]
    [InlineData("2,5", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void La_quantite_est_un_entier_de_1_a_999(string? texte, int? attendu) => Assert.Equal(attendu, RegleQaribPoste.Quantite(texte));

    [Theory]
    [InlineData("", true, null)]
    [InlineData("  ", true, null)]
    [InlineData("450", true, 450.0)]
    [InlineData("450,50", true, 450.5)]
    [InlineData("450.5", true, 450.5)]
    [InlineData("1 250", true, 1250.0)]
    [InlineData("-1", false, null)]
    [InlineData("abc", false, null)]
    [InlineData("200000000", false, null)]
    public void Le_prix_accepte_la_virgule_et_refuse_le_negatif(string texte, bool valide, double? attendu)
    {
        var (v, p) = RegleQaribPoste.Prix(texte);
        Assert.Equal(valide, v);
        Assert.Equal(attendu is { } a ? (decimal?)(decimal)a : null, p);
    }

    [Fact]
    public void Les_lignes_prepares_gardent_le_prix_seulement_pour_ce_que_l_officine_a()
    {
        var (lignes, e) = RegleQaribPoste.Preparer([Ligne(1, "2", true, "450,5"), Ligne(2, "1", false, "300")]);
        Assert.Null(e);
        Assert.Equal([new LigneQaribRequete(1, 2, true, 450.5m), new LigneQaribRequete(2, 1, false, null)], lignes);
        Assert.Equal(1, RegleQaribPoste.Manquantes([Ligne(1), Ligne(2, stock: false)]));
    }

    [Fact]
    public void Les_lignes_invalides_disent_la_premiere_erreur_sans_rien_perdre()
    {
        Assert.Equal("Désignez au moins un produit.", RegleQaribPoste.Preparer([]).Erreur);
        var saisies = new[] { Ligne(1, "0"), Ligne(2, prix: "x") };
        Assert.Contains("quantité", RegleQaribPoste.Preparer(saisies).Erreur);
        Assert.Contains("prix invalide", RegleQaribPoste.Preparer([Ligne(2, prix: "x")]).Erreur);
        // La préparation ne modifie pas la saisie : un refus ne vide rien
        Assert.Equal("0", saisies[0].QuantiteTexte);
        Assert.Contains("Au plus", RegleQaribPoste.Preparer(Enumerable.Range(1, 61).Select(i => Ligne(i)).ToList()).Erreur);
    }

    // ---- Photo : page, zoom, rotation, filigrane ----
    [Fact]
    public void La_page_le_zoom_et_la_rotation_restent_dans_leurs_bornes()
    {
        Assert.Equal(0, RegleQaribPoste.PageBornee(5, 0));
        Assert.Equal(3, RegleQaribPoste.PageBornee(9, 4));
        Assert.Equal(0, RegleQaribPoste.PageBornee(-2, 4));
        Assert.Equal(300, RegleQaribPoste.ZoomSuivant(300, 1));
        Assert.Equal(50, RegleQaribPoste.ZoomSuivant(50, -1));
        Assert.Equal(125, RegleQaribPoste.ZoomSuivant(100, 1));
        Assert.Equal(270, RegleQaribPoste.RotationSuivante(0, -1));
        Assert.Equal(0, RegleQaribPoste.RotationSuivante(270, 1));
        Assert.Equal(180, RegleQaribPoste.RotationSuivante(90, 1));
    }

    [Fact]
    public void Le_filigrane_porte_le_pseudonyme_et_le_pharmacien_jamais_le_prenom_ni_le_telephone()
    {
        Assert.Equal("Qarib · Patient 4F2A · Karim B.", RegleQaribPoste.Filigrane("Patient 4F2A", "Karim B."));
        Assert.Equal("Qarib · Patient 4F2A", RegleQaribPoste.Filigrane("Patient 4F2A", " "));
        // Ordonnance scannée d'une vente au comptoir (historique du patient) : jamais « Qarib »
        Assert.Equal("Vente · V-2026-000123 · Karim B.", RegleQaribPoste.Filigrane("V-2026-000123", "Karim B.", "Vente"));
    }

    // ---- État de l'officine et indisponibilité du central ----
    private static ReglageQaribDto Reglage(bool active, bool accord) => new(active, 1440, null, accord, accord ? 1 : null, null, null, null);
    private static CleQaribDto Cle() => new("0123456789abcdef", "x", 1, Maintenant);

    [Fact]
    public void Le_bandeau_dit_ce_qui_empeche_de_recevoir_et_dans_quel_ordre()
    {
        Assert.Contains("accord", RegleQaribPoste.EtatOfficine(new EtatQaribDto(Reglage(false, false), null, 0)).Texte);
        Assert.Contains("clé", RegleQaribPoste.EtatOfficine(new EtatQaribDto(Reglage(false, true), null, 0)).Texte);
        Assert.Contains("coupée", RegleQaribPoste.EtatOfficine(new EtatQaribDto(Reglage(false, true), Cle(), 0)).Texte);
        var (texte, niveau) = RegleQaribPoste.EtatOfficine(new EtatQaribDto(Reglage(true, true), Cle(), 2));
        Assert.Contains("ouverte", texte);
        Assert.Null(niveau);
        Assert.Equal("attention", RegleQaribPoste.EtatOfficine(new EtatQaribDto(Reglage(true, false), Cle(), 0)).Niveau);
    }

    [Fact]
    public void Le_central_injoignable_ou_non_active_est_reconnu_dans_le_message_du_refus()
    {
        Assert.True(RegleQaribPoste.CentralIndisponible("Tracodex Qarib : serveur central injoignable, réessayez dans un instant."));
        Assert.True(RegleQaribPoste.CentralIndisponible("Tracodex Qarib : synchronisation avec le serveur central non activée."));
        Assert.False(RegleQaribPoste.CentralIndisponible("Choisissez le motif du refus."));
        Assert.False(RegleQaribPoste.CentralIndisponible(null));
    }

    [Fact]
    public void Une_route_absente_du_serveur_de_l_officine_se_dit_en_clair_une_demande_introuvable_non()
    {
        Assert.Equal(RoutesQaribAbsentes.Message, RoutesQaribAbsentes.Traduire("Erreur 404."));
        Assert.Equal(RoutesQaribAbsentes.Message, RoutesQaribAbsentes.Traduire("Erreur 405."));
        Assert.Equal("Demande introuvable (déjà effacée ?).", RoutesQaribAbsentes.Traduire("Demande introuvable (déjà effacée ?)."));
        Assert.Null(RoutesQaribAbsentes.Traduire(null));
    }

    [Fact]
    public void Le_message_du_jugement_dit_photo_effacee_patient_averti_ou_reprend_celui_du_serveur()
    {
        Assert.Equal("Photo effacée, patient averti.", RegleQaribPoste.MessageJugement(new ResultatJugementQaribDto("ok", true, true, null, null), false));
        Assert.Contains("serveur central a été prévenu", RegleQaribPoste.MessageJugement(new ResultatJugementQaribDto("ok", false, true, null, null), true));
        Assert.Equal("Photo effacée ici ; le serveur central n'a pas pu être prévenu.",
            RegleQaribPoste.MessageJugement(new ResultatJugementQaribDto("ok", true, false, null, "Photo effacée ici ; le serveur central n'a pas pu être prévenu."), false));
    }

    // ---- Réglage de l'officine ----
    [Fact]
    public void Le_reglage_se_saisit_en_heures_et_part_en_minutes()
    {
        var s = new SaisieQarib { Active = true, DelaiHeures = "24", ReserveTexte = "" };
        var (r, e, champ) = s.Valider();
        Assert.Null(e);
        Assert.Null(champ);
        Assert.Equal(new ReglageQaribRequete(true, 1440, null), r);
        s.DelaiHeures = "1,5";
        Assert.Equal("delai", s.Valider().Champ);   // 1 h 30 : sous le minimum de 2 h
        s.DelaiHeures = "2"; s.ReserveTexte = "3";
        Assert.Equal(new ReglageQaribRequete(true, 120, 3), s.Valider().Requete);
        s.DelaiHeures = "48,5";
        Assert.Equal("delai", s.Valider().Champ);
        s.DelaiHeures = "48"; s.ReserveTexte = "1000";
        Assert.Equal("reserve", s.Valider().Champ);
        s.ReserveTexte = "-1";
        Assert.Equal("reserve", s.Valider().Champ);
        s.ReserveTexte = "0";
        Assert.Equal(new ReglageQaribRequete(true, 2880, 0), s.Valider().Requete);
    }

    [Fact]
    public void Le_reglage_charge_depuis_l_etat_puis_garde_la_saisie_de_l_employe()
    {
        var s = new SaisieQarib();
        Assert.False(s.Chargee);
        s.Charger(new ReglageQaribDto(true, 1440, 5, true, 1, null, null, null));   // 1 440 min = 24 h
        Assert.True(s.Chargee);
        Assert.Equal("24", s.DelaiHeures);
        Assert.Equal("5", s.ReserveTexte);
        Assert.True(s.Active);
        s.Charger(new ReglageQaribDto(false, 2880, null, true, 1, null, null, null));
        Assert.Equal("48", s.DelaiHeures);
        Assert.Equal("", s.ReserveTexte);
    }
}
