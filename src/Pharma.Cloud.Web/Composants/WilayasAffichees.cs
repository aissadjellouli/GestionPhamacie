namespace Pharma.Cloud.Web.Composants;

/// <summary>
/// Wilaya affichée avec son nom dans les écrans du central (décision du titulaire du 2026-12-04, script central 090) : « 16 · Alger » ;
/// une liste de codes (« 16, 25 ») devient « 16 · Alger, 25 · Constantine ». Un code absent du référentiel (ou référentiel non lu)
/// reste tel quel ; un texte qui n'est pas un code n'est jamais modifié.
/// </summary>
public static class WilayasAffichees
{
    public static string? Afficher(object? valeur, IReadOnlyDictionary<string, string> noms)
    {
        if (valeur is not string texte || string.IsNullOrWhiteSpace(texte)) return valeur?.ToString();
        var codes = texte.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries);
        return string.Join(", ", codes.Select(c => noms.TryGetValue(c, out var nom) ? $"{c} · {nom}" : c));
    }
}
