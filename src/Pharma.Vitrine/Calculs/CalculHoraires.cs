using Pharma.Shared.Vitrine;
using Pharma.Vitrine.Api;

namespace Pharma.Vitrine.Calculs;

/// <summary>
/// Statut d'ouverture calculé par la vitrine à l'heure d'Algérie (D8). Ordre des règles pour un jour donné : exception qui couvre le jour
/// (fermée, ou horaires particuliers) ⇒ jour férié si l'officine ferme les jours fériés ⇒ semaine type. Une garde en cours l'emporte sur
/// tout (« De garde jusqu'à … »). Une plage qui finit à minuit (1440) se prolonge par une plage qui commence à 0 le lendemain.
/// </summary>
public static class CalculHoraires
{
    public const string CodeOuverte = "ouverte";
    public const string CodeFermee = "fermee";
    public const string CodeDeGarde = "de_garde";
    public const string CodeFermeeExceptionnellement = "fermee_exceptionnellement";
    public const string CodeInconnu = "inconnu";

    /// <summary>Recherche de la prochaine ouverture : 8 jours au plus.</summary>
    private const int JoursRecherche = 8;

    internal enum MotifJour { Semaine, Exception, ExceptionFermee, FerieFerme }

    /// <summary>Plages effectives d'un jour local (paires début/fin en minutes, triées) et motif.</summary>
    internal static (IReadOnlyList<(int Debut, int Fin)> Plages, MotifJour Motif) PlagesDuJour(OfficineVitrineV1 o, IReadOnlySet<DateOnly> feries, DateOnly jour)
    {
        var exception = o.Exceptions.FirstOrDefault(e => e.Du <= jour && jour <= e.Au);
        if (exception is not null)
            return exception.Nature == FormatVitrineV1.NatureFermee
                ? ([], MotifJour.ExceptionFermee)
                : (Paires(exception.Plages), MotifJour.Exception);
        if (o.Feries == FormatVitrineV1.FeriesFerme && feries.Contains(jour)) return ([], MotifJour.FerieFerme);
        var iso = HeureLocale.JourIso(jour);
        var semaine = o.Semaine.FirstOrDefault(j => j.Jour == iso);
        return (semaine is null ? [] : Paires(semaine.Plages), MotifJour.Semaine);
    }

    private static List<(int, int)> Paires(IReadOnlyList<IReadOnlyList<int>> plages) =>
        plages.Where(p => p.Count == 2).Select(p => (p[0], p[1])).OrderBy(p => p.Item1).ToList();

    /// <summary>Statut à l'instant donné ; gardes : celles de cette officine (toutes dates).</summary>
    public static StatutOuvertureDto Statut(OfficineVitrineV1 o, IReadOnlySet<DateOnly> feries, IEnumerable<GardeVitrineV1> gardes,
        DateTimeOffset maintenant, HeureLocale heure, string langue)
    {
        var local = heure.Local(maintenant);
        var calculeLe = local;
        var aujourdhui = DateOnly.FromDateTime(local.DateTime);

        var garde = gardes.Where(g => g.Debut <= maintenant && maintenant < g.Fin).MaxBy(g => g.Fin);
        if (garde is not null)
        {
            var fin = heure.Local(garde.Fin);
            var echeance = Textes.Echeance(aujourdhui, DateOnly.FromDateTime(fin.DateTime), fin.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), langue);
            return new StatutOuvertureDto(CodeDeGarde, Textes.DeGarde(echeance, langue), fin, null, calculeLe);
        }

        if (o.Semaine.Count == 0 && o.Exceptions.Count == 0)
            return new StatutOuvertureDto(CodeInconnu, Textes.Inconnu(langue), null, null, calculeLe);

        var minute = local.Hour * 60 + local.Minute;
        var (plages, motif) = PlagesDuJour(o, feries, aujourdhui);
        foreach (var (debut, fin) in plages)
        {
            if (debut > minute || minute >= fin) continue;
            var (jourFin, minuteFin) = FinChainee(o, feries, aujourdhui, fin);
            var jusqua = heure.Instant(jourFin, minuteFin);
            var echeance = Libelle(aujourdhui, jusqua, langue);
            return new StatutOuvertureDto(CodeOuverte, Textes.Ouverte(echeance, langue), jusqua, null, calculeLe);
        }

        var prochaine = ProchaineOuverture(o, feries, aujourdhui, minute, heure);
        var code = motif is MotifJour.ExceptionFermee or MotifJour.FerieFerme ? CodeFermeeExceptionnellement : CodeFermee;
        var motifTexte = motif switch { MotifJour.ExceptionFermee => "exception", MotifJour.FerieFerme => "ferie", _ => "" };
        var libelle = Textes.Fermee(prochaine is { } p ? Libelle(aujourdhui, p, langue) : null, motifTexte, langue);
        return new StatutOuvertureDto(code, libelle, null, prochaine, calculeLe);
    }

    /// <summary>Vrai si l'officine est ouverte ou de garde à l'instant (filtre « ouvertes=true »).</summary>
    public static bool OuverteOuDeGarde(StatutOuvertureDto s) => s.Code is CodeOuverte or CodeDeGarde;

    private static string Libelle(DateOnly aujourdhui, DateTimeOffset instantLocal, string langue)
    {
        // 24:00 s'affiche « demain à 00:00 » (instant du lendemain)
        var jour = DateOnly.FromDateTime(instantLocal.DateTime);
        return Textes.Echeance(aujourdhui, jour, instantLocal.ToString("HH:mm", System.Globalization.CultureInfo.InvariantCulture), langue);
    }

    /// <summary>Fin d'une plage, prolongée tant qu'elle finit à minuit et que le lendemain ouvre à 0 h (7 jours au plus).</summary>
    private static (DateOnly Jour, int Minute) FinChainee(OfficineVitrineV1 o, IReadOnlySet<DateOnly> feries, DateOnly jour, int fin)
    {
        for (var n = 0; n < 7 && fin == 1440; n++)
        {
            var suivant = jour.AddDays(1);
            var (plages, _) = PlagesDuJour(o, feries, suivant);
            var premiere = plages.FirstOrDefault(p => p.Debut == 0);
            if (premiere == default) break;
            jour = suivant;
            fin = premiere.Fin;
        }
        return (jour, fin);
    }

    private static DateTimeOffset? ProchaineOuverture(OfficineVitrineV1 o, IReadOnlySet<DateOnly> feries, DateOnly aujourdhui, int minute, HeureLocale heure)
    {
        for (var n = 0; n <= JoursRecherche; n++)
        {
            var jour = aujourdhui.AddDays(n);
            var (plages, _) = PlagesDuJour(o, feries, jour);
            foreach (var (debut, _) in plages)
                if (n > 0 || debut > minute) return heure.Instant(jour, debut);
        }
        return null;
    }

    /// <summary>Minutes en « HH:MM » (1440 ⇒ « 24:00 »).</summary>
    public static string Heure(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";
}
