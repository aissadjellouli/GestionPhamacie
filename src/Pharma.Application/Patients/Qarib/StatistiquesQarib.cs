using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Patients.Qarib;

// ---- Tracodex Qarib, statistiques du poste (chantier 2026-12-05-stats-qarib, lot 3) ----
// Source : journal patient_qarib_evenement (script 217, sans donnée du patient) pour l'entonnoir, les rejets et les annulations de réservation ;
// tables de vente pour les ventes Qarib et « autres ordonnances ». Droit « rapports.ventes » (pack Pilotage vérifié par la route) ; les noms d'employés
// (rejets, annulations) ne sont donnés qu'au titulaire.

public sealed record FiltreStatistiquesQarib(DateOnly Du, DateOnly Au, long? UtilisateurId, string Grain);

/// <summary>Événements du journal regroupés (type, motif, auteur, employé) sur la période.</summary>
public sealed record EvenementAgrege(string Evenement, string? Motif, string? Auteur, long? UtilisateurId, int Nombre, decimal MontantAnnonce);

/// <summary>Ventes d'une famille sur la période : ventes validées (nombre, total brut), annulées, tiers payant, retours (nombre, montant rendu), perte (boîtes rendues détruites à la valeur d'achat du lot).</summary>
public sealed record FamilleBrute(int Nombre, decimal VentesBrutes, int Annulees, int TiersPayant, int Retours, decimal MontantRendu, decimal Perte)
{
    public static readonly FamilleBrute Vide = new(0, 0, 0, 0, 0, 0, 0);
}

public sealed record PointBrut(DateOnly Debut, string Famille, int Nombre, decimal VentesBrutes);

public sealed record LectureStatistiquesQarib(DateOnly? DonneesDepuis, IReadOnlyList<EvenementAgrege> Evenements, IReadOnlyDictionary<long, string> Employes,
    FamilleBrute Qarib, FamilleBrute Autres, FamilleBrute Ensemble, IReadOnlyList<PointBrut> Points);

public sealed record CompteMotif(string Code, string Libelle, int Nombre);
public sealed record CompteEmploye(long UtilisateurId, string Nom, int Nombre);
public sealed record EntonnoirQarib(int Recues, int Conformes, int NonConformes, int Signalees, int Declinees, int Reservees, int Retirees, int Annulees, int Echues);
public sealed record ReservationsNonHonorees(int Annulees, int Echues, decimal MontantAnnonceNonVendu);
public sealed record VentesComparees(int Nombre, decimal ChiffreAffaires, decimal PanierMoyen, decimal PartCaPct, int Annulees, decimal TauxAnnulationPct,
    decimal PartTiersPayantPct, int Retours, decimal MontantRendu, decimal PerteDetruite);
public sealed record PointEvolution(DateOnly Debut, int Qarib, int AutresOrdonnances, decimal CaQarib, decimal CaAutres);

public sealed record StatistiquesQaribResultat(DateOnly Du, DateOnly Au, DateOnly? DonneesDepuis, bool AttributionPartielle, bool RejetsNominatifsMasques,
    EntonnoirQarib Entonnoir, ReservationsNonHonorees ReservationsNonHonorees, IReadOnlyList<CompteMotif> RejetsParMotif, IReadOnlyList<CompteEmploye> RejetsParEmploye,
    IReadOnlyList<CompteMotif> AnnulationsParAuteur, IReadOnlyList<CompteEmploye> AnnulationsParEmploye, VentesComparees Qarib, VentesComparees AutresOrdonnances,
    IReadOnlyList<PointEvolution> Evolution);

/// <summary>Ligne d'une liste détaillée (tuile cliquée) : jamais de pseudonyme, de prénom, de photo ni d'identifiant de dossier.</summary>
public sealed record LigneStatQarib(DateTime LeUtc, string Evenement, string? Motif, string? Auteur, string? Employe, string? VenteNumero, decimal? Montant);

public sealed record FiltreDetailQarib(string Indicateur, DateOnly Du, DateOnly Au, long? UtilisateurId, string? Motif, string? Auteur, string? Famille, bool NomsVisibles);

