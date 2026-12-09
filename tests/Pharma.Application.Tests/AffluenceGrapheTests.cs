using Pharma.Desktop.Services;
using Pharma.Shared;

namespace Pharma.Application.Tests;

/// <summary>
/// Affluence en graphique (Pilotage › Activité, « go affluence » du 2026-12-09) : barres par heure pour un jour de la semaine, ou pour tous
/// les jours (moyenne pondérée par les jours comptés), heure de pointe repérée.
/// </summary>
public class AffluenceGrapheTests
{
    private static AffluenceDto Grille(params JourAffluenceDto[] jours) =>
        new(new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 9), 8, 10, jours, 6m, 40, [], [], false);

    [Fact]
    public void Tous_les_jours_moyenne_ponderee_par_les_jours_comptes()
    {
        // Lundi : 2 jours comptés (2, 4, 1 ventes en moyenne) ; mardi : 1 jour compté (5, 1, 1)
        var a = Grille(new JourAffluenceDto(1, 2, 14, [2m, 4m, 1m], 9, 10), new JourAffluenceDto(2, 1, 7, [5m, 1m, 1m], 8, 9));
        var (barres, pointe, comptes) = AffluenceGraphe.ParHeure(a, "");
        Assert.Equal(3, comptes);
        Assert.Equal([3m, 3m, 1m], barres);        // 8 h : (2×2 + 5×1) / 3 = 3 ; 9 h : (4×2 + 1×1) / 3 = 3
        Assert.Equal(8, pointe);                   // égalité : la première heure
    }

    [Fact]
    public void Un_jour_choisi_ses_moyennes_et_sa_pointe()
    {
        var a = Grille(new JourAffluenceDto(1, 2, 14, [2m, 4m, 1m], 9, 10), new JourAffluenceDto(2, 1, 7, [5m, 1m, 1m], 8, 9));
        var (barres, pointe, comptes) = AffluenceGraphe.ParHeure(a, "1");
        Assert.Equal(2, comptes);
        Assert.Equal([2m, 4m, 1m], barres);
        Assert.Equal(9, pointe);
    }

    [Fact]
    public void Jour_sans_vente_aucune_barre_ni_pointe()
    {
        var a = Grille(new JourAffluenceDto(1, 2, 14, [2m, 4m, 1m], 9, 10), new JourAffluenceDto(7, 0, 0, [0m, 0m, 0m], null, null));
        var (barres, pointe, comptes) = AffluenceGraphe.ParHeure(a, "7");
        Assert.Equal(0, comptes);
        Assert.Equal([0m, 0m, 0m], barres);
        Assert.Null(pointe);
    }
}
