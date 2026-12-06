using Pharma.Application.Commun;
using Pharma.Desktop.Services;

namespace Pharma.Application.Tests;

/// <summary>Attente différée du poste (mise en avant des ordonnances Qarib après une connexion) et horloge de l'officine.</summary>
public class DelaiAnnulableTests
{
    [Fact]
    public async Task Le_delai_ecoule_renvoie_vrai()
    {
        using var delai = new DelaiAnnulable();
        Assert.True(await delai.AttendreAsync(TimeSpan.FromMilliseconds(20)));
    }

    [Fact]
    public async Task Une_nouvelle_attente_annule_la_precedente_qui_ne_doit_rien_faire()
    {
        using var delai = new DelaiAnnulable();
        var premiere = delai.AttendreAsync(TimeSpan.FromMinutes(5));
        var seconde = delai.AttendreAsync(TimeSpan.FromMilliseconds(20));
        Assert.False(await premiere);
        Assert.True(await seconde);
    }

    [Fact]
    public async Task La_fermeture_de_l_ecran_annule_l_attente_en_cours()
    {
        var delai = new DelaiAnnulable();
        var attente = delai.AttendreAsync(TimeSpan.FromMinutes(5));
        delai.Dispose();
        Assert.False(await attente);
    }

    [Fact]
    public void Annuler_sans_attente_en_cours_est_sans_effet()
    {
        var delai = new DelaiAnnulable();
        delai.Annuler();
        delai.Dispose();
    }

    [Fact]
    public void L_heure_locale_de_l_horloge_suit_l_horloge_et_non_celle_de_Windows()
    {
        // Horloge simulée (UTC) : l'heure locale en est déduite, jamais lue sur DateTime.Now
        IHorloge horloge = new HorlogeFixe(new DateOnly(2030, 3, 15));
        Assert.Equal(horloge.MaintenantUtc.ToLocalTime(), horloge.MaintenantLocal);
        Assert.Equal(2030, horloge.MaintenantLocal.Year);
    }
}