public interface IStatistiquesQaribDepot
{
    Task<LectureStatistiquesQarib> LireAsync(FiltreStatistiquesQarib filtre, bool avecNoms, CancellationToken ct = default);
    Task<Page<LigneStatQarib>> DetailAsync(FiltreDetailQarib filtre, DemandePage page, CancellationToken ct = default);
    /// <summary>patient_qarib_evenement_purger(lot) : nombre de lignes supprimées (événements de plus de 6 années civiles).</summary>
    Task<int> PurgerEvenementsAsync(int lot, CancellationToken ct = default);
}

public static class RegleStatistiquesQarib
{
    public const int PeriodeMaxJours = 366;
    public const string ActionFiltreEmploye = "filtrer les statistiques Tracodex Qarib par employé";
    public static readonly string[] Grains = ["semaine", "mois"];
    public static readonly string[] Indicateurs =
    [
        "recues", "conformes", "non_conformes", "signalees", "declinees", "reservees", "retirees", "annulees", "echues",
        "ventes_qarib", "ventes_autres", "ventes_annulees", "retours", "pertes"
    ];
    public static readonly string[] Familles = ["qarib", "autres"];

    /// <summary>Code explicite du filtre « motif » pour les événements sans motif (colonne nulle) : l'API le lit comme « motif absent », jamais comme « pas de filtre ».</summary>
    public const string MotifAbsent = "sans_motif";

    public static string LibelleMotif(string? evenement, string? motif) => (evenement, motif) switch
    {
        (_, null) => "Sans motif",
        ("non_conforme", "illisible") => "Illisible",
        ("non_conforme", "expiree") => "Ordonnance expirée",
        ("non_conforme", "incomplete") => "Incomplète",
        ("non_conforme", "psychotrope_sensible") => "Psychotrope ou sensible",
        ("non_conforme", "falsification") => "Falsification",
        ("declinee", "pas_de_pharmacien") => "Pas de pharmacien disponible",
        ("declinee", "fermeture") => "Pharmacie fermée",
        ("declinee", "surcharge") => "Surcharge",
        ("declinee", "autre") => "Autre raison",
        _ => motif
    };

    public static string LibelleAuteur(string code) => code switch
    {
        "patient" => "Patient",
        "employe" => "Employé de la pharmacie",
        "central" => "Serveur central",
        "signalement" => "Signalement de l'ordonnance",
        "compte_supprime" => "Compte patient supprimé",
        "echeance" => "Échéance (non retirée à temps)",
        _ => "Inconnu"
    };

    public static decimal Pct(decimal partie, decimal tout) => tout <= 0 ? 0 : Math.Round(partie * 100m / tout, 1, MidpointRounding.AwayFromZero);
    public static decimal Moyenne(decimal total, int nombre) => nombre <= 0 ? 0 : Math.Round(total / nombre, 2, MidpointRounding.AwayFromZero);

    /// <summary>Début du seau (lundi de la semaine, ou 1er du mois) qui contient ce jour.</summary>
    public static DateOnly DebutSeau(DateOnly jour, string grain) =>
        grain == "mois" ? new DateOnly(jour.Year, jour.Month, 1) : jour.AddDays(-(((int)jour.DayOfWeek + 6) % 7));

    public static DateOnly SeauSuivant(DateOnly debut, string grain) => grain == "mois" ? debut.AddMonths(1) : debut.AddDays(7);

    public static void ControlerPeriode(DateOnly du, DateOnly au)
    {
        if (au < du) throw new RegleMetierException("La date de fin est avant la date de début.", "au");
        if (au.DayNumber - du.DayNumber + 1 > PeriodeMaxJours) throw new RegleMetierException($"La période est de {PeriodeMaxJours} jours au plus.", "au");
    }
}

