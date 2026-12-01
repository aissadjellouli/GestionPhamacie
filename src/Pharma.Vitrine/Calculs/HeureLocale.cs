namespace Pharma.Vitrine.Calculs;

/// <summary>
/// Heure d'Algérie (D8 : le statut est calculé par la vitrine, jamais par le téléphone). Fuseau du système s'il est connu, sinon UTC+1
/// fixe (l'Algérie n'a pas d'heure d'été [À VÉRIFIER : constant]).
/// </summary>
public sealed class HeureLocale
{
    private readonly TimeZoneInfo fuseau;

    public HeureLocale(string idFuseau)
    {
        try { fuseau = TimeZoneInfo.FindSystemTimeZoneById(idFuseau); }
        catch (Exception e) when (e is TimeZoneNotFoundException or InvalidTimeZoneException)
        {
            fuseau = TimeZoneInfo.CreateCustomTimeZone("Algerie+01", TimeSpan.FromHours(1), "Algérie (UTC+1)", "Algérie (UTC+1)");
        }
    }

    public static HeureLocale Algerie { get; } = new(Pharma.Shared.Vitrine.FormatVitrineV1.FuseauAlgerie);

    /// <summary>Instant exprimé à l'heure locale (décalage +01:00).</summary>
    public DateTimeOffset Local(DateTimeOffset instant) => TimeZoneInfo.ConvertTime(instant, fuseau);

    public DateOnly Jour(DateTimeOffset instant) => DateOnly.FromDateTime(Local(instant).DateTime);

    /// <summary>Instant d'un jour local à une minute donnée (0 à 1440 ; 1440 = minuit du lendemain).</summary>
    public DateTimeOffset Instant(DateOnly jour, int minutes)
    {
        var dt = DateTime.SpecifyKind(jour.ToDateTime(TimeOnly.MinValue).AddMinutes(minutes), DateTimeKind.Unspecified);
        return new DateTimeOffset(dt, fuseau.GetUtcOffset(dt));
    }

    /// <summary>Jour ISO : 1 = lundi … 7 = dimanche.</summary>
    public static int JourIso(DateOnly jour) => jour.DayOfWeek == DayOfWeek.Sunday ? 7 : (int)jour.DayOfWeek;
}
