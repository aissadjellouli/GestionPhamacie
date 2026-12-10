using System.Buffers.Binary;

namespace Pharma.Cloud.Web.Codes;

/// <summary>
/// Version légère, sous-lot 1f : photo de l'agrément déchiffrée, nettoyée AVANT tout affichage, sans jamais décoder les pixels sur le serveur.
/// JPEG : segments APP0 à APP15 (JFIF et sa vignette, EXIF, XMP, ICC…) et COM retirés, rien gardé après la fin d'image (EOI). PNG : blocs critiques
/// seuls (IHDR, PLTE, IDAT, IEND), CRC de chaque bloc contrôlé, rien gardé après IEND. Dimensions lues dans l'en-tête (SOF, IHDR) : au plus
/// PixelsMax (audit 1e, point 6 : pas de bombe de décompression dans le navigateur de l'éditeur). Toute autre forme est refusée (null).
/// La page publique a déjà redessiné l'image ; ce nettoyage protège l'éditeur d'une page modifiée.
/// </summary>
public static class PieceSure
{
    public const int OctetsMax = 5 * 1024 * 1024;
    /// <summary>Largeur × hauteur maximales (40 Mpx), et jamais une dimension nulle.</summary>
    public const long PixelsMax = 40_000_000;

    private static bool DimensionsSures(long largeur, long hauteur) => largeur > 0 && hauteur > 0 && largeur * hauteur <= PixelsMax;
    private static readonly byte[] SignaturePng = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Image nettoyée et son type (image/jpeg ou image/png), ou null si l'image n'a pas une forme sûre.</summary>
    public static (byte[] Octets, string Type)? Nettoyer(ReadOnlySpan<byte> image)
    {
        if (image.Length is < 16 or > OctetsMax) return null;
        if (image[0] == 0xFF && image[1] == 0xD8) return Jpeg(image) is { } j ? (j, "image/jpeg") : null;
        if (image[..8].SequenceEqual(SignaturePng)) return Png(image) is { } p ? (p, "image/png") : null;
        return null;
    }

    private static byte[]? Jpeg(ReadOnlySpan<byte> s)
    {
        using var sortie = new MemoryStream(s.Length);
        sortie.Write([0xFF, 0xD8]);
        var i = 2;
        var dimensions = false;
        while (true)
        {
            if (i + 4 > s.Length || s[i] != 0xFF) return null;
            var marqueur = s[i + 1];
            if (marqueur is 0xD8 or 0xD9 or (>= 0xD0 and <= 0xD7) or 0x01 or 0xFF) return null;   // SOI répété, EOI avant SOS, RST hors flux
            var longueur = BinaryPrimitives.ReadUInt16BigEndian(s.Slice(i + 2, 2));
            if (longueur < 2 || i + 2 + longueur > s.Length) return null;
            var segment = s.Slice(i, 2 + longueur);
            // SOF (C0-CF sauf DHT C4, JPG C8, DAC CC) : précision, hauteur, largeur ; un seul, avant les données
            if (marqueur is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
            {
                if (dimensions || longueur < 8 || !DimensionsSures(BinaryPrimitives.ReadUInt16BigEndian(s.Slice(i + 7, 2)), BinaryPrimitives.ReadUInt16BigEndian(s.Slice(i + 5, 2))))
                    return null;
                dimensions = true;
            }
            if (marqueur == 0xDA && !dimensions) return null;   // données sans dimensions connues : refusé
            var retire = marqueur is (>= 0xE0 and <= 0xEF) or 0xFE;
            if (!retire) sortie.Write(segment);
            i += 2 + longueur;
            if (marqueur != 0xDA) continue;
            // Données compressées après SOS : jusqu'au prochain marqueur qui n'est ni un octet bourré (FF 00) ni un RST (FF D0-D7)
            var debut = i;
            while (true)
            {
                if (i + 1 >= s.Length) return null;
                if (s[i] == 0xFF && s[i + 1] != 0x00 && s[i + 1] is not (>= 0xD0 and <= 0xD7)) break;
                i++;
            }
            sortie.Write(s[debut..i]);
            if (s[i + 1] == 0xD9)
            {
                sortie.Write([0xFF, 0xD9]);   // fin d'image : rien de ce qui suit n'est gardé
                return sortie.ToArray();
            }
            // JPEG progressif : autre segment (DHT, SOS…) après les données ; la boucle reprend
        }
    }

    private static byte[]? Png(ReadOnlySpan<byte> s)
    {
        using var sortie = new MemoryStream(s.Length);
        sortie.Write(SignaturePng);
        var i = 8;
        var premier = true;
        var idat = false;
        while (true)
        {
            if (i + 12 > s.Length) return null;
            var longueur = BinaryPrimitives.ReadUInt32BigEndian(s.Slice(i, 4));
            if (longueur > (uint)(s.Length - i - 12)) return null;
            var type = s.Slice(i + 4, 4);
            var donnees = s.Slice(i + 8, (int)longueur);
            var crc = BinaryPrimitives.ReadUInt32BigEndian(s.Slice(i + 8 + (int)longueur, 4));
            if (Crc32(s.Slice(i + 4, 4 + (int)longueur)) != crc) return null;
            var nom = System.Text.Encoding.ASCII.GetString(type);
            if (premier && (nom != "IHDR" || longueur != 13
                || !DimensionsSures(BinaryPrimitives.ReadUInt32BigEndian(donnees[..4]), BinaryPrimitives.ReadUInt32BigEndian(donnees.Slice(4, 4))))) return null;
            premier = false;
            if (nom is "IHDR" or "PLTE" or "IDAT" or "IEND")
            {
                sortie.Write(s.Slice(i, 12 + (int)longueur));
                if (nom == "IDAT") idat = true;
            }
            else if ((type[0] & 0x20) == 0) return null;   // bloc critique inconnu : forme refusée
            i += 12 + (int)longueur;
            if (nom == "IEND") return idat ? sortie.ToArray() : null;
        }
    }

    // CRC-32 du PNG (polynôme 0xEDB88320, ISO 3309), sans paquet ajouté
    private static readonly uint[] TableCrc = Enumerable.Range(0, 256).Select(n =>
    {
        var c = (uint)n;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    public static uint Crc32(ReadOnlySpan<byte> octets)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in octets) c = TableCrc[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
