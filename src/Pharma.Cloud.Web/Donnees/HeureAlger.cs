using System.Globalization;

namespace Pharma.Cloud.Web.Donnees;

/// <summary>
/// Heure d'Algérie (Africa/Algiers, UTC+1 toute l'année) pour les gardes : les écrans du central n'ont pas le fuseau de l'officine, une garde
/// de nuit s'écrit et se lit à l'heure d'Algérie quelle que soit l'heure du serveur qui l'affiche.
/// </summary>
public static class HeureAlger
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");
    private static readonly TimeZoneInfo Zone = Charger();

    private static TimeZoneInfo Charger()
    {
        try { return TimeZoneInfo.FindSystemTimeZoneById("Africa/Algiers"); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            return TimeZoneInfo.CreateCustomTimeZone("Africa/Algiers", TimeSpan.FromHours(1), "Algérie", "Algérie");
        }
    }

    /// <summary>Instant (UTC ou avec décalage) converti à l'heure d'Algérie ; heure sans fuseau lue comme UTC.</summary>
    public static DateTime Convertir(object? valeur) => valeur switch
    {
        DateTimeOffset o => TimeZoneInfo.ConvertTime(o, Zone).DateTime,
        DateTime d => TimeZoneInfo.ConvertTimeFromUtc(DateTime.SpecifyKind(d.Kind == DateTimeKind.Local ? d.ToUniversalTime() : d, DateTimeKind.Utc), Zone),
        _ => default,
    };

    /// <summary>« 04/12/2026 20:00 » à l'heure d'Algérie ; « — » si la valeur manque.</summary>
    public static string Texte(object? valeur) => valeur is DateTime or DateTimeOffset ? Convertir(valeur).ToString("dd/MM/yyyy HH:mm", Fr) : "—";

    /// <summary>Jour d'Algérie à l'instant donné (UTC).</summary>
    public static DateOnly Aujourdhui(DateTimeOffset maintenant) => DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(maintenant, Zone).DateTime);
}
