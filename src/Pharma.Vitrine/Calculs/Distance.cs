using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;

namespace Pharma.Vitrine.Calculs;

/// <summary>Distance à vol d'oiseau entre deux centres (formule de haversine, rayon moyen de la Terre).</summary>
public static class Distance
{
    private const double RayonTerreKm = 6371.0088;

    public static double Km(double lat1, double lon1, double lat2, double lon2)
    {
        static double Rad(double d) => d * Math.PI / 180.0;
        var dLat = Rad(lat2 - lat1);
        var dLon = Rad(lon2 - lon1);
        var a = Math.Sin(dLat / 2) * Math.Sin(dLat / 2)
                + Math.Cos(Rad(lat1)) * Math.Cos(Rad(lat2)) * Math.Sin(dLon / 2) * Math.Sin(dLon / 2);
        return 2 * RayonTerreKm * Math.Asin(Math.Min(1, Math.Sqrt(a)));
    }

    /// <summary>Distance affichée : arrondie au kilomètre (précision « centre de commune »).</summary>
    public static double Arrondie(double km) => Math.Round(km, 0, MidpointRounding.AwayFromZero);
}

/// <summary>
/// Rotation quotidienne neutre (D11, Q9) : à distance égale, l'ordre suit une empreinte de l'identifiant et de la date locale ; il est
/// le même toute la journée (cache possible, liste stable) et change chaque jour, sans favoriser aucun nom.
/// </summary>
public static class Rotation
{
    public static ulong Cle(string identifiant, DateOnly jour) =>
        BinaryPrimitives.ReadUInt64BigEndian(SHA256.HashData(Encoding.UTF8.GetBytes(jour.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture) + "|" + identifiant)));
}
