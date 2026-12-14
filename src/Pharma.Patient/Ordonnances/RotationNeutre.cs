using System.Globalization;
using System.Security.Cryptography;
using System.Text;

namespace Pharma.Patient.Ordonnances;

/// <summary>
/// Ordre neutre des officines d'une même commune (décision du titulaire du 2026-12-13) : aucun classement payé, aucune mise en avant, aucun ordre
/// alphabétique qui favoriserait toujours les mêmes. L'ordre suit l'empreinte MD5 de « identifiant:jour » (jour d'Algérie, UTC+1 sans heure d'été) :
/// le même pour tous les patients d'un même jour, différent le lendemain. Le même calcul est fait par la base (md5(id || ':' || jour)).
/// </summary>
public static class RotationNeutre
{
    private static readonly TimeSpan DecalageAlgerie = TimeSpan.FromHours(1);

    public static DateOnly JourAlgerie(DateTimeOffset instant) => DateOnly.FromDateTime(instant.ToOffset(DecalageAlgerie).DateTime);

    public static string Jour(DateOnly jour) => jour.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    /// <summary>Clé de tri d'une officine pour un jour (hexadécimal minuscule, comme md5() de PostgreSQL).</summary>
    public static string Cle(string officineId, DateOnly jour) =>
        Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(officineId + ":" + Jour(jour))));
}
