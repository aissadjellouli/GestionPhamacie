using Pharma.Shared.Vitrine;
using Pharma.Vitrine.Calculs;
using Pharma.Vitrine.Donnees;

namespace Pharma.Vitrine.Tests;

/// <summary>Statut d'ouverture (plages, minuit, exceptions, fériés, garde), distance, voisinage, rotation.</summary>
public class CalculsTests
{
    private static readonly HeureLocale H = HeureLocale.Algerie;
    private static readonly HashSet<DateOnly> AucunFerie = [];

    /// <summary>Instant UTC d'une heure locale d'Alger (UTC+1) en décembre 2026.</summary>
    private static DateTimeOffset Alger(int jour, int heure, int minute = 0) => new DateTimeOffset(2026, 12, jour, heure, minute, 0, TimeSpan.FromHours(1));

    private static Api.StatutOuvertureDto Statut(OfficineVitrineV1 o, DateTimeOffset t, IReadOnlySet<DateOnly>? feries = null,
        IEnumerable<GardeVitrineV1>? gardes = null, string langue = "fr") =>
        CalculHoraires.Statut(o, feries ?? AucunFerie, gardes ?? [], t, H, langue);

    [Fact]
    public void Ouverte_dans_une_plage_ferme_a_la_fin_de_la_plage()
    {
        var s = Statut(Jeu.Officine(Jeu.Id(1)), Alger(1, 10));
        Assert.Equal("ouverte", s.Code);
        Assert.Equal("Ouverte · ferme à 12:30", s.Libelle);
        Assert.Equal(Alger(1, 12, 30), s.Jusqua);
        Assert.Equal(TimeSpan.FromHours(1), s.CalculeLe.Offset);
    }

    [Fact]
    public void Fermee_entre_deux_plages_puis_le_soir_puis_vendredi()
    {
        var o = Jeu.Officine(Jeu.Id(1));
        var midi = Statut(o, Alger(1, 13));
        Assert.Equal(("fermee", "Fermée · ouvre à 14:00"), (midi.Code, midi.Libelle));
        Assert.Equal(Alger(1, 14), midi.ProchaineOuverture);
        Assert.Equal("Fermée · ouvre demain à 08:00", Statut(o, Alger(1, 20)).Libelle);
        // Jeudi 3 au soir : vendredi fermé, samedi 08:00
        Assert.Equal("Fermée · ouvre samedi à 08:00", Statut(o, Alger(3, 20)).Libelle);
        // Bornes : 12:30 exactement est fermé, 08:00 exactement est ouvert
        Assert.Equal("fermee", Statut(o, Alger(1, 12, 30)).Code);
        Assert.Equal("ouverte", Statut(o, Alger(1, 8)).Code);
    }

    [Fact]
    public void Passage_de_minuit_plage_prolongee_par_le_lendemain()
    {
        var o = Jeu.Officine(Jeu.Id(1), semaine: [new JourVitrineV1(2, [[1200, 1440]]), new JourVitrineV1(3, [[0, 120], [480, 720]])]);
        var soir = Statut(o, Alger(1, 23));
        Assert.Equal(("ouverte", "Ouverte · ferme demain à 02:00"), (soir.Code, soir.Libelle));
        Assert.Equal(Alger(2, 2), soir.Jusqua);
        var nuit = Statut(o, Alger(2, 1));
        Assert.Equal(("ouverte", "Ouverte · ferme à 02:00"), (nuit.Code, nuit.Libelle));
        Assert.Equal("Fermée · ouvre à 08:00", Statut(o, Alger(2, 3)).Libelle);
    }

    [Fact]
    public void Ouverte_jour_et_nuit()
    {
        var o = Jeu.Officine(Jeu.Id(1), semaine: [.. Enumerable.Range(1, 7).Select(j => new JourVitrineV1(j, [[0, 1440]]))]);
        var s = Statut(o, Alger(1, 10));
        Assert.Equal("ouverte", s.Code);
        Assert.True(s.Jusqua > Alger(7, 0));
    }

