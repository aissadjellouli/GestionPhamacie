using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pharma.Application.Livraison;

/// <summary>Un fichier livré : chemin relatif à la racine de la livraison (séparateur « / »), empreinte SHA-256 en hexadécimal minuscule, taille.</summary>
public sealed record FichierLivre(
    [property: JsonPropertyName("chemin")] string Chemin,
    [property: JsonPropertyName("sha256")] string Sha256,
    [property: JsonPropertyName("taille")] long Taille);

/// <summary>
/// Manifeste de livraison (lot S2 de la protection du code, décision du titulaire du 2026-11-29) : empreinte de chaque fichier livré (API,
/// poste, scripts), signé par une clé de l'éditeur DISTINCTE de celle des codes d'offre. Le fichier JSON est signé tel quel (octets),
/// la signature ECDSA P-256 / SHA-256 est rangée à côté (<see cref="NomSignature"/>, base64). Écrit par « Tracodex.Editeur signer-livraison » ;
/// vérifié au démarrage de l'API et par scripts\garde_script.ps1 (mêmes règles, mêmes octets).
/// </summary>
public sealed record ManifesteLivraison(
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("creeLeUtc")] DateTime CreeLeUtc,
    [property: JsonPropertyName("essai")] bool Essai,
    [property: JsonPropertyName("fichiers")] IReadOnlyList<FichierLivre> Fichiers)
{
    public const string NomManifeste = "manifeste-livraison.json";
    public const string NomSignature = "manifeste-livraison.sig";
    public const int VersionCourante = 1;

    private static readonly JsonSerializerOptions Options = new() { WriteIndented = true };

    public static byte[] Serialiser(ManifesteLivraison m) => JsonSerializer.SerializeToUtf8Bytes(m, Options);

    public static byte[] Signer(byte[] contenu, ECDsa clePrivee) =>
        clePrivee.SignData(contenu, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation);

    /// <summary>Lit le manifeste après avoir vérifié sa signature avec l'une des clés publiques (SubjectPublicKeyInfo). Sinon : <see cref="LivraisonInvalideException"/>.</summary>
    public static ManifesteLivraison Lire(byte[] contenu, byte[] signature, IEnumerable<byte[]> clesPubliques)
    {
        var ok = false;
        foreach (var cle in clesPubliques)
        {
            try
            {
                using var ecdsa = ECDsa.Create();
                ecdsa.ImportSubjectPublicKeyInfo(cle, out _);
                if (ecdsa.VerifyData(contenu, signature, HashAlgorithmName.SHA256, DSASignatureFormat.IeeeP1363FixedFieldConcatenation)) { ok = true; break; }
            }
            catch (CryptographicException) { /* clé ou signature illisible : clé suivante */ }
        }
        if (!ok) throw new LivraisonInvalideException("la signature du manifeste de livraison n'est pas celle de l'éditeur (manifeste modifié ou signé par une autre clé).");
        ManifesteLivraison? m;
        try { m = JsonSerializer.Deserialize<ManifesteLivraison>(contenu, Options); }
        catch (JsonException e) { throw new LivraisonInvalideException("manifeste de livraison illisible : " + e.Message); }
        if (m is null || m.Version != VersionCourante || m.Fichiers is null) throw new LivraisonInvalideException("manifeste de livraison de version inconnue.");
        return m;
    }

    public static string Empreinte(Stream flux) => Convert.ToHexStringLower(SHA256.HashData(flux));

    /// <summary>Normalise un chemin relatif : séparateur « / », jamais de « .. » ni de chemin absolu.</summary>
    public static string Normaliser(string relatif) => relatif.Replace('\\', '/').TrimStart('/');
}

/// <summary>Livraison non conforme au manifeste signé.</summary>
public sealed class LivraisonInvalideException(string message) : Exception(message);

/// <summary>
/// Clés publiques des LIVRAISONS (paire dédiée, distincte de <see cref="Offre.CleEditeur"/> : la fuite de l'une n'atteint pas l'autre).
/// Générées par « Tracodex.Editeur generer-cle --dossier … » ; les clés privées ne sont jamais dans le dépôt. Vide tant que le titulaire n'a pas
/// généré sa paire : aucune livraison ne peut alors être fabriquée. Aucune clé d'essai n'est écrite ici (clé de test : option d'essai de
/// scripts\mep\creer_livraison.ps1, jamais livrée).
/// </summary>
public static class CleLivraison
{
    /// <summary>Clé principale (SubjectPublicKeyInfo, base64).</summary>
    public const string PrincipaleBase64 = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEGB1BC6AQmi9F+9cGEpz2XaTa2mXwgHGPumdOHgoKRB8KfQjxoKpzxrXuPfJuO7bCrkbnA8kntRANRM4FSGyFhQ==";
    /// <summary>Clé de secours (autre fichier, autre mot de passe, rangée ailleurs).</summary>
    public const string SecoursBase64 = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEefrb+RAu/gJiZJlF6KEJG2SPqIrG+MVc9YTFYWp6Dd253ITtQp3EKGlCjW3dr7GmxP7BgeFIpiGw1dIWkihFRw==";

    public static IReadOnlyList<byte[]> Publiques =>
        new[] { PrincipaleBase64, SecoursBase64 }.Where(c => c.Length > 0).Select(Convert.FromBase64String).ToList();
}
