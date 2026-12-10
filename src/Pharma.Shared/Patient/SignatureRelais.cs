using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using Pharma.Shared.Vitrine;

namespace Pharma.Shared.Patient;

/// <summary>
/// Clé publique de signature du central pour le relais patient : SubjectPublicKeyInfo d'une clé ECDSA P-256. Id : calculé
/// (16 premiers hexadécimaux du SHA-256 de la SPKI, comme pour la vitrine), jamais choisi.
/// </summary>
public sealed record ClePubliqueRelais(string Id, byte[] Spki, string Role)
{
    public static ClePubliqueRelais Depuis(string spkiBase64, string role)
    {
        var cle = ClePubliqueVitrine.Depuis(spkiBase64, role);
        return new ClePubliqueRelais(cle.Id, cle.Spki, role);
    }
}

/// <summary>
/// Signature des appels du relais (contrat « qarib-relais-v1 »). Le central signe, avec sa clé privée ECDSA P-256 (jamais en base ni dans
/// le dépôt), la chaîne canonique suivante (UTF-8, séparée par des sauts de ligne « \n », sans saut final) :
///   qarib-relais-v1 \n MÉTHODE \n CHEMIN \n NUMÉRO \n DATE \n SHA-256-hexadécimal-minuscules(corps)
/// CHEMIN : chemin de la requête sans paramètre (ex. /relais/v1/releve) ; NUMÉRO : entier du canal (« 0 » pour les lectures d'enveloppes) ;
/// DATE : secondes Unix UTC ; corps vide : SHA-256 de zéro octet. Signature : IEEE P1363 (r||s, 64 octets) en base64. Le service refuse une
/// date hors de la fenêtre (±5 minutes par défaut) : un appel capturé ne peut pas être rejoué plus tard.
/// </summary>
public static class SignatureRelais
{
    public const string Format = "qarib-relais-v1";
    public const string EnteteCle = "X-Qarib-Cle";
    public const string EnteteSignature = "X-Qarib-Signature";
    public const string EnteteNumero = "X-Qarib-Numero";
    public const string EnteteDate = "X-Qarib-Date";
    public const string EnteteIdempotence = "Idempotency-Key";

    public const string RouteReleve = "/relais/v1/releve";
    public const string RouteEvenements = "/relais/v1/evenements";
    public const string RouteSante = "/sante";

    public const string CanalReleve = "releve";
    public const string CanalEvenements = "evenements";

    /// <summary>Préfixe des routes de téléchargement des enveloppes : /relais/v1/enveloppes/{ordonnance}/{ordre}/{n}.</summary>
    public const string PrefixeEnveloppes = "/relais/v1/enveloppes";

    public static string RouteEnveloppe(Guid ordonnanceId, int ordre, int n) =>
        string.Create(CultureInfo.InvariantCulture, $"{PrefixeEnveloppes}/{ordonnanceId:D}/{ordre}/{n}");

    /// <summary>Préfixe des routes de téléchargement de la pièce chiffrée d'une première demande (version légère, 1f) : /relais/v1/demandes/{demande}/{n}.</summary>
    public const string PrefixeDemandes = "/relais/v1/demandes";

    public static string RouteMorceauDemande(Guid demandeId, int n) =>
        string.Create(CultureInfo.InvariantCulture, $"{PrefixeDemandes}/{demandeId:D}/{n}");

    /// <summary>Empreinte SHA-256 en hexadécimal minuscule (valeur de l'en-tête Idempotency-Key).</summary>
    public static string Empreinte(ReadOnlySpan<byte> corps) => Convert.ToHexStringLower(SHA256.HashData(corps));

    public static byte[] Canonique(string methode, string chemin, long numero, long dateUnix, ReadOnlySpan<byte> corps) =>
        Encoding.UTF8.GetBytes(string.Create(CultureInfo.InvariantCulture,
            $"{Format}\n{methode.ToUpperInvariant()}\n{chemin}\n{numero}\n{dateUnix}\n{Empreinte(corps)}"));

    /// <summary>Signature (base64) de l'appel ; refuse une clé qui n'est pas P-256.</summary>
    public static string Signer(string methode, string chemin, long numero, long dateUnix, ReadOnlySpan<byte> corps, ECDsa clePrivee)
    {
        if (!SignatureInstantane.EstP256(clePrivee)) throw new CryptographicException("clé de signature refusée : ECDSA P-256 attendue");
        return Convert.ToBase64String(clePrivee.SignData(Canonique(methode, chemin, numero, dateUnix, corps), HashAlgorithmName.SHA256,
            DSASignatureFormat.IeeeP1363FixedFieldConcatenation));
    }

    /// <summary>Vrai si la signature est valide avec la clé désignée par son identifiant (en-tête X-Qarib-Cle). Clé inconnue ou signature invalide : faux.</summary>
    public static bool Verifier(string methode, string chemin, long numero, long dateUnix, ReadOnlySpan<byte> corps, string? cleId, string? signatureBase64,
        IEnumerable<ClePubliqueRelais> cles)
    {
        var cle = cles.FirstOrDefault(c => string.Equals(c.Id, cleId, StringComparison.Ordinal));
        if (cle is null || string.IsNullOrWhiteSpace(signatureBase64) || signatureBase64.Length > 200) return false;
        Span<byte> signature = stackalloc byte[150];
        if (!Convert.TryFromBase64String(signatureBase64.Trim(), signature, out var n) || n != 64) return false;
        try
        {
            using var ecdsa = ECDsa.Create();
            ecdsa.ImportSubjectPublicKeyInfo(cle.Spki, out _);
            if (!SignatureInstantane.EstP256(ecdsa)) return false;
            return ecdsa.VerifyData(Canonique(methode, chemin, numero, dateUnix, corps), signature[..n], HashAlgorithmName.SHA256,
                DSASignatureFormat.IeeeP1363FixedFieldConcatenation);
        }
        catch (CryptographicException)
        {
            return false;
        }
    }
}
