namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Texte libre saisi dans une zone de texte du central (décision du titulaire du 2026-11-30, « zones de saisie ») : le texte reste en un
/// seul paragraphe. Chaque retour à la ligne (CR LF, CR ou LF, envoyés par une zone de texte sans script ou par un texte collé) devient
/// UNE espace avant l'envoi à la base, puis les espaces de début et de fin sont retirées. Indispensable pour la réponse du membre visé
/// par un vote : la base (script central 053) n'y réduit que les espaces et tabulations et refuse le retour chariot comme caractère de
/// contrôle ; pour les autres textes, la base remplaçait déjà les retours à la ligne, mais le motif d'une action sensible
/// (cloud_ecran_motif) compte sa longueur avant de les remplacer (CR LF compté 2 alors que le navigateur le compte 1).
/// </summary>
public static class TexteSaisi
{
    /// <summary>Texte sur une ligne (retours à la ligne remplacés chacun par une espace, bords retirés) ; null reste null.</summary>
    public static string? UnParagraphe(string? texte) =>
        texte?.Replace("\r\n", " ", StringComparison.Ordinal).Replace('\r', ' ').Replace('\n', ' ').Trim();

    /// <summary>
    /// Vrai si le texte n'a aucun caractère de contrôle (Cc) ni de mise en forme invisible (Cf : U+202E, espaces de largeur nulle…), paires de
    /// substitution comprises ; null compte comme vrai. Même règle que le service patient et le CHECK du script central 117 (audit 1e, point 5).
    /// </summary>
    public static bool SansInvisibles(string? texte) =>
        texte is null || !texte.EnumerateRunes().Any(r => System.Text.Rune.GetUnicodeCategory(r) is System.Globalization.UnicodeCategory.Control
            or System.Globalization.UnicodeCategory.Format);
}
