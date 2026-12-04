using System.Numerics;
using System.Security.Cryptography;

namespace Pharma.Patient.Ordonnances;

/// <summary>Résultat du contrôle de l'en-tête d'une enveloppe.</summary>
public enum ControleEntete { Ok, Courte, VersionInconnue, AutreCle, PointInvalide }

/// <summary>
/// Contrôles de FORME de l'enveloppe chiffrée v1 (procédé figé par docs/qarib-vecteurs-enveloppe-v1.json). Ce service n'a aucune clé :
/// il ne déchiffre jamais, il vérifie seulement ce qui se voit en clair dans l'en-tête de 90 octets : version 0x01, identifiant de la clé de
/// l'officine (8 octets), point éphémère valide de la courbe P-256 (65 octets). Disposition : octet 0 version ; 1 à 8 cle_id ; 9 à 73 clé
/// éphémère ; 74 à 89 sel ; 90 à 101 IV ; 102 et suivants chiffré + étiquette de 16 octets.
/// </summary>
public static class EnveloppeV1
{
    public const int TailleEntete = 90;
    public const int TailleMinimale = 119;
    private const int TailleCle = 65;

    private static readonly BigInteger P = BigInteger.Parse("0FFFFFFFF00000001000000000000000000000000FFFFFFFFFFFFFFFFFFFFFFFF", System.Globalization.NumberStyles.HexNumber);
    private static readonly BigInteger B = BigInteger.Parse("05AC635D8AA3A93E7B3EBBD55769886BC651D06B0CC53B0F63BCE3C3E27D2604B", System.Globalization.NumberStyles.HexNumber);

    /// <summary>Identifiant d'une clé publique : 16 premiers hexadécimaux (minuscules) du SHA-256 de son point non compressé de 65 octets.</summary>
    public static string CleId(ReadOnlySpan<byte> clePublique65) => Convert.ToHexStringLower(SHA256.HashData(clePublique65))[..16];

    /// <summary>Vrai si le point non compressé (0x04, X, Y) est sur la courbe P-256 : y² = x³ − 3x + b (mod p), coordonnées inférieures à p.</summary>
    public static bool PointValide(ReadOnlySpan<byte> point65)
    {
        if (point65.Length != TailleCle || point65[0] != 0x04) return false;
        var x = new BigInteger(point65.Slice(1, 32), isUnsigned: true, isBigEndian: true);
        var y = new BigInteger(point65.Slice(33, 32), isUnsigned: true, isBigEndian: true);
        if (x >= P || y >= P) return false;
        var gauche = BigInteger.ModPow(y, 2, P);
        var droite = ((BigInteger.ModPow(x, 3, P) - 3 * x + B) % P + P) % P;
        return gauche == droite;
    }

    /// <summary>Clé publique d'officine en base64url (87 caractères, 65 octets) : décodée et validée ; renvoie son identifiant.</summary>
    public static bool CleOfficineValide(string? base64Url, out string cleId)
    {
        cleId = "";
        if (string.IsNullOrEmpty(base64Url) || base64Url.Length != 87) return false;
        var b64 = base64Url.Replace('-', '+').Replace('_', '/') + "=";
        Span<byte> octets = stackalloc byte[68];
        if (!Convert.TryFromBase64String(b64, octets, out var n) || n != TailleCle) return false;
        if (!PointValide(octets[..n])) return false;
        cleId = CleId(octets[..n]);
        return true;
    }

    /// <summary>Contrôle l'en-tête (début du premier morceau) face à la clé de l'officine visée.</summary>
    public static ControleEntete Controler(ReadOnlySpan<byte> debut, string cleIdAttendu)
    {
        if (debut.Length < TailleEntete) return ControleEntete.Courte;
        if (debut[0] != 0x01) return ControleEntete.VersionInconnue;
        if (!string.Equals(Convert.ToHexStringLower(debut.Slice(1, 8)), cleIdAttendu, StringComparison.Ordinal)) return ControleEntete.AutreCle;
        return PointValide(debut.Slice(9, TailleCle)) ? ControleEntete.Ok : ControleEntete.PointInvalide;
    }
}
