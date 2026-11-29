using System.Globalization;

namespace Pharma.Domain.Achats;

/// <summary>Saison de vente réglée par le titulaire (table saison, script 191).</summary>
/// <param name="TypeDates">« fixe » (mois et jour de début et de fin) ou « mobile » (jour d'un événement hégirien + décalage, durée).</param>
public sealed record DefinitionSaison(
    string Code, string Libelle, string? Description, bool Actif, string TypeDates,
    int? DebutMois, int? DebutJour, int? FinMois, int? FinJour,
    string? Evenement, int? DecalageJours, int? DureeJours, int? AvanceJours, int Ordre = 0)
{
    public const string Fixe = "fixe";
    public const string Mobile = "mobile";
    public bool EstMobile => TypeDates == Mobile;
}

/// <summary>Une occurrence d'une saison : du <see cref="Debut"/> à la <see cref="Fin"/> (jours inclus).</summary>
/// <param name="Occurrence">Année du début (saison fixe) ou année hégirienne de l'événement (saison mobile) : clé d'une correction.</param>
/// <param name="Corrigee">Date de l'événement corrigée par le titulaire (annonce officielle) au lieu de la date calculée.</param>
/// <param name="EvenementCalcule">Jour calculé de l'événement (saison mobile), même corrigé : pour afficher l'écart.</param>
public sealed record FenetreSaison(string Code, DateOnly Debut, DateOnly Fin, int Occurrence, bool Corrigee, DateOnly? EvenementCalcule = null)
{
    public int Jours => Fin.DayNumber - Debut.DayNumber + 1;
    public bool Contient(DateOnly jour) => jour >= Debut && jour <= Fin;
}

/// <summary>
/// Dates des saisons. Saisons fixes : mois et jour réglés (un jour absent du mois, comme le 29 février, est ramené à son dernier jour ; une
/// fin avant le début passe à l'année suivante). Saisons mobiles : jour d'un événement du calendrier hégirien, calculé par
/// <see cref="UmAlQuraCalendar"/>, puis décalé et prolongé selon le réglage de la saison ; le titulaire peut corriger le jour de l'événement
/// selon l'annonce officielle de l'année.
/// <para>
/// Choix du calendrier : <see cref="UmAlQuraCalendar"/> repose sur la table officielle Umm al-Qura (observation de la lune), proche des
/// annonces ; <see cref="HijriCalendar"/> est arithmétique (cycle de 30 ans), sans lien avec l'observation, et s'écarte souvent d'un ou deux
/// jours. Aucun des deux ne suit l'annonce du ministère des Affaires religieuses d'Algérie (observation locale, souvent un jour après
/// Umm al-Qura) : d'où la correction manuelle. Umm al-Qura couvre les années 1318 à 1500 de l'hégire (1900 à 2077) ; au-delà, aucune date
/// n'est calculée (la saison mobile n'a alors pas de fenêtre, jamais une date inventée).
/// </para>
/// </summary>
public static class CalendrierSaisons
{
    public const string Ramadan = "ramadan";
    public const string AidAdha = "aid_adha";
    public const string Hadj = "hadj";

    /// <summary>Événements connus d'une saison mobile.</summary>
    public static readonly IReadOnlyList<string> Evenements = [Ramadan, AidAdha, Hadj];

    private static readonly UmAlQuraCalendar Calendrier = new();

    /// <summary>Libellé de l'événement, pour l'écran.</summary>
    public static string LibelleEvenement(string evenement) => evenement switch
    {
        Ramadan => "1er jour de Ramadan",
        AidAdha => "Aïd el-Adha (10 Dhou al-Hijja)",
        Hadj => "1er jour de Dhou al-Hijja (mois du hadj)",
        _ => evenement
    };

    private static (int Mois, int Jour) MoisEtJour(string evenement) => evenement switch
    {
        Ramadan => (9, 1),
        AidAdha => (12, 10),
        Hadj => (12, 1),
        _ => throw new ArgumentException($"Événement inconnu : {evenement}", nameof(evenement))
    };

    private static DateTime Borner(DateOnly jour)
    {
        var d = jour.ToDateTime(TimeOnly.MinValue);
        return d < Calendrier.MinSupportedDateTime ? Calendrier.MinSupportedDateTime
            : d > Calendrier.MaxSupportedDateTime ? Calendrier.MaxSupportedDateTime : d;
    }

    /// <summary>Année hégirienne (Umm al-Qura) du jour donné, ramené aux bornes du calendrier.</summary>
    public static int AnneeHegirienne(DateOnly jour) => Calendrier.GetYear(Borner(jour));

    /// <summary>Jour (calculé) d'un événement pour une année hégirienne ; null si le calendrier ne couvre pas cette année.</summary>
    public static DateOnly? JourEvenement(string evenement, int anneeHegirienne)
    {
        var (mois, jour) = MoisEtJour(evenement);
        try { return DateOnly.FromDateTime(Calendrier.ToDateTime(anneeHegirienne, mois, jour, 0, 0, 0, 0)); }
        catch (ArgumentOutOfRangeException) { return null; }
    }

    /// <summary>
    /// Occurrences de la saison qui touchent la période [du, au] (au moins un jour en commun), de la plus ancienne à la plus récente.
    /// <paramref name="corrections"/> : jour réel de l'événement par année hégirienne (saisons mobiles).
    /// </summary>
    public static IReadOnlyList<FenetreSaison> Fenetres(DefinitionSaison saison, DateOnly du, DateOnly au,
        IReadOnlyDictionary<int, DateOnly>? corrections = null)
    {
        var liste = new List<FenetreSaison>();
        if (saison.EstMobile)
        {
            if (saison.Evenement is null || saison.DecalageJours is null || saison.DureeJours is not > 0) return liste;
            var h0 = AnneeHegirienne(du) - 1;
            var h1 = AnneeHegirienne(au) + 1;
            for (var h = h0; h <= h1; h++)
            {
                var calcule = JourEvenement(saison.Evenement, h);
                if (calcule is null) continue;
                var corrige = corrections is not null && corrections.TryGetValue(h, out var c);
                var jour = corrige ? corrections![h] : calcule.Value;
                var debut = jour.AddDays(saison.DecalageJours.Value);
                var fin = debut.AddDays(saison.DureeJours.Value - 1);
                if (fin >= du && debut <= au) liste.Add(new FenetreSaison(saison.Code, debut, fin, h, corrige, calcule));
            }
        }
        else
        {
            if (saison.DebutMois is not { } dm || saison.DebutJour is not { } dj || saison.FinMois is not { } fm || saison.FinJour is not { } fj) return liste;
            for (var a = du.Year - 1; a <= au.Year; a++)
            {
                var debut = Jour(a, dm, dj);
                var anneeFin = (fm, fj).CompareTo((dm, dj)) < 0 ? a + 1 : a;
                if (anneeFin > 9999) continue;
                var fin = Jour(anneeFin, fm, fj);
                if (fin >= du && debut <= au) liste.Add(new FenetreSaison(saison.Code, debut, fin, a, false));
            }
        }
        return liste.OrderBy(f => f.Debut).ToList();
    }

    private static DateOnly Jour(int annee, int mois, int jour) => new(annee, mois, Math.Min(jour, DateTime.DaysInMonth(annee, mois)));
}
