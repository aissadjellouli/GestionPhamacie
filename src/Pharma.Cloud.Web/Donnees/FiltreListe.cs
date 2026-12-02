namespace Pharma.Cloud.Web.Donnees;

/// <summary>
/// Filtres d'une liste des écrans du central (script central 089) : chaque valeur est facultative (null = pas de filtre). Les valeurs
/// viennent de l'adresse de la page (formulaire GET) ; la base ignore une valeur hors de ses listes fermées et borne le texte.
/// </summary>
public sealed record FiltreListe(string? Texte = null, string? Role = null, string? Etat = null, string? Resultat = null, DateOnly? Du = null, DateOnly? Au = null)
{
    /// <summary>Valeur gardée seulement si elle fait partie de la liste fermée (sinon null : pas de filtre).</summary>
    public static string? Parmi(string? valeur, params string[] permises) => valeur is not null && permises.Contains(valeur, StringComparer.Ordinal) ? valeur : null;

    /// <summary>Date « aaaa-mm-jj » du formulaire, ou null.</summary>
    public static DateOnly? Jour(string? valeur) =>
        DateOnly.TryParseExact(valeur, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var j) ? j : null;

    /// <summary>Texte de recherche nettoyé (espaces retirés, 60 caractères au plus), ou null si vide.</summary>
    public static string? Recherche(string? valeur) => string.IsNullOrWhiteSpace(valeur) ? null : valeur.Trim() is var t && t.Length > 60 ? t[..60] : valeur.Trim();

    /// <summary>Partie « filtres » de l'adresse d'une page (pagination qui garde les filtres) ; valeurs encodées.</summary>
    public string Adresse() => string.Join("&", new[]
    {
        Texte is null ? null : "texte=" + Uri.EscapeDataString(Texte), Role is null ? null : "role=" + Role, Etat is null ? null : "etat=" + Etat,
        Resultat is null ? null : "resultat=" + Resultat, Du is { } d ? "du=" + d.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null,
        Au is { } a ? "au=" + a.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) : null,
    }.Where(x => x is not null));
}
