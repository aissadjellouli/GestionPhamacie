using Pharma.Shared;

namespace Pharma.Desktop.Services;

/// <summary>Niveau des droits d'un rôle sur un module ; SurMesure : cases qui ne correspondent à aucun niveau.</summary>
public enum NiveauDroit { Rien, Regarder, Travailler, Tout, SurMesure }

/// <summary>
/// Droits par rôle en quatre niveaux (simplification S5, décision du titulaire du 2026-12-08, option « Raccourci ») : pour chaque module,
/// Rien / Regarder / Travailler / Tout est un raccourci qui coche les cases du module ; les cases restent la vérité (aucun changement
/// de la base). Regarder : les droits de consultation (codes en « .consulter », rapports.ventes, sync.suivre, patients.historique).
/// Travailler : Regarder et les droits non sensibles du module. Tout : tous les droits du module. Des cases qui ne correspondent à
/// aucun de ces ensembles : « Sur mesure » (détail des droits, mode expert). Les droits réglés par personne ne sont pas concernés.
/// </summary>
public static class NiveauxDroits
{
    /// <summary>Droits de consultation (niveau « Regarder ») hors des codes en « .consulter ».</summary>
    public static readonly IReadOnlySet<string> Consultation = new HashSet<string>(StringComparer.Ordinal)
        { "rapports.ventes", "sync.suivre", "patients.historique" };

    public static bool EstConsultation(PermissionAdminDto p) =>
        p.Code.EndsWith(".consulter", StringComparison.Ordinal) || Consultation.Contains(p.Code);

    /// <summary>Codes du module accordés par un niveau (Rien : aucun ; SurMesure : non défini, null).</summary>
    public static IReadOnlySet<string>? Codes(IEnumerable<PermissionAdminDto> module, NiveauDroit niveau)
    {
        var droits = module.Where(p => !p.ParPersonne).ToList();
        IEnumerable<PermissionAdminDto>? choisis = niveau switch
        {
            NiveauDroit.Rien => [],
            NiveauDroit.Regarder => droits.Where(EstConsultation),
            NiveauDroit.Travailler => droits.Where(p => EstConsultation(p) || !p.Sensible),
            NiveauDroit.Tout => droits,
            _ => null
        };
        return choisis?.Select(p => p.Code).ToHashSet(StringComparer.Ordinal);
    }

    /// <summary>Niveau correspondant aux cases cochées du module, parmi les niveaux possibles (<see cref="Possible"/>) ; sinon « Sur mesure ».</summary>
    public static NiveauDroit Niveau(IEnumerable<PermissionAdminDto> module, IReadOnlySet<string> accordes)
    {
        var droits = module.Where(p => !p.ParPersonne).ToList();
        var coches = droits.Select(p => p.Code).Where(accordes.Contains).ToHashSet(StringComparer.Ordinal);
        foreach (var n in new[] { NiveauDroit.Tout, NiveauDroit.Travailler, NiveauDroit.Regarder, NiveauDroit.Rien })
            if (Possible(droits, n) && coches.SetEquals(Codes(droits, n)!)) return n;
        return NiveauDroit.SurMesure;
    }

    /// <summary>
    /// Le niveau a-t-il un sens pour ce module ? Quand deux niveaux donnent les mêmes cases, un seul est proposé : Regarder plutôt que
    /// Travailler (aucun droit courant en plus de la consultation), Tout plutôt que Travailler ou Regarder (aucun droit sensible) ;
    /// Regarder sans droit de consultation n'existe pas (ce serait « Rien »).
    /// </summary>
    public static bool Possible(IEnumerable<PermissionAdminDto> module, NiveauDroit niveau)
    {
        var droits = module.Where(p => !p.ParPersonne).ToList();
        if (niveau is NiveauDroit.SurMesure) return false;
        if (niveau is NiveauDroit.Rien or NiveauDroit.Tout) return true;
        var codes = Codes(droits, niveau)!;
        if (codes.Count == 0 || Codes(droits, NiveauDroit.Tout)!.SetEquals(codes)) return false;
        return niveau == NiveauDroit.Regarder || !Codes(droits, NiveauDroit.Regarder)!.SetEquals(codes);
    }

    /// <summary>Applique un niveau : retire du rôle les droits du module, puis ajoute ceux du niveau ; les autres modules ne changent pas.</summary>
    public static void Appliquer(ISet<string> accordes, IEnumerable<PermissionAdminDto> module, NiveauDroit niveau)
    {
        var droits = module.Where(p => !p.ParPersonne).ToList();
        if (Codes(droits, niveau) is not { } codes) return;
        foreach (var p in droits) accordes.Remove(p.Code);
        foreach (var c in codes) accordes.Add(c);
    }

    public static string Libelle(NiveauDroit n) => n switch
    {
        NiveauDroit.Rien => "Rien",
        NiveauDroit.Regarder => "Regarder",
        NiveauDroit.Travailler => "Travailler",
        NiveauDroit.Tout => "Tout",
        _ => "Sur mesure"
    };

    public static string Aide(NiveauDroit n) => n switch
    {
        NiveauDroit.Rien => "Aucun droit dans cette partie",
        NiveauDroit.Regarder => "Consulter seulement",
        NiveauDroit.Travailler => "Consulter et faire le travail courant (sans les actions sensibles, marquées d’un cadenas)",
        NiveauDroit.Tout => "Tous les droits de cette partie, actions sensibles comprises",
        _ => "Cases choisies une à une : voir le détail des droits"
    };
}
