using System.Security.Cryptography;
using System.Text;

namespace Pharma.Patient.Securite;

/// <summary>
/// Cryptographie du service patient. Deux clés de 32 octets, DIFFÉRENTES, fournies hors base et hors dépôt :
/// - clé de chiffrement : AES-256-GCM du téléphone (format : version 0x01, nonce 12 octets, étiquette 16 octets, texte chiffré ; le
///   compte est lié au chiffré par les données associées : un chiffré copié sur un autre compte ne se déchiffre pas) ;
/// - clé d'empreinte : HMAC-SHA-256 du téléphone normalisé (unicité et blocages) et du pseudonyme (séparation par préfixe de domaine).
/// Les jetons (session, activation) sont aléatoires de 256 ou 128 bits : leur empreinte SHA-256 suffit, sans clé.
/// </summary>
public sealed class CoffreCles
{
    private const byte VersionFormat = 1;
    private const int Nonce = 12;
    private const int Etiquette = 16;
    private readonly byte[] cleChiffrement;
    private readonly byte[] cleEmpreinte;

    private CoffreCles(byte[] chiffrement, byte[] empreinte) => (cleChiffrement, cleEmpreinte) = (chiffrement, empreinte);

    /// <summary>Clés en base64 (32 octets chacune, distinctes) ; refus avec un message sans la valeur de la clé.</summary>
    public static CoffreCles Depuis(string? chiffrementBase64, string? empreinteBase64)
    {
        var c = Decoder(chiffrementBase64, "clé de chiffrement");
        var e = Decoder(empreinteBase64, "clé d'empreinte");
        if (CryptographicOperations.FixedTimeEquals(c, e)) throw new OptionsInvalidesException("La clé de chiffrement et la clé d'empreinte doivent être différentes.");
        return new CoffreCles(c, e);
    }

    private static byte[] Decoder(string? base64, string nom)
    {
        if (string.IsNullOrWhiteSpace(base64)) throw new OptionsInvalidesException($"{nom} absente.");
        try
        {
            var octets = Convert.FromBase64String(base64.Trim());
            return octets.Length == 32 ? octets : throw new OptionsInvalidesException($"{nom} : 32 octets (base64) exigés.");
        }
        catch (FormatException)
        {
            throw new OptionsInvalidesException($"{nom} : base64 invalide.");
        }
    }

    /// <summary>Génère une clé aléatoire de 32 octets en base64 (installation, essais).</summary>
    public static string NouvelleCle() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public byte[] Chiffrer(string clair, Guid compteId)
    {
        var texte = Encoding.UTF8.GetBytes(clair);
        var sortie = new byte[1 + Nonce + Etiquette + texte.Length];
        sortie[0] = VersionFormat;
        var nonce = sortie.AsSpan(1, Nonce);
        RandomNumberGenerator.Fill(nonce);
        using var aes = new AesGcm(cleChiffrement, Etiquette);
        aes.Encrypt(nonce, texte, sortie.AsSpan(1 + Nonce + Etiquette), sortie.AsSpan(1 + Nonce, Etiquette), compteId.ToByteArray());
        return sortie;
    }

    public string Dechiffrer(byte[] chiffre, Guid compteId)
    {
        if (chiffre.Length < 1 + Nonce + Etiquette || chiffre[0] != VersionFormat) throw new CryptographicException("Format de chiffré inconnu.");
        var texte = new byte[chiffre.Length - 1 - Nonce - Etiquette];
        using var aes = new AesGcm(cleChiffrement, Etiquette);
        aes.Decrypt(chiffre.AsSpan(1, Nonce), chiffre.AsSpan(1 + Nonce + Etiquette), chiffre.AsSpan(1 + Nonce, Etiquette), texte, compteId.ToByteArray());
        return Encoding.UTF8.GetString(texte);
    }

    /// <summary>Empreinte du numéro (E.164) : unicité du compte et blocages.</summary>
    public byte[] EmpreinteTelephone(string e164) => HMACSHA256.HashData(cleEmpreinte, Encoding.UTF8.GetBytes("tel|" + e164));

    /// <summary>Pseudonyme du compte (32 hexadécimaux) : seul identifiant connu du central.</summary>
    public string Pseudonyme(Guid compteId) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(cleEmpreinte, Encoding.UTF8.GetBytes("pseudo|" + compteId.ToString("N"))))[..32];

    /// <summary>Jeton aléatoire (256 bits, base64 sans remplissage et sûr dans une URL).</summary>
    public static string NouveauJeton(int octets = 32) => Base64Url(RandomNumberGenerator.GetBytes(octets));

    public static byte[] HacherJeton(string jeton) => SHA256.HashData(Encoding.UTF8.GetBytes(jeton));

    private static string Base64Url(byte[] octets) => Convert.ToBase64String(octets).TrimEnd('=').Replace('+', '-').Replace('/', '_');
}

/// <summary>Réglages refusés au démarrage.</summary>
public sealed class OptionsInvalidesException(string message) : Exception(message);
