using System.Globalization;

namespace Pharma.Desktop.Services;

/// <summary>
/// Montant saisi au clavier dans un champ texte (inputmode « decimal ») : la virgule tapée devient un point, tout de suite
/// (décision du titulaire du 2026-12-16) ; le texte est gardé tel que tapé (« 12. » reste affiché pendant la frappe), la valeur est
/// lue en culture invariante et arrondie au centime.
/// </summary>
public static class SaisieMontant
{
    /// <summary>Texte affiché dans le champ : virgule remplacée par un point, espaces retirés.</summary>
    public static string Normaliser(object? valeur) => (valeur?.ToString() ?? "").Replace(',', '.').Replace(" ", "").Replace(" ", "").Trim();

    /// <summary>Valeur du texte saisi ; null s'il est vide ou illisible.</summary>
    public static decimal? Lire(string? texte) =>
        decimal.TryParse(Normaliser(texte), NumberStyles.AllowDecimalPoint | NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var v)
            ? Math.Round(v, 2, MidpointRounding.AwayFromZero) : null;

    /// <summary>Texte d'un montant connu (point décimal, sans zéros inutiles) : « 5000 », « 12.5 ».</summary>
    public static string Texte(decimal? montant) => montant is { } m ? m.ToString("0.##", CultureInfo.InvariantCulture) : "";
}
