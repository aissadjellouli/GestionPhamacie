using System.Text;
using Net.Codecrete.QrCodeGenerator;

namespace Pharma.Shared.Qr;

/// <summary>
/// Code QR de Tracodex Qarib (affiches et tickets de caisse), généré localement par la bibliothèque libre Net.Codecrete.QrCodeGenerator
/// (MIT, sans dépendance) : aucun service en ligne, aucune donnée ne sort de la machine. Correction d'erreurs « moyenne » (15 %), marge
/// silencieuse de 4 modules exigée par la norme, ajoutée par l'appelant (ou par <see cref="Svg"/>).
/// </summary>
public static class CodeQr
{
    /// <summary>Marge silencieuse prévue par la norme, en modules.</summary>
    public const int Marge = 4;

    /// <summary>Longueur maximale du texte encodé : au-delà, le code serait trop dense pour un petit ticket.</summary>
    public const int LongueurMax = 300;

    private static QrCode Encoder(string texte)
    {
        if (string.IsNullOrEmpty(texte) || texte.Length > LongueurMax) throw new ArgumentException("Texte du code QR vide ou trop long.", nameof(texte));
        return QrCode.EncodeText(texte, QrCode.Ecc.Medium);
    }

    /// <summary>Modules du code (vrai = sombre), SANS marge : [ligne, colonne].</summary>
    public static bool[,] Modules(string texte)
    {
        var qr = Encoder(texte);
        var m = new bool[qr.Size, qr.Size];
        for (var y = 0; y < qr.Size; y++)
            for (var x = 0; x < qr.Size; x++) m[y, x] = qr.GetModule(x, y);
        return m;
    }

    /// <summary>
    /// Image SVG autonome, à fond blanc (marge silencieuse comprise), noir sur blanc quel que soit le thème ; <paramref name="couleur"/> :
    /// couleur des modules (noir par défaut).
    /// </summary>
    public static string Svg(string texte, string couleur = "#000000")
    {
        var m = Modules(texte);
        var n = m.GetLength(0);
        var t = n + 2 * Marge;
        var chemin = new StringBuilder();
        for (var y = 0; y < n; y++)
        {
            var x = 0;
            while (x < n)
            {
                if (!m[y, x]) { x++; continue; }
                var debut = x;
                while (x < n && m[y, x]) x++;
                chemin.Append(System.Globalization.CultureInfo.InvariantCulture, $"M{debut + Marge},{y + Marge}h{x - debut}v1h-{x - debut}z");
            }
        }
        return $"<svg xmlns=\"http://www.w3.org/2000/svg\" viewBox=\"0 0 {t} {t}\" shape-rendering=\"crispEdges\" role=\"img\" aria-label=\"Code QR\">"
             + $"<rect width=\"{t}\" height=\"{t}\" fill=\"#ffffff\"/><path d=\"{chemin}\" fill=\"{couleur}\"/></svg>";
    }
}

/// <summary>
/// Adresse publique officielle de Tracodex Qarib et adresse encodée dans les codes QR : mêmes règles que Pharma.Domain.Vitrine.AdresseQarib
/// (Shared ne voit pas le domaine ; un test vérifie l'égalité des deux).
/// </summary>
public static class AdresseQarib
{
    public static bool Valide(string? adresse) =>
        adresse is { Length: >= 8 and <= 200 } a && a == a.Trim() && !a.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '<' or '>' or '"' or '?' or '#')
        && Uri.TryCreate(a, UriKind.Absolute, out var u) && u.Scheme == Uri.UriSchemeHttps && u.Host.Contains('.') && u.UserInfo.Length == 0;

    public static bool IdPublicValide(string? id) => id is { Length: 12 } && id.All(c => c is >= 'a' and <= 'z' or >= '2' and <= '7');

    public const string MarqueQr = "?via=qr";

    public static string Url(string adresseOfficielle, string? idPublic)
    {
        var racine = adresseOfficielle.TrimEnd('/');
        return IdPublicValide(idPublic) ? $"{racine}/#/officine/{idPublic}{MarqueQr}" : racine + "/";
    }
}
