using Pharma.Desktop.Services;

namespace Pharma.Application.Tests;

/// <summary>Fenêtre de bascule du poste (2026-12-03) : quand bloquer, compte à rebours de 5 minutes, jamais négatif.</summary>
public class BlocageServeurTests
{
    [Theory]
    [InlineData(SituationBascule.Attente, true)]
    [InlineData(SituationBascule.Indecis, true)]
    [InlineData(SituationBascule.Isole, true)]
    [InlineData(SituationBascule.Relais, false)]
    [InlineData(SituationBascule.Basculee, false)]
    [InlineData(SituationBascule.Repli, false)]
    [InlineData(SituationBascule.Normale, false)]
    public void Situation_de_la_vigie_avec_serveur_joignable(SituationBascule situation, bool bloque) =>
        Assert.Equal(bloque, BlocageServeur.Bloque(situation, serveurJoignable: true));

    [Fact]
    public void Aucun_serveur_joignable_bloque_tout() =>
        Assert.True(BlocageServeur.Bloque(SituationBascule.Normale, serveurJoignable: false));

    [Fact]
    public void Etat_inconnu_pendant_une_verification_ne_bloque_pas_a_lui_seul() =>
        Assert.False(BlocageServeur.Bloque(SituationBascule.Normale, serveurJoignable: null));

    [Fact]
    public void Compte_a_rebours_de_cinq_minutes_borne_a_zero()
    {
        var debut = new DateTime(2026, 12, 3, 10, 0, 0);
        Assert.Equal(TimeSpan.FromMinutes(5), BlocageServeur.Duree);
        Assert.Equal("5:00", BlocageServeur.Texte(BlocageServeur.Restant(debut, debut)));
        Assert.Equal("3:30", BlocageServeur.Texte(BlocageServeur.Restant(debut, debut.AddSeconds(90))));
        Assert.Equal(0.7, BlocageServeur.Part(BlocageServeur.Restant(debut, debut.AddSeconds(90))), 3);
        Assert.Equal(TimeSpan.Zero, BlocageServeur.Restant(debut, debut.AddMinutes(12)));
        Assert.Equal("0:00", BlocageServeur.Texte(TimeSpan.Zero));
        Assert.Equal(0, BlocageServeur.Part(TimeSpan.Zero));
    }
}

/// <summary>Délai avant la fenêtre quand le serveur ne répond plus (décision du titulaire du 2026-12-04 : 10 à 30 s, 15 par défaut).</summary>
public class DelaiFenetreBasculeTests
{
    private static readonly DateTime Debut = new(2026, 12, 4, 10, 0, 0);

    [Theory]
    [InlineData(null, 15)]
    [InlineData(5, 10)]
    [InlineData(20, 20)]
    [InlineData(60, 30)]   // ancien réglage (bandeau à 60 s) ramené à 30
    [InlineData(3600, 30)]
    public void Delai_borne_de_10_a_30_secondes(int? reglage, int attendu) =>
        Assert.Equal(TimeSpan.FromSeconds(attendu), BlocageServeur.DelaiAvantFenetre(reglage));

    [Fact]
    public void Micro_coupure_ne_bloque_pas_avant_le_delai()
    {
        Assert.Null(BlocageServeur.JoignabiliteRetenue(Debut, Debut.AddSeconds(14), null));
        Assert.False(BlocageServeur.Bloque(SituationBascule.Normale, BlocageServeur.JoignabiliteRetenue(Debut, Debut.AddSeconds(14), null)));
    }

    [Fact]
    public void Serveur_muet_pendant_le_delai_bloque_tout()
    {
        Assert.False(BlocageServeur.JoignabiliteRetenue(Debut, Debut.AddSeconds(15), null));
        Assert.True(BlocageServeur.Bloque(SituationBascule.Normale, BlocageServeur.JoignabiliteRetenue(Debut, Debut.AddSeconds(15), null)));
    }

    [Fact]
    public void Serveur_joignable_jamais_bloque() =>
        Assert.Null(BlocageServeur.JoignabiliteRetenue(null, Debut.AddHours(1), 10));

    [Fact]
    public void Bascule_en_cours_bloque_sans_attendre_le_delai() =>
        Assert.True(BlocageServeur.Bloque(SituationBascule.Attente, BlocageServeur.JoignabiliteRetenue(Debut, Debut.AddSeconds(1), 30)));
}
