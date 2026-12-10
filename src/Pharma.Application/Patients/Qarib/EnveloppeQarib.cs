using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Pharma.Application.Patients.Qarib;

// ---- Tracodex Qarib, étape « Ordonnance et réservation » (lot L1) : enveloppe chiffrée de la photo d'ordonnance, format v1 ----
// Le téléphone du patient (WebCrypto) chiffre la photo POUR l'officine choisie ; seule la clé privée de l'officine (fichier protégé du PC serveur,
// jamais en base) la déchiffre, en mémoire, quand le pharmacien ouvre la demande. Le central ne voit jamais la photo en clair.
// Procédure complète et vecteurs de test communs avec la PWA : docs/qarib-vecteurs-enveloppe-v1.json.

/// <summary>Une page de l'ordonnance : type (1 = JPEG, 2 = PNG, 3 = WebP) et octets de l'image.</summary>
public sealed record PageOrdonnance(byte Type, byte[] Octets)
{
    public string TypeMime => Type switch { 1 => "image/jpeg", 2 => "image/png", _ => "image/webp" };
}

/// <summary>Contenu déchiffré : 1 à 4 pages.</summary>
public sealed record ContenuOrdonnance(IReadOnlyList<PageOrdonnance> Pages);

/// <summary>Enveloppe refusée (format, clé, altération). Le message ne dit jamais plus que la cause générale : aucun octet du contenu.</summary>
public sealed class EnveloppeInvalideException(string message) : Exception(message);

/// <summary>Enveloppe v1 : en-tête de 90 octets (version, identifiant de clé, clé éphémère du patient, sel), IV de 12 octets, chiffré AES-GCM et étiquette de 16 octets.</summary>
public static class EnveloppeQarib
{
    public const byte Version = 1;
    public const int TailleIdCle = 8, TaillePointP256 = 65, TailleSel = 16, TailleIv = 12, TailleEtiquette = 16;
    /// <summary>Version + identifiant de clé + clé éphémère + sel : les octets authentifiés par AES-GCM.</summary>
    public const int TailleEntete = 1 + TailleIdCle + TaillePointP256 + TailleSel;
    public const int TailleMin = TailleEntete + TailleIv + 1 + TailleEtiquette;
    public const int PagesMax = 4;
    public const int PageMaxOctets = 8 * 1024 * 1024;
    public const string Info = "qarib-ordonnance-v1";

    /// <summary>Identifiant d'une clé publique : 16 premiers caractères hexadécimaux du SHA-256 des 65 octets du point non compressé (même règle que la base, script 212).</summary>
    public static string IdentifiantCle(ReadOnlySpan<byte> pointNonCompresse) =>
        Convert.ToHexStringLower(SHA256.HashData(pointNonCompresse))[..(2 * TailleIdCle)];

    /// <summary>Clé publique en base64url sans remplissage (87 caractères) : forme stockée en base et publiée aux patients.</summary>
    public static string VersBase64Url(ReadOnlySpan<byte> octets) =>
        Convert.ToBase64String(octets).TrimEnd('=').Replace('+', '-').Replace('/', '_');

    public static byte[] DepuisBase64Url(string texte)
    {
        var s = texte.Replace('-', '+').Replace('_', '/');
        s = s.PadRight(s.Length + (4 - s.Length % 4) % 4, '=');
        return Convert.FromBase64String(s);
    }

    /// <summary>Identifiant de clé inscrit dans l'enveloppe (sans la déchiffrer) ; refusé si le format n'est pas celui de la version 1.</summary>
    public static string LireIdentifiantCle(ReadOnlySpan<byte> enveloppe)
    {
        if (enveloppe.Length < TailleMin) throw new EnveloppeInvalideException("Enveloppe trop courte.");
        if (enveloppe[0] != Version) throw new EnveloppeInvalideException("Version d'enveloppe inconnue.");
        return Convert.ToHexStringLower(enveloppe.Slice(1, TailleIdCle));
    }

    /// <summary>
    /// Déchiffre l'enveloppe avec la clé privée de l'officine. Toute altération (étiquette, chiffré, en-tête), clé qui n'est pas celle de
    /// l'enveloppe ou point éphémère hors de la courbe : <see cref="EnveloppeInvalideException"/>, jamais un contenu partiel.
    /// </summary>
    public static ContenuOrdonnance Dechiffrer(ReadOnlySpan<byte> enveloppe, ECDiffieHellman clePriveeOfficine) => Dechiffrer(enveloppe, clePriveeOfficine, Info);

