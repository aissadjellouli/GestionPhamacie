using Pharma.Desktop.Services;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Tracodex Qarib, écran du poste (lot V2) : saisie des horaires contrôlée avant l'envoi (mêmes règles que le serveur : 3 plages au plus,
/// 00:00 à 24:00, fin après le début, sans chevauchement, bout à bout permis), ordre dimanche → samedi, copie sur les jours ouvrés,
/// reprise de l'horaire du contrôle interne, plage qui passe minuit coupée en deux.
/// </summary>
public class SaisieHorairesVitrineTests
{
    [Theory]
    [InlineData("8", 480)]
    [InlineData("08:30", 510)]
    [InlineData("8h30", 510)]
    [InlineData("0830", 510)]
    [InlineData("830", 510)]
    [InlineData(" 20:00 ", 1200)]
    [InlineData("00:00", 0)]
    [InlineData("24:00", 1440)]
    [InlineData("24", 1440)]
    public void Heure_lue_comme_la_tape_un_employe(string texte, int minutes)
    {
        Assert.True(HeureVitrine.TryLire(texte, out var lu));
        Assert.Equal(minutes, lu);
    }

    [Theory]
    [InlineData("")]
    [InlineData("  ")]
    [InlineData("25:00")]
    [InlineData("24:01")]
    [InlineData("12:60")]
    [InlineData("12:5")]
    [InlineData("abc")]
    [InlineData("1:2:3")]
    [InlineData("-1:00")]
    public void Heure_illisible_refusee(string texte) => Assert.False(HeureVitrine.TryLire(texte, out _));

    [Fact]
    public void Heure_remise_en_forme_ou_laissee_telle_quelle_si_illisible()
    {
        Assert.Equal("08:30", HeureVitrine.Normaliser("8h30"));
        Assert.Equal("24:00", HeureVitrine.Normaliser("24"));
        Assert.Equal("xx", HeureVitrine.Normaliser(" xx "));
    }

    [Fact]
    public void Semaine_dans_l_ordre_algerien_dimanche_a_samedi()
    {
        var s = SemaineVitrine.Depuis(null);
        Assert.Equal([7, 1, 2, 3, 4, 5, 6], s.Select(j => j.Jour));
        Assert.All(s, j => Assert.True(j.Ferme));
        Assert.Equal("Dimanche", SemaineVitrine.Nom(7));
        Assert.Equal("Samedi", SemaineVitrine.Nom(6));
    }

    [Fact]
    public void Semaine_relue_du_serveur_puis_renvoyee_a_l_identique()
    {
        var recu = new List<JourHoraireDto>
        {
            new(7, [new(540, 780), new(900, 1200)]),
            new(5, [new(0, 1440)])
        };
        var s = SemaineVitrine.Depuis(recu);
        Assert.Equal("09:00", s[0].Debut[0]);
        Assert.Equal("20:00", s[0].Fin[1]);
        var (jours, erreurs) = SemaineVitrine.Lire(s);
        Assert.Empty(erreurs);
        Assert.NotNull(jours);
        Assert.Equal(2, jours!.Count);
        Assert.Equal(new PlageHoraireDto(0, 1440), jours.Single(j => j.Jour == 5).Plages.Single());
        Assert.Equal(2, jours.Single(j => j.Jour == 7).Plages.Count);
    }

    [Fact]
    public void Jour_ferme_n_envoie_aucune_plage_mais_garde_la_saisie()
    {
        var j = new JourSaisie(1);
        (j.Debut[0], j.Fin[0]) = ("08:00", "12:00");
        j.Ferme = true;
        Assert.Empty(j.Lire().Plages);
        Assert.Equal("08:00", j.Debut[0]);
    }

    [Fact]
    public void Plages_triees_et_trois_au_plus()
    {
        var j = new JourSaisie(1);
        (j.Debut[0], j.Fin[0]) = ("18:00", "22:00");
        (j.Debut[1], j.Fin[1]) = ("08:00", "12:00");
        (j.Debut[2], j.Fin[2]) = ("13:00", "17:00");
        var l = j.Lire();
        Assert.Null(l.Erreur);
        Assert.Equal([480, 780, 1080], l.Plages.Select(p => p.DebutMin));
    }

    [Fact]
    public void Plage_a_moitie_saisie_refusee_avec_son_numero()
    {
        var j = new JourSaisie(1);
        j.Debut[1] = "08:00";
        Assert.Contains("Plage 2", j.Lire().Erreur);
    }

    [Fact]
    public void Chevauchement_refuse_bout_a_bout_permis()
    {
        var j = new JourSaisie(1);
        (j.Debut[0], j.Fin[0]) = ("08:00", "12:00");
        (j.Debut[1], j.Fin[1]) = ("12:00", "16:00");
        Assert.Null(j.Lire().Erreur);
        j.Debut[1] = "11:59";
        Assert.Contains("se chevauchent", j.Lire().Erreur);
    }