/// <summary>Statistiques Qarib du poste : entonnoir, rejets, annulations, ventes Qarib comparées aux autres ordonnances, évolution.</summary>
public sealed class ObtenirStatistiquesQarib(IStatistiquesQaribDepot depot, IPermissionService droits)
{
    public async Task<StatistiquesQaribResultat> ExecuterAsync(DateOnly du, DateOnly au, long? utilisateurId, string? grain, long appelantId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(appelantId, Permissions.RapportsVentes, "consulter les statistiques Tracodex Qarib", ct);
        // Filtre par employé : titulaire seul (sinon un autre appelant retrouverait par déduction les chiffres d'un collègue ; 403 clair)
        if (utilisateurId is not null) await droits.ExigerTitulaireAsync(appelantId, RegleStatistiquesQarib.ActionFiltreEmploye, ct);
        RegleStatistiquesQarib.ControlerPeriode(du, au);
        var g =string.IsNullOrWhiteSpace(grain) ? "semaine" : grain.Trim().ToLowerInvariant();
        if (!RegleStatistiquesQarib.Grains.Contains(g)) throw new RegleMetierException("Le regroupement est « semaine » ou « mois ».");
        var titulaire = await droits.EstTitulaireAsync(appelantId, ct);
        var l = await depot.LireAsync(new FiltreStatistiquesQarib(du, au, utilisateurId, g), titulaire, ct);

        int N(string evenement) => l.Evenements.Where(e => e.Evenement == evenement).Sum(e => e.Nombre);
        var entonnoir = new EntonnoirQarib(N("recue"), N("conforme"), N("non_conforme"), N("signalee"), N("declinee"), N("reservee"), N("retiree"), N("annulee"), N("echue"));
        var nonHonorees = new ReservationsNonHonorees(entonnoir.Annulees, entonnoir.Echues,
            l.Evenements.Where(e => e.Evenement is "annulee" or "echue").Sum(e => e.MontantAnnonce));

        var rejets = l.Evenements.Where(e => e.Evenement is "non_conforme" or "declinee")
            .GroupBy(e => (e.Evenement, e.Motif))
            .Select(x => new CompteMotif($"{x.Key.Evenement}:{x.Key.Motif ?? RegleStatistiquesQarib.MotifAbsent}", RegleStatistiquesQarib.LibelleMotif(x.Key.Evenement, x.Key.Motif), x.Sum(e => e.Nombre)))
            .OrderByDescending(c => c.Nombre).ThenBy(c => c.Code).ToList();
        var annulations = l.Evenements.Where(e => e.Evenement is "annulee" or "echue")
            .GroupBy(e => e.Evenement == "echue" ? "echeance" : e.Auteur ?? "inconnu")
            .Select(x => new CompteMotif(x.Key, RegleStatistiquesQarib.LibelleAuteur(x.Key), x.Sum(e => e.Nombre)))
            .OrderByDescending(c => c.Nombre).ThenBy(c => c.Code).ToList();

        // Noms d'employés : titulaire seul (le depot ne les lit d'ailleurs que pour lui)
        IReadOnlyList<CompteEmploye> ParEmploye(Func<EvenementAgrege, bool> choix) => !titulaire ? [] :
            l.Evenements.Where(e => e.UtilisateurId is not null && choix(e)).GroupBy(e => e.UtilisateurId!.Value)
                .Select(x => new CompteEmploye(x.Key, l.Employes.GetValueOrDefault(x.Key) ?? "Employé", x.Sum(e => e.Nombre)))
                .OrderByDescending(c => c.Nombre).ThenBy(c => c.Nom).ToList();

        var caQarib = l.Qarib.VentesBrutes - l.Qarib.MontantRendu;
        var caAutres = l.Autres.VentesBrutes - l.Autres.MontantRendu;
        var caTotal = l.Ensemble.VentesBrutes - l.Ensemble.MontantRendu;
        VentesComparees Famille(FamilleBrute f, decimal ca) => new(f.Nombre, ca, RegleStatistiquesQarib.Moyenne(f.VentesBrutes, f.Nombre), RegleStatistiquesQarib.Pct(ca, caTotal),
            f.Annulees, RegleStatistiquesQarib.Pct(f.Annulees, f.Nombre + f.Annulees), RegleStatistiquesQarib.Pct(f.TiersPayant, f.Nombre), f.Retours, f.MontantRendu, f.Perte);

        var evolution = new List<PointEvolution>();
        for (var d = RegleStatistiquesQarib.DebutSeau(du, g); d <= au; d = RegleStatistiquesQarib.SeauSuivant(d, g))
        {
            var q = l.Points.FirstOrDefault(p => p.Debut == d && p.Famille == "qarib");
            var a = l.Points.FirstOrDefault(p => p.Debut == d && p.Famille == "autres");
            evolution.Add(new PointEvolution(d, q?.Nombre ?? 0, a?.Nombre ?? 0, q?.VentesBrutes ?? 0, a?.VentesBrutes ?? 0));
        }

        return new StatistiquesQaribResultat(du, au, l.DonneesDepuis, utilisateurId is not null, !titulaire, entonnoir, nonHonorees, rejets,
            ParEmploye(e => e.Evenement is "non_conforme" or "declinee"), annulations, ParEmploye(e => e.Evenement == "annulee" && e.Auteur == "employe"),
            Famille(l.Qarib, caQarib), Famille(l.Autres, caAutres), evolution);
    }
}

