namespace Pharma.Domain.Vitrine;

/// <summary>
/// Adresse publique officielle de Tracodex Qarib (réglée par l'éditeur au serveur central) et adresse encodée dans les codes QR (affiche, ticket
/// de caisse). Règles pures ; même code que Pharma.Shared.Qr.AdresseQarib (le domaine ne voit pas Shared : un test vérifie l'égalité).
/// La route de la fiche est celle de l'application patient (page unique, routes par « # ») : <c>/#/officine/&lt;identifiant public&gt;</c>.
/// </summary>
public static class AdresseQarib
{
    /// <summary>Adresse officielle valide : https, hôte avec un point, sans identifiants, espaces ni caractères de contrôle, 8 à 200 caractères.</summary>
    public static bool Valide(string? adresse) =>
        adresse is { Length: >= 8 and <= 200 } a && a == a.Trim() && !a.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '"' or '?' or '#')
        && Uri.TryCreate(a, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.Contains('.') && u.UserInfo.Length == 0;

    /// <summary>Identifiant public d'une officine : 12 caractères a-z et 2-7 (script central 080).</summary>
    public static bool IdPublicValide(string? id) => id is { Length: 12 } && id.All(c => c is >= 'a' and <= 'z' or >= '2' and <= '7');

    /// <summary>Marque « venu d'un QR » (affiche, ticket) : la fiche ouverte propose d'installer Qarib (décision du titulaire du 2026-12-09).</summary>
    public const string MarqueQr = "?via=qr";

    /// <summary>Fiche de l'officine sur Qarib (avec la marque du QR) si l'identifiant public est valide, sinon accueil de Qarib (barre finale).</summary>
    public static string Url(string adresseOfficielle, string? idPublic)
    {
        var racine = adresseOfficielle.TrimEnd('/');
        return IdPublicValide(idPublic) ? $"{racine}/#/officine/{idPublic}{MarqueQr}" : racine + "/";
    }
}
