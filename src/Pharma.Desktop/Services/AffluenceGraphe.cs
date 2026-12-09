using System.Globalization;
using Pharma.Shared;

namespace Pharma.Desktop.Services;

/// <summary>
/// Affluence en graphique (Pilotage › Activité, « go affluence » du 2026-12-09). Règle testée sans écran.
/// </summary>
public static class AffluenceGraphe
{
    /// <summary>
    /// Moyenne de ventes par heure pour le jour choisi (« 1 » lundi … « 7 » dimanche), ou pour tous les jours ("") : moyenne pondérée par le
    /// nombre de jours comptés de chaque jour de la semaine (total des ventes de l'heure / jours avec des ventes), arrondie au dixième.
    /// Pointe : heure la plus chargée (la première en cas d'égalité), null sans vente.
    /// </summary>
    public static (List<decimal> Barres, int? Pointe, int Comptes) ParHeure(AffluenceDto a, string jour)
    {
        var heures = Math.Max(0, a.HeureFin - a.HeureDebut + 1);
        var jours = a.Jours.Where(j => j.JoursComptes > 0 && (jour == "" || j.Jour.ToString(CultureInfo.InvariantCulture) == jour)).ToList();
        var comptes = jours.Sum(j => j.JoursComptes);
        var barres = Enumerable.Range(0, heures).Select(i => comptes == 0 ? 0m
            : Math.Round(jours.Sum(j => (i < j.Moyennes.Count ? j.Moyennes[i] : 0m) * j.JoursComptes) / comptes, 1)).ToList();
        int? pointe = barres.Count == 0 || barres.Max() <= 0 ? null : a.HeureDebut + barres.IndexOf(barres.Max());
        return (barres, pointe, comptes);
    }
}
