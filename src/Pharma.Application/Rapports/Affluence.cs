using Pharma.Application.Securite;
using Pharma.Domain.Rapports;
using Pharma.Domain.Securite;

namespace Pharma.Application.Rapports;

/// <summary>Ventes validées d'un jour pendant une heure (heure locale de l'officine, 0 à 23).</summary>
public sealed record VentesHeure(DateOnly Jour, int Heure, int Ventes);

/// <summary>
/// Un jour de la semaine (1 = lundi … 7 = dimanche). JoursComptes : jours de la période où il y a eu au moins une vente (diviseur de la
/// moyenne). Moyennes : ventes par heure d'un jour type, de l'heure de début à l'heure de fin de la grille. Pointe et creux : null sans vente ;
/// le creux est cherché entre la première et la dernière heure d'activité du jour, et n'existe que si elles couvrent au moins trois heures.
/// </summary>
public sealed record JourAffluence(int Jour, int JoursComptes, int Ventes, IReadOnlyList<decimal> Moyennes, int? HeurePointe, int? HeureCreuse);

/// <summary>
/// Grille jours de la semaine × heures ; Max : plus forte moyenne de la grille ; Ventes : total des ventes retenues.
/// Caissiers et Postes : ceux qui ont vendu pendant la période, pour les filtres ; Caissiers vide et NomsReserves vrai pour un appelant qui
/// n'est pas le titulaire (le filtre par caissier lui est alors ignoré).
/// </summary>
public sealed record Affluence(PeriodeRapport Periode, int HeureDebut, int HeureFin, IReadOnlyList<JourAffluence> Jours, decimal Max, int Ventes,
    IReadOnlyList<CaissierPeriode>? Caissiers = null, IReadOnlyList<string>? Postes = null, bool NomsReserves = false);

/// <summary>
/// Horaires d'affluence (2026-12-06) : nombre moyen de ventes encaissées par heure pour chaque jour de la semaine, sur la période des
/// rapports. Mesure le flux à la caisse (heure de l'encaissement), pas les entrées dans l'officine. Même droit que les rapports.
/// </summary>
public sealed class ObtenirAffluence(IRapports rapports, IRemisesDons activite, IPermissionService droits)
{
    /// <summary>En dessous, la plage d'activité d'un jour est trop courte pour désigner une heure creuse.</summary>
    public const int HeuresMinPourCreux = 3;

    /// <summary>employeId, poste : null pour toute l'officine. Le filtre par caissier (nominatif) est réservé au titulaire.</summary>
    public async Task<Affluence> ExecuterAsync(PeriodeRapport p, long? employeId, string? poste, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.RapportsVentes, "consulter les rapports", ct);
        var titulaire = await droits.EstTitulaireAsync(utilisateurId, ct);
        if (!titulaire) employeId = null;
        poste = string.IsNullOrWhiteSpace(poste) ? null : poste.Trim();
        var lignes = await activite.ParCaissierEtPosteAsync(p.Du, p.Au, ct);
        return Calculer(p, await rapports.VentesParHeureAsync(p.Du, p.Au, employeId, poste, ct)) with
        {
            Caissiers = !titulaire ? [] : lignes.Select(l => new CaissierPeriode(l.EmployeId, l.Employe)).Distinct()
                .OrderBy(c => c.Nom, StringComparer.CurrentCulture).ToList(),
            Postes = lignes.Select(l => l.Poste).Where(x => x.Length > 0).Distinct().Order(StringComparer.CurrentCulture).ToList(),
            NomsReserves = !titulaire
        };
    }

    public static Affluence Calculer(PeriodeRapport p, IReadOnlyList<VentesHeure> ventes)
    {
        var utiles = ventes.Where(v => v.Ventes > 0 && v.Heure is >= 0 and <= 23).ToList();
        if (utiles.Count == 0)
            return new Affluence(p, 0, 0, Enumerable.Range(1, 7).Select(j => new JourAffluence(j, 0, 0, [], null, null)).ToList(), 0, 0);

        var (debut, fin) = (utiles.Min(v => v.Heure), utiles.Max(v => v.Heure));
        var jours = new List<JourAffluence>(7);
        for (var jour = 1; jour <= 7; jour++)
        {
            var duJour = utiles.Where(v => JourSemaine(v.Jour) == jour).ToList();
            var comptes = duJour.Select(v => v.Jour).Distinct().Count();
            var moyennes = new decimal[fin - debut + 1];
            // Moyennes exactes : la pointe et le creux se comparent avant l'arrondi au dixième, qui ne sert qu'à l'affichage
            var exactes = new decimal[fin - debut + 1];
            if (comptes == 0) { jours.Add(new JourAffluence(jour, 0, 0, moyennes, null, null)); continue; }

            foreach (var h in duJour.GroupBy(v => v.Heure))
            {
                exactes[h.Key - debut] = (decimal)h.Sum(v => v.Ventes) / comptes;
                moyennes[h.Key - debut] = Math.Round(exactes[h.Key - debut], 1, MidpointRounding.AwayFromZero);
            }

            var (premiere, derniere) = (duJour.Min(v => v.Heure), duJour.Max(v => v.Heure));
            int pointe = premiere, creuse = premiere;
            for (var h = premiere; h <= derniere; h++)
            {
                if (exactes[h - debut] > exactes[pointe - debut]) pointe = h;
                if (exactes[h - debut] < exactes[creuse - debut]) creuse = h;
            }
            var aUnCreux = derniere - premiere + 1 >= HeuresMinPourCreux && exactes[creuse - debut] < exactes[pointe - debut];
            jours.Add(new JourAffluence(jour, comptes, duJour.Sum(v => v.Ventes), moyennes, pointe, aUnCreux ? creuse : null));
        }
        return new Affluence(p, debut, fin, jours, jours.Max(j => j.Moyennes.Max()), utiles.Sum(v => v.Ventes));
    }

    /// <summary>1 = lundi … 7 = dimanche.</summary>
    public static int JourSemaine(DateOnly jour) => ((int)jour.DayOfWeek + 6) % 7 + 1;
}
