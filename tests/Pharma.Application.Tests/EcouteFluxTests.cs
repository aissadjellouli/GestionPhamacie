using Pharma.Desktop.Services;

namespace Pharma.Application.Tests;

/// <summary>Écoute du flux d'événements du serveur par le poste (2026-11-29) : lecture des lignes, reprises espacées, ouverture.</summary>
public class EcouteFluxTests
{
    [Fact]
    public void Lecture_donne_une_sorte_par_bloc_et_ignore_vie_version_et_sortes_inconnues()
    {
        var l = new LectureFlux();
        string?[] lus = [.. new[]
        {
            "retry: 2000", "event: version", "data: 7", "",          // version de départ : rien
            ": ok", "",                                              // commentaire de vie : rien
            "event: attentes", "data: 8", "",
            "event: dispo", "data: 9", "",
            "event: compteurs", "data: 10", "",
            "event: inconnue", "data: 11", "",
            "data: 12", ""                                           // sans event : rien
        }.Select(l.Lire)];
        Assert.Equal(["attentes", "dispo", "compteurs"], lus.OfType<string>());
    }

    [Fact]
    public void Reprises_a_1_2_5_10_puis_30_secondes_avec_moins_d_une_seconde_de_hasard()
    {
        double[] attendues = [1, 2, 5, 10, 30, 30, 30];
        for (var i = 0; i < attendues.Length; i++)
        {
            var a = RegleEcoute.AttenteAvant(i).TotalSeconds;
            Assert.InRange(a, attendues[i], attendues[i] + 1);
        }
        Assert.InRange(RegleEcoute.AttenteAvant(-3).TotalSeconds, 1, 2);
        Assert.Equal(TimeSpan.FromSeconds(45), RegleEcoute.Silence);
    }

    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(false, false, false, false)]
    [InlineData(true, true, false, false)]    // super admin : aucun compteur d'employé
    [InlineData(true, false, true, false)]    // PC non autorisé : Administration seulement
    public void Flux_ouvert_seulement_pour_un_employe_du_comptoir(bool connecte, bool superAdmin, bool administrationSeule, bool attendu) =>
        Assert.Equal(attendu, RegleEcoute.Ouvrable(connecte, superAdmin, administrationSeule));
}
