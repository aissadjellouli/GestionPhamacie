using System.Security.Cryptography;

namespace Pharma.Shared.Vitrine;

/// <summary>Résultat de la vérification d'une signature d'instantané.</summary>
public enum VerificationSignature
{
    Valide,
    CleInconnue,
    SignatureInvalide,
}

/// <summary>
/// Clé publique de signature connue de la vitrine (plan P0 § 6.3) : SubjectPublicKeyInfo d'une clé ECDSA P-256. Id : identifiant de la
/// clé, toujours <see cref="SignatureInstantane.IdentifiantCle"/> (calculé, jamais choisi) ; Role : « principale » ou « secours ».
/// </summary>
public sealed record ClePubliqueVitrine(string Id, byte[] Spki, string Role)
{
    /// <summary>Lit une clé publique (SPKI en base64) ; refuse toute clé qui n'est pas ECDSA P-256.</summary>
    public static ClePubliqueVitrine Depuis(string spkiBase64, string role)
    {
        byte[] spki;
        try { spki = Convert.FromBase64String(spkiBase64.Trim()); }
        catch (FormatException e) { throw new CryptographicException("clé publique illisible (base64 attendu)", e); }
        using var ecdsa = ECDsa.Create();
        ecdsa.ImportSubjectPublicKeyInfo(spki, out var lus);
        if (lus != spki.Length || !SignatureInstantane.EstP256(ecdsa))
            throw new CryptographicException("clé publique refusée : ECDSA P-256 attendue");
        return new ClePubliqueVitrine(SignatureInstantane.IdentifiantCle(spki), spki, role);
    }
}

/// <summary>
/// Signature des instantanés « vitrine-v1 » (plan P0 § 6.1 et § 6.3) : ECDSA P-256 / SHA-256, format IEEE P1363 (r||s, 64 octets),
/// en base64, des octets JSON canoniques décompressés (<see cref="FormatVitrineV1.Serialiser"/>). Même procédé que l'activation de l'offre
/// et le manifeste de livraison. Le central signe avec sa clé privée (jamais en base ni dans le dépôt) ; la vitrine vérifie avec les deux
/// clés publiques qu'elle connaît (principale et secours).
/// </summary>
public static class SignatureInstantane
{
    public const string EnteteCle = "X-Vitrine-Cle";
    public const string EnteteSignature = "X-Vitrine-Signature";
    public const string EnteteNumero = "X-Vitrine-Numero";
    public const string EnteteIdempotence = "Idempotency-Key";
    public const string RouteIngestion = "/ingestion/v1/instantane";

    /// <summary>Signature en base64 (IEEE P1363) des octets donnés ; refuse une clé qui n'est pas P-256.</summary>
    public static string Signer(ReadOnlySpan<byte> contenu, ECDsa clePrivee)
    {
        if (!EstP256(clePrivee)) throw new CryptographicException("clé de signature refusée : ECDSA P-256 attendue");
        return Convert.ToBase64String(clePrivee.SignData(contenu, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    /// <summary>Identifiant d'une clé publique : 16 premiers caractères hexadécimaux (minuscules) du SHA-256 de sa SubjectPublicKeyInfo.</summary>
    public static string IdentifiantCle(ReadOnlySpan<byte> spki) => Convert.ToHexStringLower(SHA256.HashData(spki))[..16];

    /// <summary>Empreinte SHA-256 (hexadécimal minuscule) des octets décompressés : valeur de l'en-tête Idempotency-Key.</summary>
    public static string Empreinte(ReadOnlySpan<byte> contenu) => Convert.ToHexStringLower(SHA256.HashData(contenu));

    /// <summary>Vérifie la signature avec la clé désignée par son identifiant (en-tête X-Vitrine-Cle).</summary>
    public static VerificationSignature Verifier(ReadOnlySpan<byte> contenu, string? cleId, string? signatureBase64, IEnumerable<ClePubliqueVitrine> cles)
    {
        var cle = cles.FirstOrDefault(c => string.Equals(c.Id, cleId, StringComparison.Ordinal));
        if (cle is null) return VerificationSignature.CleInconnue;
        return VerifierAvec(contenu, signatureBase64, cle) ? VerificationSignature.Valide : VerificationSignature.SignatureInvalide;
    }

    /// <summary>Vrai si l'une des clés vérifie la signature (relecture des fichiers au démarrage : la clé n'y est pas notée).</summary>
    public static bool VerifierAvecUneDes(ReadOnlySpan<byte> contenu, string? signatureBase64, IEnumerable<ClePubliqueVitrine> cles)
    {
        foreach (var cle in cles)
            if (VerifierAvec(contenu, signatureBase64, cle)) return true;
        return false;
    }

    private static bool VerifierAvec(ReadOnlySpan<byte> contenu, string? signatureBase64, ClePubliqueVitrine cle)
    {
        if (string.IsNullOrWhiteSpace(signatureBase64) || signatureBase64.Length > 200) return false;
        Span<byte> signature = stackalloc byte[150];
        if (!Convert.TryFromBase64String(signatureBase64.Trim(), signature, out var n) || n != 64) return false;
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(cle.Spki, out _);
            if (!EstP256(ecdsa)) return false;
            return ecdsa.VerifyData(contenu, signature[..n], HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }

    internal static bool EstP256(ECDsa cle)
    {
        if (cle.KeySize != 256) return false;
        try
        {
            var courbe = cle.ExportParameters(false).Curve;
            if (!courbe.IsNamed) return false;
            return courbe.Oid.Value == "1.2.840.10045.3.1.7"
                   || courbe.Oid.FriendlyName is "nistP256" or "ECDSA_P256" or "secp256r1" or "prime256v1";
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