    /// <summary>
    /// Même procédé avec une autre chaîne « info » de HKDF (domaine séparé : une enveloppe d'un usage ne s'ouvre jamais pour un autre).
    /// Version légère, sous-lot 1f : « tracodex-agrement-v1 » pour la photo de l'agrément, chiffrée pour la clé de l'éditeur.
    /// </summary>
    public static ContenuOrdonnance Dechiffrer(ReadOnlySpan<byte> enveloppe, ECDiffieHellman clePriveeOfficine, string info)
    {
        var idEnveloppe = LireIdentifiantCle(enveloppe);
        var pointOfficine = clePriveeOfficine.ExportParameters(false);
        var q = new byte[TaillePointP256];
        q[0] = 4;
        pointOfficine.Q.X!.CopyTo(q, 1);
        pointOfficine.Q.Y!.CopyTo(q, 33);
        if (IdentifiantCle(q) != idEnveloppe) throw new EnveloppeInvalideException("Enveloppe chiffrée pour une autre clé.");

        var entete = enveloppe[..TailleEntete];
        var ephemere = enveloppe.Slice(1 + TailleIdCle, TaillePointP256);
        var sel = enveloppe.Slice(1 + TailleIdCle + TaillePointP256, TailleSel);
        var iv = enveloppe.Slice(TailleEntete, TailleIv);
        var chiffreEtEtiquette = enveloppe[(TailleEntete + TailleIv)..];
        if (ephemere[0] != 4) throw new EnveloppeInvalideException("Clé éphémère invalide.");

        byte[] secret;
        try
        {
            using var pair = ECDiffieHellman.Create(new ECParameters
            {
                Curve = ECCurve.NamedCurves.nistP256,
                Q = new ECPoint { X = ephemere.Slice(1, 32).ToArray(), Y = ephemere.Slice(33, 32).ToArray() }
            });
            secret = clePriveeOfficine.DeriveRawSecretAgreement(pair.PublicKey);
        }
        // Point hors de la courbe : CryptographicException, ou PlatformNotSupportedException selon la plate-forme (Windows)
        catch (Exception e) when (e is CryptographicException or PlatformNotSupportedException or ArgumentException) { throw new EnveloppeInvalideException("Clé éphémère invalide."); }

        var infoOctets = new byte[info.Length + TailleIdCle];
        Encoding.ASCII.GetBytes(info, infoOctets);
        enveloppe.Slice(1, TailleIdCle).CopyTo(infoOctets.AsSpan(info.Length));
        var cleAes = HKDF.DeriveKey(HashAlgorithmName.SHA256, secret, 32, sel.ToArray(), infoOctets);
        CryptographicOperations.ZeroMemory(secret);

        var clair = new byte[chiffreEtEtiquette.Length - TailleEtiquette];
        try
        {
            using var aes = new AesGcm(cleAes, TailleEtiquette);
            aes.Decrypt(iv, chiffreEtEtiquette[..^TailleEtiquette], chiffreEtEtiquette[^TailleEtiquette..], clair, entete);
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(clair);
            throw new EnveloppeInvalideException("Enveloppe altérée ou illisible.");
        }
        finally { CryptographicOperations.ZeroMemory(cleAes); }
        return LireContenu(clair);
    }

    /// <summary>
    /// Contenu : un octet N (1 à 4 pages) puis, par page, un octet de type (1 JPEG, 2 PNG, 3 WebP), la longueur sur 4 octets (gros-boutiste)
    /// et les octets de l'image (8 Mo au plus). Aucun octet en trop.
    /// </summary>
    public static ContenuOrdonnance LireContenu(byte[] clair)
    {
        if (clair.Length < 1 || clair[0] is < 1 or > PagesMax) throw new EnveloppeInvalideException("Contenu invalide : nombre de pages.");
        var pages = new List<PageOrdonnance>();
        var position = 1;
        for (var i = 0; i < clair[0]; i++)
        {
            if (clair.Length - position < 5) throw new EnveloppeInvalideException("Contenu invalide : page tronquée.");
            var type = clair[position];
            if (type is < 1 or > 3) throw new EnveloppeInvalideException("Contenu invalide : type de page.");
            var longueur = BinaryPrimitives.ReadUInt32BigEndian(clair.AsSpan(position + 1, 4));
            position += 5;
            if (longueur == 0 || longueur > PageMaxOctets || longueur > clair.Length - position) throw new EnveloppeInvalideException("Contenu invalide : longueur de page.");
            pages.Add(new PageOrdonnance(type, clair.AsSpan(position, (int)longueur).ToArray()));
            position += (int)longueur;
        }
        if (position != clair.Length) throw new EnveloppeInvalideException("Contenu invalide : octets en trop.");
        return new ContenuOrdonnance(pages);
    }
}
