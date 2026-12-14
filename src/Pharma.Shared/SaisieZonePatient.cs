namespace Pharma.Shared;

/// <summary>
/// Caisse, zone patient (lot « saisie du produit dans la zone patient », 2026-12-14) : les employés tapent ou scannent souvent le
/// produit dans la recherche du patient, juste au-dessus de la recherche du produit. Une saisie validée par Entrée (comme une
/// douchette) est renvoyée AUTOMATIQUEMENT à la zone produit seulement si elle a la forme d'un code produit qu'aucun patient ne peut
/// avoir :
///   - EAN-13 (exactement 13 chiffres) ou EAN-8 (exactement 8 chiffres) ;
///   - Data Matrix GS1 : préfixe d'identification « ]d2 », ou séparateur GS (U+001D), ou « 01 » + 14 chiffres (GTIN) suivi d'autres
///     données (plus de 16 caractères) ;
///   - QR du volet Chifa : champs séparés par « ; » (au moins 20 caractères, même seuil que la lecture du volet par la caisse).
/// Jamais renvoyé : le n° d'assuré (12 chiffres, avec ou sans suffixe « /NN », docs/chifa.md), 9 chiffres, un téléphone (10 chiffres),
/// tout texte avec une lettre hors des formes ci-dessus (nom, prénom).
/// </summary>
public static class SaisieZonePatient
{
    /// <summary>Séparateur GS des Data Matrix GS1 (FNC1 rendu par la douchette).</summary>
    public const char SeparateurGs = '\u001d';

    /// <summary>Longueur minimale d'un QR de volet Chifa (même seuil que la lecture du volet à la caisse).</summary>
    public const int LongueurMinVolet = 20;

    /// <summary>Message discret affiché dans la zone produit après un renvoi automatique.</summary>
    public const string MessageRenvoi = "Code produit déplacé dans la zone produit.";

    /// <summary>Vrai si la saisie validée dans la zone patient est un code produit (ou le QR d'un volet) à traiter dans la zone produit.</summary>
    public static bool EstCodeProduit(string? saisie)
    {
        if (string.IsNullOrEmpty(saisie)) return false;
        // Le séparateur GS est cherché avant de retirer les espaces autour (il ne doit jamais être pris pour un blanc)
        if (saisie.Contains(SeparateurGs)) return true;
        var s = saisie.Trim(' ', '\t', '\r', '\n');
        if (s.Length == 0) return false;
        if (s.StartsWith("]d2", StringComparison.Ordinal)) return true;
        if (s.Length > 16 && s.StartsWith("01", StringComparison.Ordinal) && ChiffresSeulement(s.AsSpan(2, 14))) return true;
        if (s.Contains(';') && s.Length >= LongueurMinVolet) return true;
        return (s.Length is 13 or 8) && ChiffresSeulement(s);
    }

    private static bool ChiffresSeulement(ReadOnlySpan<char> s)
    {
        foreach (var c in s) if (c is < '0' or > '9') return false;
        return s.Length > 0;
    }
}
