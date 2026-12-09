using System.Globalization;

namespace Pharma.Desktop.Services;

/// <summary>
/// Libellés sous les barres de « Ventes par semaine » (remarque du titulaire du 2026-12-09 : sur l'année, les 50 dates se chevauchaient).
/// Jusqu'à <see cref="SemainesMaxDatees"/> semaines, chaque barre garde sa date (jj/mm) ; au-delà, seule la première semaine de chaque mois
/// porte le nom court du mois (« janv. », « févr. »…), les autres rien. Le détail reste au survol et dans le tableau.
/// </summary>
public static class EtiquettesHistogramme
{
    public const int SemainesMaxDatees = 14;
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Au-delà, les barres par jour du tableau de bord financier ne portent plus le numéro du jour mais le nom du mois.</summary>
    public const int JoursMaxNumerotes = 31;

    /// <summary>
    /// Libellé de chaque jour (Tableau de bord financier, « Chiffre d'affaires par jour ») : numéro du jour jusqu'à
    /// <see cref="JoursMaxNumerotes"/> jours ; au-delà (dates choisies sur une longue période), nom court du mois sous son premier jour seulement.
    /// </summary>
    public static IReadOnlyList<string> Jours(IReadOnlyList<DateOnly> jours)
    {
        if (jours.Count <= JoursMaxNumerotes) return jours.Select(d => d.Day.ToString(Fr)).ToList();
        return jours.Select((d, i) => i == 0 || d.Month != jours[i - 1].Month ? d.ToString("MMM", Fr) : "").ToList();
    }

    /// <summary>Libellé de chaque semaine (même ordre que les débuts de semaine reçus) ; "" : pas de libellé sous cette barre.</summary>
    public static IReadOnlyList<string> Semaines(IReadOnlyList<DateOnly> debuts)
    {
        if (debuts.Count <= SemainesMaxDatees) return debuts.Select(d => d.ToString("dd/MM", Fr)).ToList();
        return debuts.Select((d, i) => i == 0 || d.Month != debuts[i - 1].Month ? d.ToString("MMM", Fr) : "").ToList();
    }
}
