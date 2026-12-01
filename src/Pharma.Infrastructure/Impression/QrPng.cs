using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;
using Net.Codecrete.QrCodeGenerator;

namespace Pharma.Infrastructure.Impression;

/// <summary>
/// Code QR en image PNG pour les documents PDF (ticket de caisse de Tracodex Qarib), généré localement par la bibliothèque libre
/// Net.Codecrete.QrCodeGenerator (MIT, sans dépendance). Mêmes réglages que Pharma.Shared.Qr.CodeQr (correction d'erreurs moyenne, marge de
/// 4 modules) ; l'infrastructure ne voit pas Shared.
/// </summary>
internal static class QrPng
{
    private const int Marge = 4;

    /// <summary>
    /// Image PNG (niveaux de gris 8 bits, noir sur blanc, marge silencieuse comprise) : <paramref name="echelle"/> pixels par module (1 à 20) ;
    /// pour les documents PDF. Encodeur minimal (zlib du cadre .NET), aucun autre composant.
    /// </summary>
    public static byte[] Creer(string texte, int echelle = 6)
    {
        echelle = Math.Clamp(echelle, 1, 20);
        var qr = QrCode.EncodeText(texte, QrCode.Ecc.Medium);
        var m = new bool[qr.Size, qr.Size];
        for (var yy = 0; yy < qr.Size; yy++)
            for (var xx = 0; xx < qr.Size; xx++) m[yy, xx] = qr.GetModule(xx, yy);
        var n = m.GetLength(0);
        var cote = (n + 2 * Marge) * echelle;
        var brut = new byte[(cote + 1) * cote];   // chaque ligne : octet de filtre (0) puis les pixels
        Array.Fill(brut, (byte)0xFF);
        for (var py = 0; py < cote; py++)
        {
            brut[py * (cote + 1)] = 0;
            var y = py / echelle - Marge;
            if (y < 0 || y >= n) continue;
            for (var px = 0; px < cote; px++)
            {
                var x = px / echelle - Marge;
                if (x >= 0 && x < n && m[y, x]) brut[py * (cote + 1) + 1 + px] = 0;
            }
        }
        using var sortie = new MemoryStream();
        sortie.Write([0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A]);
        var entete = new byte[13];
        BinaryPrimitives.WriteInt32BigEndian(entete.AsSpan(0, 4), cote);
        BinaryPrimitives.WriteInt32BigEndian(entete.AsSpan(4, 4), cote);
        entete[8] = 8;    // profondeur
        entete[9] = 0;    // niveaux de gris
        Bloc(sortie, "IHDR", entete);
        using (var zlib = new MemoryStream())
        {
            using (var z = new ZLibStream(zlib, CompressionLevel.Optimal, leaveOpen: true)) z.Write(brut);
            Bloc(sortie, "IDAT", zlib.ToArray());
        }
        Bloc(sortie, "IEND", []);
        return sortie.ToArray();
    }

    private static void Bloc(Stream sortie, string type, byte[] donnees)
    {
        var longueur = new byte[4];
        BinaryPrimitives.WriteInt32BigEndian(longueur, donnees.Length);
        sortie.Write(longueur);
        var corps = new byte[4 + donnees.Length];
        Encoding.ASCII.GetBytes(type, corps);
        donnees.CopyTo(corps, 4);
        sortie.Write(corps);
        var crc = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(crc, Crc32(corps));
        sortie.Write(crc);
    }

    private static readonly uint[] TableCrc = Enumerable.Range(0, 256).Select(i =>
    {
        var c = (uint)i;
        for (var k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
        return c;
    }).ToArray();

    private static uint Crc32(byte[] octets)
    {
        var c = 0xFFFFFFFFu;
        foreach (var b in octets) c = TableCrc[(c ^ b) & 0xFF] ^ (c >> 8);
        return c ^ 0xFFFFFFFFu;
    }
}
