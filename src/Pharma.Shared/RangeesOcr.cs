namespace Pharma.Shared;

/// <summary>Ligne lue par l'OCR du poste, avec sa place sur l'image (pixels de l'image lue).</summary>
public sealed record LigneOcr(string Texte, double X, double Y, double Largeur, double Hauteur)
{
    public double CentreY => Y + Hauteur / 2;
    public double Droite => X + Largeur;
}

/// <summary>
/// Remise en rangées du texte d'une ordonnance (2026-12-16). L'OCR de Windows rend une colonne après l'autre : sur une ordonnance en
/// deux colonnes, « QSP 3 mois » ou « 2 boîtes » (colonne de droite) arrivent après tous les médicaments (colonne de gauche). Les lignes
/// d'une même hauteur sont rassemblées en une rangée, de gauche à droite, et les rangées sont rendues de haut en bas.
/// </summary>
public static class RangeesOcr
{
    /// <summary>Deux lignes sont sur la même rangée quand leurs centres sont à moins de la moitié de la plus haute.</summary>
    private const double ToleranceRangee = 0.5;

    private const double PlafondHauteur = 1.5;

    /// <summary>
    /// Lignes d'une seconde lecture (image agrandie, coordonnées ramenées à celles de la première) ajoutées à la première quand elles
    /// ne recouvrent aucune de ses lignes : la seconde lecture complète (posologie mieux lue). Une ligne de la première est remplacée
    /// (2026-12-16 : « ICP » devenu « ICP 3'/J », « SOIR » devenu « ICP]) SOIR ») seulement par une ligne de la seconde qui la couvre
    /// entièrement, ne recouvre qu'elle et contient tout son texte, plus d'autres lettres ou chiffres ; sinon la première est gardée (elle lit
    /// mieux les noms : un nom mal relu, même plus long, ne la remplace jamais).
    /// </summary>
    public static IReadOnlyList<LigneOcr> Completer(IReadOnlyList<LigneOcr> premiere, IReadOnlyList<LigneOcr> seconde)
    {
        ArgumentNullException.ThrowIfNull(premiere);
        ArgumentNullException.ThrowIfNull(seconde);
        var gardees = premiere.Select(p => seconde
                .Where(s => Couvre(s, p) && Prolonge(s.Texte, p.Texte) && premiere.Count(autre => SeRecouvrent(autre, s)) == 1)
                .OrderByDescending(s => Signes(s.Texte).Length).FirstOrDefault() ?? p)
            .ToList();
        return gardees.Concat(seconde.Where(s => !premiere.Any(p => SeRecouvrent(p, s)))).ToList();
    }

    /// <summary>Textes des rangées, de haut en bas ; dans une rangée, les lignes de gauche à droite séparées par un espace.</summary>
    public static IReadOnlyList<string> Rangees(IReadOnlyList<LigneOcr> lignes)
    {
        ArgumentNullException.ThrowIfNull(lignes);
        var utiles = lignes.Where(l => !string.IsNullOrWhiteSpace(l.Texte)).OrderBy(l => l.CentreY).ToList();
        // Revue du 2026-12-16 (photo penchée) : une ligne n'est comparée qu'à la première de la rangée (pas de rapprochement en chaîne),
        // avec une hauteur plafonnée à 1,5 fois la hauteur médiane des lignes (une ligne inclinée a une boîte haute qui fusionnait les
        // rangées ; à 1 fois, la colonne de droite d'une photo un peu penchée quittait sa rangée)
        var mediane = utiles.Count == 0 ? 0 : utiles.Select(l => l.Hauteur).Order().ElementAt(utiles.Count / 2);
        var rangees = new List<List<LigneOcr>>();
        foreach (var l in utiles)
        {
            var derniere = rangees.LastOrDefault();
            if (derniere is not null && MemeRangee(derniere[0], l, PlafondHauteur * mediane)) derniere.Add(l);
            else rangees.Add([l]);
        }
        return rangees.Select(r => string.Join(' ', r.OrderBy(l => l.X).Select(l => l.Texte.Trim()))).ToList();
    }

    private static bool MemeRangee(LigneOcr a, LigneOcr b, double hauteurMax = double.MaxValue) =>
        Math.Abs(a.CentreY - b.CentreY) <= ToleranceRangee * Math.Min(Math.Max(a.Hauteur, b.Hauteur), hauteurMax);

    /// <summary>La ligne <paramref name="s"/> couvre toute la largeur de <paramref name="p"/>, sur la même rangée (marge : une hauteur de ligne).</summary>
    private static bool Couvre(LigneOcr s, LigneOcr p) =>
        MemeRangee(s, p) && s.X <= p.X + p.Hauteur && s.Droite >= p.Droite - p.Hauteur;

    private static string Signes(string texte) => new(texte.Where(char.IsLetterOrDigit).Select(char.ToUpperInvariant).ToArray());

    /// <summary>Le texte de la seconde lecture contient celui de la première (lettres et chiffres, sans la casse) et va plus loin.</summary>
    private static bool Prolonge(string seconde, string premiere)
    {
        var (s, p) = (Signes(seconde), Signes(premiere));
        return p.Length > 0 && s.Length > p.Length && s.Contains(p, StringComparison.Ordinal);
    }

    private static bool SeRecouvrent(LigneOcr a, LigneOcr b) =>
        MemeRangee(a, b) && a.X < b.Droite && b.X < a.Droite;
}