    [Fact]
    public void Exception_fermee_et_exception_horaires()
    {
        var fermee = Jeu.Officine(Jeu.Id(1), exceptions: [new ExceptionVitrineV1(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 1), "fermee", [])]);
        var s = Statut(fermee, Alger(1, 10));
        Assert.Equal(("fermee_exceptionnellement", "Fermée exceptionnellement · ouvre demain à 08:00"), (s.Code, s.Libelle));
        var horaires = Jeu.Officine(Jeu.Id(1), exceptions: [new ExceptionVitrineV1(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2), "horaires", [[600, 660]])]);
        Assert.Equal("Ouverte · ferme à 11:00", Statut(horaires, Alger(1, 10, 30)).Libelle);
        Assert.Equal("fermee", Statut(horaires, Alger(1, 9)).Code);
        Assert.Equal("Fermée · ouvre demain à 10:00", Statut(horaires, Alger(1, 15)).Libelle);
    }

    [Fact]
    public void Jour_ferie_ferme_ou_horaires_normaux()
    {
        var feries = new HashSet<DateOnly> { new(2026, 12, 2) };
        var ferme = Statut(Jeu.Officine(Jeu.Id(1), feries: "ferme"), Alger(2, 10), feries);
        Assert.Equal(("fermee_exceptionnellement", "Fermée (jour férié) · ouvre demain à 08:00"), (ferme.Code, ferme.Libelle));
        Assert.Equal("ouverte", Statut(Jeu.Officine(Jeu.Id(1), feries: "normal"), Alger(2, 10), feries).Code);
        // La veille (mardi soir) : prochaine ouverture jeudi, le mercredi férié est sauté
        Assert.Equal("Fermée · ouvre jeudi à 08:00", Statut(Jeu.Officine(Jeu.Id(1)), Alger(1, 20), feries).Libelle);
    }

    [Fact]
    public void Garde_en_cours_l_emporte()
    {
        var garde = new GardeVitrineV1(Jeu.Id(1), "Pharmacie Exemple", null, null, 1601, "nuit", "commune", Alger(1, 19), Alger(2, 8));
        var s = Statut(Jeu.Officine(Jeu.Id(1)), Alger(1, 21), gardes: [garde]);
        Assert.Equal(("de_garde", "De garde jusqu'à demain 08:00"), (s.Code, s.Libelle));
        Assert.Equal(Alger(2, 8), s.Jusqua);
        Assert.Equal("De garde jusqu'à 08:00", Statut(Jeu.Officine(Jeu.Id(1)), Alger(2, 3), gardes: [garde]).Libelle);
        Assert.Equal("ouverte", Statut(Jeu.Officine(Jeu.Id(1)), Alger(2, 9), gardes: [garde]).Code);
    }

    [Fact]
    public void Sans_horaires_statut_inconnu_et_libelles_traduits()
    {
        Assert.Equal("inconnu", Statut(Jeu.Officine(Jeu.Id(1), semaine: []), Alger(1, 10)).Code);
        Assert.Equal("Open · closes at 12:30", Statut(Jeu.Officine(Jeu.Id(1)), Alger(1, 10), langue: "en").Libelle);
        Assert.Equal("Closed · opens tomorrow at 08:00", Statut(Jeu.Officine(Jeu.Id(1)), Alger(1, 20), langue: "en").Libelle);
        Assert.Contains("12:30", Statut(Jeu.Officine(Jeu.Id(1)), Alger(1, 10), langue: "ar").Libelle);
        Assert.StartsWith("مفتوحة", Statut(Jeu.Officine(Jeu.Id(1)), Alger(1, 10), langue: "ar").Libelle);
    }

    [Fact]
    public void Heure_des_plages_et_minuit()
    {
        Assert.Equal("08:00", CalculHoraires.Heure(480));
        Assert.Equal("24:00", CalculHoraires.Heure(1440));
        Assert.Equal(new DateTimeOffset(2026, 12, 2, 0, 0, 0, TimeSpan.FromHours(1)), H.Instant(new DateOnly(2026, 12, 1), 1440));
    }

    [Fact]
    public void Distance_haversine_et_arrondi()
    {
        var algerOran = Distance.Km(36.7764, 3.0586, 35.6971, -0.6308);
        Assert.InRange(algerOran, 340, 370);
        Assert.Equal(0, Distance.Km(36.7, 3.0, 36.7, 3.0));
        Assert.Equal(20, Distance.Arrondie(20.4));
        Assert.Equal(21, Distance.Arrondie(20.5));
    }

    [Fact]
    public void Voisinage_a_30_km()
    {
        var index = IndexVitrine.Construire(Jeu.Instantane(), "x", 30);
        Assert.Equal([1601, 1602, 1640], index.Voisines[1601]);
        Assert.DoesNotContain(1650, index.Voisines[1601]);
        Assert.Equal([3101], index.Voisines[3101]);
        Assert.Equal([1601, 1602, 1640, 1650], IndexVitrine.Construire(Jeu.Instantane(), "x", 60).Voisines[1601]);
    }

    [Fact]
    public void Rotation_stable_dans_la_journee_et_change_selon_les_jours()
    {
        var jour = new DateOnly(2026, 12, 1);
        Assert.Equal(Rotation.Cle(Jeu.Id(1), jour), Rotation.Cle(Jeu.Id(1), jour));
        var ordres = Enumerable.Range(0, 30).Select(n => Rotation.Cle(Jeu.Id(1), jour.AddDays(n)) < Rotation.Cle(Jeu.Id(2), jour.AddDays(n))).Distinct().Count();
        Assert.Equal(2, ordres);
    }
}
