using Pharma.Domain.Commun;
using Pharma.Domain.Vitrine;

namespace Pharma.Domain.Tests;

/// <summary>
/// Tracodex Qarib (vitrine publique), lot V1 : règles des horaires publics (bornes, minuit, 3 plages, chevauchement), des exceptions
/// (durée, passé, nature, plages, note), de la fiche publique (nom, adresse, téléphones). Les contraintes du script 207 les reprennent.
/// </summary>
public class VitrineReglesTests
{
    private static PlageHoraire P(int debut, int fin) => new(debut, fin);
    private static readonly DateOnly Aujourdhui = new(2026, 12, 1);

    [Fact]
    public void Semaine_type_triee_jours_fermes_retires_et_plages_dans_l_ordre()
    {
        var r = RegleHorairesVitrine.Verifier([
            new JourHoraire(7, [P(900, 1140), P(480, 720)]),
            new JourHoraire(5, []),
            new JourHoraire(1, [P(480, 1200)])
        ]);
        Assert.Equal([1, 7], r.Select(j => j.Jour));
        Assert.Equal([P(480, 720), P(900, 1140)], r[1].Plages);
        Assert.Empty(RegleHorairesVitrine.Verifier(null));
    }

    [Fact]
    public void Minuit_est_1440_et_une_plage_bout_a_bout_est_permise()
    {
        var r = RegleHorairesVitrine.Verifier([new JourHoraire(4, [P(0, 480), P(480, 720), P(1200, 1440)])]);
        Assert.Equal(3, r.Single().Plages.Count);
        Assert.Equal("24:00", RegleHorairesVitrine.Heure(1440));
        Assert.Equal("08:05", RegleHorairesVitrine.Heure(485));
    }

    [Theory]
    [InlineData(-1, 480)]
    [InlineData(1440, 1440)]
    [InlineData(480, 1441)]
    [InlineData(720, 720)]
    [InlineData(1200, 120)]   // après minuit : à saisir sur le jour suivant
    public void Plage_hors_bornes_ou_a_l_envers_refusee_sur_le_champ_du_jour(int debut, int fin)
    {
        var e = Assert.Throws<RegleMetierException>(() => RegleHorairesVitrine.Verifier([new JourHoraire(3, [P(debut, fin)])]));
        Assert.Equal("horaires_3", e.Champ);
    }

    [Fact]
    public void Quatre_plages_chevauchement_jour_inconnu_ou_double_refuses()
    {
        Assert.Throws<RegleMetierException>(() => RegleHorairesVitrine.Verifier([new JourHoraire(1, [P(0, 60), P(60, 120), P(120, 180), P(180, 240)])]));
        var chevauchement = Assert.Throws<RegleMetierException>(() => RegleHorairesVitrine.Verifier([new JourHoraire(2, [P(480, 780), P(720, 1080)])]));
        Assert.Contains("se chevauchent", chevauchement.Message);
        Assert.Throws<RegleMetierException>(() => RegleHorairesVitrine.Verifier([new JourHoraire(8, [P(480, 720)])]));
        Assert.Throws<RegleMetierException>(() => RegleHorairesVitrine.Verifier([new JourHoraire(0, [P(480, 720)])]));
        Assert.Throws<RegleMetierException>(() => RegleHorairesVitrine.Verifier([new JourHoraire(1, [P(480, 720)]), new JourHoraire(1, [P(900, 1000)])]));
    }

    [Fact]
    public void Ordre_d_affichage_de_la_semaine_algerienne_dimanche_a_samedi()
    {
        Assert.Equal([7, 1, 2, 3, 4, 5, 6], RegleHorairesVitrine.OrdreAffichage);
        Assert.Equal("dimanche", RegleHorairesVitrine.NomJour(RegleHorairesVitrine.OrdreAffichage[0]));
        Assert.Equal("samedi", RegleHorairesVitrine.NomJour(RegleHorairesVitrine.OrdreAffichage[^1]));
    }

    [Fact]
    public void Exception_fermee_ou_horaires_particuliers_acceptee_et_mise_en_forme()
    {
        var f = RegleExceptionVitrine.Verifier(Aujourdhui, Aujourdhui.AddDays(60), " fermee ", null, "  Congé   annuel ", Aujourdhui);
        Assert.Equal((NaturesExceptionVitrine.Fermee, "Congé annuel"), (f.Nature, f.Note));
        Assert.Empty(f.Plages);
        var h = RegleExceptionVitrine.Verifier(Aujourdhui.AddDays(-1), Aujourdhui.AddDays(-1), "horaires", [P(900, 1140), P(480, 720)], null, Aujourdhui);
        Assert.Equal([P(480, 720), P(900, 1140)], h.Plages);   // la veille est encore acceptée (fin au plus tôt hier)
        Assert.Null(h.Note);
    }

