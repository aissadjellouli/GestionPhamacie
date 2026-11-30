namespace Pharma.Domain.Commun;

/// <summary>
/// Revue n° 106 (validé par le titulaire le 2026-11-30) : une seule règle pour l'adresse de la pharmacie (pharmacie.adresse), au poste, à
/// l'API, au central et en base : espaces retirés en début et fin, espaces (et retours à la ligne) répétés réduits à un seul, 1 à
/// <see cref="LongueurMax"/> caractères ; vide : aucune adresse. Même règle dans « Langue et pharmacie » et dans « Réseau d'officines ».
/// </summary>
public static class RegleAdressePharmacie
{
    public const int LongueurMax = 1000;

    /// <summary>Adresse mise en forme (null si vide) ; plus de <see cref="LongueurMax"/> caractères : refus sur le champ « adresse ».</summary>
    public static string? Normaliser(string? adresse)
    {
        if (string.IsNullOrWhiteSpace(adresse)) return null;
        var a = string.Join(" ", adresse.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        if (a.Length > LongueurMax)
            throw new RegleMetierException($"Adresse de la pharmacie : {LongueurMax} caractères au plus.", "adresse");
        return a;
    }
}
