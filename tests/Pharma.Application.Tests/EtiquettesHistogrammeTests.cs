using Pharma.Desktop.Services;

namespace Pharma.Application.Tests;

/// <summary>« Ventes par semaine » sur l'année : nom du mois sous sa première semaine seulement (2026-12-09), dates gardées sur peu de semaines.</summary>
public class EtiquettesHistogrammeTests
{
    private static List<DateOnly> Semaines(DateOnly debut, int n) => Enumerable.Range(0, n).Select(i => debut.AddDays(7 * i)).ToList();

    [Fact]
    public void Peu_de_semaines_chaque_barre_garde_sa_date()
    {
        Assert.Equal(["01/12", "08/12", "15/12"], EtiquettesHistogramme.Semaines(Semaines(new DateOnly(2026, 12, 1), 3)));
    }

    [Fact]
    public void Annee_nom_du_mois_sous_sa_premiere_semaine_seulement()
    {
        var e = EtiquettesHistogramme.Semaines(Semaines(new DateOnly(2025, 12, 29), 50));
        Assert.Equal(50, e.Count);
        Assert.Equal("déc.", e[0]);                  // première barre toujours nommée
        Assert.Equal("janv.", e[1]);                 // 05/01/2026 : premier lundi de janvier
        Assert.Equal("", e[2]);
        Assert.Equal(13, e.Count(x => x != ""));     // décembre 2025, puis janvier à décembre 2026 (dernière semaine : 07/12/2026)
        Assert.Equal("déc.", e[^1]);
    }

    [Fact]
    public void Jours_numerotes_sur_un_mois_noms_de_mois_au_dela()
    {
        var mois = Enumerable.Range(0, 31).Select(i => new DateOnly(2026, 12, 1).AddDays(i)).ToList();
        Assert.Equal("1", EtiquettesHistogramme.Jours(mois)[0]);
        Assert.Equal("31", EtiquettesHistogramme.Jours(mois)[^1]);
        var annee = Enumerable.Range(0, 343).Select(i => new DateOnly(2026, 1, 1).AddDays(i)).ToList();   // 1er janvier → 9 décembre
        var e = EtiquettesHistogramme.Jours(annee);
        Assert.Equal("janv.", e[0]);
        Assert.Equal("févr.", e[31]);
        Assert.Equal(12, e.Count(x => x != ""));
    }
}