    [Fact]
    public void Exception_trop_longue_a_l_envers_terminee_ou_incoherente_refusee()
    {
        Assert.Equal("au", Assert.Throws<RegleMetierException>(() => RegleExceptionVitrine.Verifier(Aujourdhui, Aujourdhui.AddDays(61), "fermee", null, null, Aujourdhui)).Champ);
        Assert.Equal("au", Assert.Throws<RegleMetierException>(() => RegleExceptionVitrine.Verifier(Aujourdhui.AddDays(2), Aujourdhui, "fermee", null, null, Aujourdhui)).Champ);
        Assert.Equal("au", Assert.Throws<RegleMetierException>(() => RegleExceptionVitrine.Verifier(Aujourdhui.AddDays(-5), Aujourdhui.AddDays(-2), "fermee", null, null, Aujourdhui)).Champ);
        Assert.Equal("nature", Assert.Throws<RegleMetierException>(() => RegleExceptionVitrine.Verifier(Aujourdhui, Aujourdhui, "ouverte", null, null, Aujourdhui)).Champ);
        Assert.Equal("plages", Assert.Throws<RegleMetierException>(() => RegleExceptionVitrine.Verifier(Aujourdhui, Aujourdhui, "fermee", [P(480, 720)], null, Aujourdhui)).Champ);
        Assert.Equal("plages", Assert.Throws<RegleMetierException>(() => RegleExceptionVitrine.Verifier(Aujourdhui, Aujourdhui, "horaires", [], null, Aujourdhui)).Champ);
        Assert.Equal("plages", Assert.Throws<RegleMetierException>(() => RegleExceptionVitrine.Verifier(Aujourdhui, Aujourdhui, "horaires", [P(480, 780), P(720, 900)], null, Aujourdhui)).Champ);
        Assert.Equal("note", Assert.Throws<RegleMetierException>(() => RegleExceptionVitrine.Verifier(Aujourdhui, Aujourdhui, "fermee", null, new string('a', 201), Aujourdhui)).Champ);
    }

    [Fact]
    public void Periodes_qui_se_recouvrent_dates_incluses()
    {
        Assert.True(RegleExceptionVitrine.SeRecouvrent(Aujourdhui, Aujourdhui.AddDays(3), Aujourdhui.AddDays(3), Aujourdhui.AddDays(5)));
        Assert.False(RegleExceptionVitrine.SeRecouvrent(Aujourdhui, Aujourdhui.AddDays(3), Aujourdhui.AddDays(4), Aujourdhui.AddDays(5)));
    }

    [Fact]
    public void Fiche_mise_en_forme_telephones_nettoyes_et_completude()
    {
        var f = RegleFichePublique.Verifier("  Pharmacie   du Centre ", "12, rue  Didouche\nMourad ", "021 12.34-56", "(0550) 12 34 56");
        Assert.Equal(("Pharmacie du Centre", "12, rue Didouche Mourad", "021123456", "0550123456"), (f.Nom, f.Adresse, f.Telephone1, f.Telephone2));
        Assert.True(f.Complete);
        // Second téléphone seul : il devient le premier ; doublon retiré
        var g = RegleFichePublique.Verifier(null, null, null, "0661000000");
        Assert.Equal(("0661000000", (string?)null), (g.Telephone1, g.Telephone2));
        Assert.False(g.Complete);
        Assert.Null(RegleFichePublique.Verifier("Pharmacie", "Rue", "021000000", "021 000 000").Telephone2);
    }

    [Theory]
    [InlineData("X", null, null, "nom_public")]
    [InlineData("Pharmacie <script>", null, null, "nom_public")]
    [InlineData("Pharmacie​cachée", null, null, "nom_public")]
    [InlineData(null, "rue > 3", null, "adresse_publique")]
    [InlineData(null, null, "+213 21 00 00 00", "telephone_1")]
    [InlineData(null, null, "12345678", "telephone_1")]
    [InlineData(null, null, "05500000000", "telephone_1")]
    [InlineData(null, null, "05x0000000", "telephone_1")]
    public void Fiche_invalide_refusee_sur_le_champ(string? nom, string? adresse, string? telephone, string champ)
    {
        var e = Assert.Throws<RegleMetierException>(() => RegleFichePublique.Verifier(nom, adresse, telephone, null));
        Assert.Equal(champ, e.Champ);
    }

    [Fact]
    public void Nom_et_adresse_aux_bornes()
    {
        Assert.Equal(120, RegleFichePublique.Verifier(new string('a', 120), null, null, null).Nom!.Length);
        Assert.Throws<RegleMetierException>(() => RegleFichePublique.Verifier(new string('a', 121), null, null, null));
        Assert.Equal(300, RegleFichePublique.Verifier(null, new string('a', 300), null, null).Adresse!.Length);
        Assert.Throws<RegleMetierException>(() => RegleFichePublique.Verifier(null, new string('a', 301), null, null));
        // Nom en arabe accepté tel quel
        Assert.Equal("صيدلية الوسط", RegleFichePublique.Verifier("صيدلية الوسط", null, null, null).Nom);
    }
}
