using System.Text.RegularExpressions;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Revue n° 65 : après une action d'un écran paginé (retirer, confirmer), retour sur la page d'origine (vue, dates, type, page) gardée par le
/// champ caché « retour » du formulaire (ChampCode), au lieu de la page 1 où la ligne choisie n'est plus. Seule une adresse locale de l'écran
/// attendu est acceptée (jamais une redirection ouverte) ; les paramètres d'état (erreur, ok, s, retirer, confirmer) en sont retirés.
/// </summary>
public static partial class RetourEcran
{
    [GeneratedRegex("[?&](?:retirer|confirmer|exclure|lever|decider|fenetre|erreur|ok|s)=[^&]*")]
    private static partial Regex ParametresEtat();

    /// <param name="retour">Valeur du champ caché « retour » (chemin et requête locaux).</param>
    /// <param name="chemin">Chemin de l'écran attendu (ex. « /gardes »).</param>
    /// <param name="defaut">Adresse de repli (avec au moins un paramètre, pour qu'on puisse ajouter « &amp;… »).</param>
    public static string Origine(string? retour, string chemin, string defaut)
    {
        if (string.IsNullOrEmpty(retour) || retour.Length > 500 || !retour.StartsWith(chemin + "?", StringComparison.Ordinal)
            || retour.Contains("//", StringComparison.Ordinal) || retour.Contains('\\') || retour.Any(char.IsControl)) return defaut;
        var propre = ParametresEtat().Replace(retour[chemin.Length..], "").TrimStart('?', '&');
        return propre.Length == 0 ? defaut : $"{chemin}?{propre}";
    }
}
