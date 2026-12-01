namespace Pharma.Vitrine.Calculs;

/// <summary>
/// Libellés calculés en français, arabe et anglais (plan P0 § 5 : paramètre langue=fr|ar|en, défaut fr). Les noms d'officines et les
/// adresses ne sont jamais traduits ; les lieux en anglais gardent la forme française (Q18). Textes arabes à faire relire par un
/// arabophone avant l'ouverture (risque du § 12).
/// </summary>
public static class Textes
{
    public const string Fr = "fr";
    public const string Ar = "ar";
    public const string En = "en";

    public static bool LangueConnue(string langue) => langue is Fr or Ar or En;

    private static readonly string[] JoursFr = ["lundi", "mardi", "mercredi", "jeudi", "vendredi", "samedi", "dimanche"];
    private static readonly string[] JoursAr = ["الاثنين", "الثلاثاء", "الأربعاء", "الخميس", "الجمعة", "السبت", "الأحد"];
    private static readonly string[] JoursEn = ["Monday", "Tuesday", "Wednesday", "Thursday", "Friday", "Saturday", "Sunday"];

    /// <summary>Nom du jour ISO (1 = lundi … 7 = dimanche), avec majuscule initiale en français pour les titres.</summary>
    public static string Jour(int jourIso, string langue, bool titre = false)
    {
        var nom = langue switch { Ar => JoursAr[jourIso - 1], En => JoursEn[jourIso - 1], _ => JoursFr[jourIso - 1] };
        return titre && langue == Fr ? char.ToUpperInvariant(nom[0]) + nom[1..] : nom;
    }

    /// <summary>Échéance : « à 19:00 », « demain à 08:00 », « dimanche à 08:00 » (jour local de l'échéance comparé à celui de l'instant).</summary>
    public static string Echeance(DateOnly aujourdhui, DateOnly jour, string heure, string langue)
    {
        var ecart = jour.DayNumber - aujourdhui.DayNumber;
        return (langue, ecart) switch
        {
            (Ar, 0) => "على الساعة " + heure,
            (Ar, 1) => "غدا على الساعة " + heure,
            (Ar, _) => "يوم " + Jour(HeureLocale.JourIso(jour), Ar) + " على الساعة " + heure,
            (En, 0) => "at " + heure,
            (En, 1) => "tomorrow at " + heure,
            (En, _) => "on " + Jour(HeureLocale.JourIso(jour), En) + " at " + heure,
            (_, 0) => "à " + heure,
            (_, 1) => "demain à " + heure,
            _ => Jour(HeureLocale.JourIso(jour), Fr) + " à " + heure,
        };
    }

    public static string Ouverte(string echeance, string langue) => langue switch
    {
        Ar => "مفتوحة · تغلق " + echeance,
        En => "Open · closes " + echeance,
        _ => "Ouverte · ferme " + echeance,
    };

    public static string Fermee(string? echeance, string motif, string langue)
    {
        var debut = (langue, motif) switch
        {
            (Ar, "exception") => "مغلقة استثنائيا",
            (Ar, "ferie") => "مغلقة (يوم عطلة)",
            (Ar, _) => "مغلقة",
            (En, "exception") => "Exceptionally closed",
            (En, "ferie") => "Closed (public holiday)",
            (En, _) => "Closed",
            (_, "exception") => "Fermée exceptionnellement",
            (_, "ferie") => "Fermée (jour férié)",
            _ => "Fermée",
        };
        if (echeance is null) return debut;
        return debut + langue switch { Ar => " · تفتح ", En => " · opens ", _ => " · ouvre " } + echeance;
    }

    public static string DeGarde(string echeance, string langue) => langue switch
    {
        Ar => "مناوبة · إلى غاية " + echeance,
        En => "On duty until " + echeance.Replace("on ", "", StringComparison.Ordinal).Replace("at ", "", StringComparison.Ordinal),
        _ => "De garde jusqu'" + (echeance.StartsWith("à ", StringComparison.Ordinal) ? echeance : "à " + echeance.Replace(" à ", " ", StringComparison.Ordinal)),
    };

    public static string Inconnu(string langue) => langue switch
    {
        Ar => "ساعات العمل غير متوفرة",
        En => "Opening hours not provided",
        _ => "Horaires non renseignés",
    };
}