/// <summary>Listes détaillées paginées derrière les tuiles de l'écran.</summary>
public sealed class ListerDetailStatistiquesQarib(IStatistiquesQaribDepot depot, IPermissionService droits)
{
    public async Task<Page<LigneStatQarib>> ExecuterAsync(string? indicateur, DateOnly du, DateOnly au, long? utilisateurId, string? motif, string? auteur, string? famille,
        int? page, int? taille, long appelantId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(appelantId, Permissions.RapportsVentes, "consulter les statistiques Tracodex Qarib", ct);
        if (utilisateurId is not null) await droits.ExigerTitulaireAsync(appelantId, RegleStatistiquesQarib.ActionFiltreEmploye, ct);
        RegleStatistiquesQarib.ControlerPeriode(du, au);
        var i =indicateur?.Trim().ToLowerInvariant();
        if (i is null || !RegleStatistiquesQarib.Indicateurs.Contains(i)) throw new RegleMetierException("Indicateur inconnu.");
        var f = string.IsNullOrWhiteSpace(famille) ? null : famille.Trim().ToLowerInvariant();
        if (f is not null && !RegleStatistiquesQarib.Familles.Contains(f)) throw new RegleMetierException("La famille est « qarib » ou « autres ».");
        var m = string.IsNullOrWhiteSpace(motif) ? null : motif.Trim();
        var a = string.IsNullOrWhiteSpace(auteur) ? null : auteur.Trim();
        // Filtres libres : codes courts de la liste fermée seulement (jamais un texte saisi)
        if (m is { Length: > 40 } || a is { Length: > 40 } || (m ?? "").Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '_')) || (a ?? "").Any(c => !(char.IsAsciiLetterOrDigit(c) || c == '_')))
            throw new RegleMetierException("Filtre invalide.", "motif");
        var titulaire = await droits.EstTitulaireAsync(appelantId, ct);
        return await depot.DetailAsync(new FiltreDetailQarib(i, du, au, utilisateurId, m, a, f, titulaire), DemandePage.Lire(page, taille), ct);
    }
}

/// <summary>Purge quotidienne du journal statistique : lots de 5 000, 20 passes au plus (100 000 lignes) ; sans effet si rien n'est échu.</summary>
public sealed class PurgerStatistiquesQarib(IStatistiquesQaribDepot depot)
{
    public const int Lot = 5000, PassesMax = 20;

    public async Task<int> ExecuterAsync(CancellationToken ct = default)
    {
        var total = 0;
        for (var passe = 0; passe < PassesMax; passe++)
        {
            ct.ThrowIfCancellationRequested();
            var n = await depot.PurgerEvenementsAsync(Lot, ct);
            total += n;
            if (n < Lot) break;
        }
        return total;
    }
}
