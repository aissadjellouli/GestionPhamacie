using System.Text.RegularExpressions;

namespace Pharma.Shared;

/// <summary>
/// Formats des coordonnées pour les indications à la saisie sur le poste (2026-12-15), sans attendre le serveur : copie exacte de
/// Pharma.Domain.Notifications.RegleDestinataire (le poste ne référence pas le domaine). Le serveur reste seul juge (contrôle commun
/// ControleCoordonnees) ; un test vérifie que les deux copies répondent pareil.
/// </summary>
public static class FormatsCoordonnees
{
    private static readonly Regex Mobile = new(@"^(0[5-7]\d{8}|\+213[5-7]\d{8})$", RegexOptions.CultureInvariant);
    private static readonly Regex Telephone = new(@"^(0[5-7]\d{8}|\+213[5-7]\d{8}|0[2-4]\d{7}|\+213[2-4]\d{7})$", RegexOptions.CultureInvariant);
    private static readonly Regex Email = new(@"^[^@\s]+@[^@\s]+\.[^@\s]+$", RegexOptions.CultureInvariant);

    private static string Normaliser(string t) => new(t.Where(c => char.IsAsciiDigit(c) || c == '+').ToArray());

    /// <summary>Mobile algérien : seul un mobile reçoit un SMS.</summary>
    public static bool EstMobile(string? t) => t is not null && Mobile.IsMatch(Normaliser(t));

    /// <summary>Numéro qu'on peut appeler : mobile ou fixe.</summary>
    public static bool EstTelephone(string? t) => t is not null && Telephone.IsMatch(Normaliser(t));

    public static bool EstEmail(string? e) => e is not null && e.Trim() is { Length: > 0 and <= 254 } x && Email.IsMatch(x);
}