    [Fact]
    public void Debut_a_minuit_ou_fin_a_zero_refuses()
    {
        var j = new JourSaisie(1);
        (j.Debut[0], j.Fin[0]) = ("24:00", "24:00");
        Assert.NotNull(j.Lire().Erreur);
        (j.Debut[0], j.Fin[0]) = ("08:00", "00:00");
        Assert.NotNull(j.Lire().Erreur);
    }

    [Fact]
    public void Plage_qui_passe_minuit_refusee_avec_le_conseil_et_son_numero()
    {
        var j = new JourSaisie(5);
        (j.Debut[0], j.Fin[0]) = ("20:00", "02:00");
        var l = j.Lire();
        Assert.Contains("après minuit", l.Erreur);
        Assert.Equal(0, l.NuitPlage);
    }

    [Fact]
    public void Couper_a_minuit_ferme_le_jour_a_24h_et_ouvre_le_suivant_des_00h()
    {
        var s = SemaineVitrine.Depuis(null);
        var vendredi = s.Single(j => j.Jour == 5);
        vendredi.Ferme = false;
        (vendredi.Debut[0], vendredi.Fin[0]) = ("20:00", "02:00");
        Assert.Null(SemaineVitrine.CouperAMinuit(s, 5, 0));
        Assert.Equal("24:00", vendredi.Fin[0]);
        var samedi = s.Single(j => j.Jour == 6);
        Assert.False(samedi.Ferme);
        Assert.Equal(("00:00", "02:00"), (samedi.Debut[0], samedi.Fin[0]));
        var (jours, erreurs) = SemaineVitrine.Lire(s);
        Assert.Empty(erreurs);
        Assert.Equal(2, jours!.Count);
    }

    [Fact]
    public void Couper_a_minuit_le_samedi_se_prolonge_sur_le_dimanche_et_garde_ses_plages()
    {
        var s = SemaineVitrine.Depuis([new(7, [new(540, 780)])]);
        var samedi = s.Single(j => j.Jour == 6);
        samedi.Ferme = false;
        (samedi.Debut[0], samedi.Fin[0]) = ("21:00", "01:00");
        Assert.Null(SemaineVitrine.CouperAMinuit(s, 6, 0));
        var dimanche = s.Single(j => j.Jour == 7);
        Assert.Equal(("00:00", "01:00"), (dimanche.Debut[0], dimanche.Fin[0]));
        Assert.Equal(("09:00", "13:00"), (dimanche.Debut[1], dimanche.Fin[1]));
    }

    [Fact]
    public void Couper_a_minuit_refuse_si_le_lendemain_a_deja_trois_plages()
    {
        var s = SemaineVitrine.Depuis([new(6, [new(60, 120), new(180, 240), new(300, 360)])]);
        var vendredi = s.Single(j => j.Jour == 5);
        vendredi.Ferme = false;
        (vendredi.Debut[0], vendredi.Fin[0]) = ("20:00", "02:00");
        Assert.Contains("3 plages", SemaineVitrine.CouperAMinuit(s, 5, 0));
        Assert.Equal("02:00", vendredi.Fin[0]);   // rien n'a changé
    }

    [Fact]
    public void Copier_le_dimanche_sur_les_jours_ouvres_laisse_vendredi_et_samedi()
    {
        var s = SemaineVitrine.Depuis([new(7, [new(480, 720), new(900, 1200)]), new(5, [new(600, 700)])]);
        SemaineVitrine.CopierSurOuvres(s, 7);
        foreach (var jour in new[] { 1, 2, 3, 4 })
            Assert.Equal(("08:00", "20:00"), (s.Single(j => j.Jour == jour).Debut[0], s.Single(j => j.Jour == jour).Fin[1]));
        Assert.Equal("10:00", s.Single(j => j.Jour == 5).Debut[0]);
        Assert.True(s.Single(j => j.Jour == 6).Ferme);
    }

    [Fact]
    public void Horaire_du_controle_interne_remplit_les_sept_jours_sur_une_plage()
    {
        var s = SemaineVitrine.Depuis([new(7, [new(480, 720), new(900, 1200)])]);
        SemaineVitrine.RemplirTout(s, new PlageHoraireDto(480, 1260));
        Assert.All(s, j =>
        {
            Assert.False(j.Ferme);
            Assert.Equal(("08:00", "21:00", "", ""), (j.Debut[0], j.Fin[0], j.Debut[1], j.Fin[1]));
        });
    }

    [Fact]
    public void Saisie_gardee_chaque_partie_n_est_relue_que_pour_elle_meme()
    {
        var recu = new VitrineLocaleDto(new("Pharmacie du Centre", "1 rue A", "0550123456", null), "normal", [new(7, [new(480, 720)])],
            new PageDto<ExceptionVitrineDto>([], 0, 1, 20), new AccordVitrineDto(false, null, null, null, null),
            new SuggestionsVitrineDto(new(null, null, null, null), null, true), [], null);
        var saisie = new SaisieVitrine { Nom = "Brouillon", Feries = "ferme" };
        saisie.ChargerHoraires(recu);
        Assert.Equal("Brouillon", saisie.Nom);   // la fiche en cours n'est pas écrasée par l'enregistrement des horaires
        Assert.Equal("normal", saisie.Feries);
        saisie.ChargerFiche(recu);
        Assert.Equal("Pharmacie du Centre", saisie.Nom);
        Assert.Equal("", saisie.Telephone2);
    }
}

/// <summary>
/// Tracodex Qarib, accord ou retrait réussi sur le poste : l'état déjà gardé (« accord manquant », ou « visible » après un retrait) est
/// dépassé tant que le central n'a pas reçu l'accord par la synchronisation montante ; l'écran montre un message d'attente et ne bloque jamais.
/// </summary>
public class SuiviAccordVitrineTests
{
    private static readonly DateTimeOffset T0 = new(2026, 12, 1, 10, 0, 0, TimeSpan.Zero);

    private static EtatVitrinePosteDto Etat(bool ouvert = true, bool publiee = false, string? motif = null) =>
        new(true, null, T0, false, ouvert, publiee, motif, 1, null, null);

    [Fact]
    public void Sans_action_rien_n_est_en_attente()
    {
        Assert.False(new SuiviAccordVitrine().EnAttente(Etat(motif: "sans_accord"), T0));
    }

    [Fact]
    public void Apres_un_accord_l_ancien_etat_accord_manquant_n_est_pas_reaffiche()
    {
        var s = new SuiviAccordVitrine();
        s.Demarrer(true, T0);
        Assert.True(s.EnAttente(null, T0));                                          // pas encore relu
        Assert.True(s.EnAttente(Etat(motif: "sans_accord"), T0.AddSeconds(20)));     // état gardé d'avant l'accord
        Assert.True(s.EnAttente(Etat(motif: "charte_ancienne"), T0.AddSeconds(40)));
        Assert.Contains("accord enregistré", s.Message);
        Assert.Contains("envoi au serveur central en cours", s.Message);
    }

    [Theory]
    [InlineData(false, "fiche_incomplete")]
    [InlineData(false, "sans_commune")]
    [InlineData(true, null)]
    public void L_accord_est_confirme_quand_le_central_ne_dit_plus_accord_manquant(bool publiee, string? motif)
    {
        var s = new SuiviAccordVitrine();
        s.Demarrer(true, T0);
        Assert.False(s.EnAttente(Etat(publiee: publiee, motif: motif), T0.AddMinutes(1)));
        Assert.Equal(ActionAccordVitrine.Aucune, s.Action);
    }

    [Fact]
    public void Apres_un_retrait_l_ancien_etat_visible_n_est_pas_reaffiche_puis_le_central_confirme()
    {
        var s = new SuiviAccordVitrine();
        s.Demarrer(false, T0);
        Assert.True(s.EnAttente(Etat(publiee: true), T0.AddSeconds(15)));
        Assert.Contains("retrait enregistré", s.Message);
        Assert.Contains("en cours de prise en compte", s.Message);
        Assert.False(s.EnAttente(Etat(motif: "sans_accord"), T0.AddMinutes(7)));
    }

    [Fact]
    public void Central_injoignable_attente_gardee_puis_jamais_bloquant_apres_dix_minutes()
    {
        var s = new SuiviAccordVitrine();
        s.Demarrer(true, T0);
        var injoignable = new EtatVitrinePosteDto(false, "injoignable", null, false, false, false, null, null, null, null);
        Assert.True(s.EnAttente(injoignable, T0.AddMinutes(3)));
        Assert.True(s.EnAttente(Etat(motif: "sans_accord"), T0.AddMinutes(9)));
        Assert.False(s.EnAttente(Etat(motif: "sans_accord"), T0 + SuiviAccordVitrine.DureeMax + TimeSpan.FromSeconds(1)));   // état relu montré tel quel
        Assert.Equal(ActionAccordVitrine.Aucune, s.Action);
    }

    [Fact]
    public void Service_ferme_l_etat_du_central_est_montre_sans_attente()
    {
        var s = new SuiviAccordVitrine();
        s.Demarrer(true, T0);
        Assert.False(s.EnAttente(Etat(ouvert: false, motif: "sans_accord"), T0));
    }
}
