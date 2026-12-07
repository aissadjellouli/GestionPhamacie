using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Rapports;
using Pharma.Domain.Securite;

namespace Pharma.Application.Rapports;

/// <summary>
/// Ventes validées d'un caissier sur un poste pendant la période. Poste vide : vente sans session de caisse. Remises : réductions sur les
/// produits hors médicaments (automatiques comprises) ; Dons : dons partiels du reste à charge sur des médicaments.
/// </summary>
public sealed record ActiviteCaissierPoste(long EmployeId, string Employe, string Poste, int Ventes, int VentesRemise, decimal Remises, int VentesDon, decimal Dons);

/// <summary>Une ligne du rapport, par caissier (EmployeId renseigné) ou par poste (EmployeId null).</summary>
public sealed record LigneRemisesDons(string Libelle, long? EmployeId, int Ventes, int VentesRemise, decimal Remises, int VentesDon, decimal Dons);

/// <summary>ParCaissier : null si les noms sont réservés (appelant non titulaire). Total : toutes les ventes de la période.</summary>
public sealed record RapportRemisesDons(PeriodeRapport Periode, IReadOnlyList<LigneRemisesDons>? ParCaissier, IReadOnlyList<LigneRemisesDons> ParPoste,
    LigneRemisesDons Total, bool NomsReserves);

public sealed record CaissierPeriode(long Id, string Nom);

/// <summary>
/// Type : null (remise ou don), "remise" ou "don". EmployeId : seules les ventes de ce caissier sont lues ; le type, les montants, les achats et
/// la date rendus sont alors les siens (un patient n'est listé que si CE caissier lui a accordé le type demandé).
/// </summary>
public sealed record FiltreBeneficiaires(DateOnly Du, DateOnly Au, string? Type, long? EmployeId);

/// <summary>
/// Patient bénéficiaire d'au moins une remise ou un don pendant la période (bénéficiaire de la vente : la personne « Pour » si elle a une
/// fiche, sinon le patient de la vente). Ventes et Achats : toutes ses ventes validées de la période (celles du caissier choisi si le filtre
/// par caissier est posé). Caissiers : ceux qui lui ont accordé une
/// remise ou un don (null si les noms sont réservés). TypesRemises / TypesDons : catégories des produits réduits, jamais leurs noms.
/// </summary>
public sealed record PatientBeneficiaire(long PatientId, string Patient, bool Chronique, string? Lien, string? Organisme, int Ventes, decimal Achats,
    int VentesRemise, decimal Remises, int VentesDon, decimal Dons, DateTime Derniere, string? Caissiers, string? TypesRemises, string? TypesDons,
    int? Age = null);

public sealed record PageBeneficiaires(Page<PatientBeneficiaire> Page, IReadOnlyList<CaissierPeriode> Caissiers, bool NomsReserves, int VentesSansPatient);

public interface IRemisesDons
{
    /// <summary>Une ligne par caissier et par poste ayant au moins une vente validée pendant la période.</summary>
    Task<IReadOnlyList<ActiviteCaissierPoste>> ParCaissierEtPosteAsync(DateOnly du, DateOnly au, CancellationToken ct = default);
    /// <summary>Patients bénéficiaires, le plus récemment servi d'abord, paginés et filtrés par le serveur.</summary>
    Task<Page<PatientBeneficiaire>> BeneficiairesAsync(FiltreBeneficiaires filtre, DemandePage page, CancellationToken ct = default);
    /// <summary>Ventes validées de la période avec une remise ou un don, sans patient saisi (absentes de la liste des bénéficiaires).</summary>
    Task<int> VentesReduitesSansPatientAsync(DateOnly du, DateOnly au, CancellationToken ct = default);
}

/// <summary>
/// Remises et dons de la période par caissier et par poste (2026-12-07). Droit des rapports ; les noms des caissiers sont réservés au
/// titulaire : pour les autres, seule la répartition par poste est donnée.
/// </summary>
public sealed class ObtenirRemisesDons(IRemisesDons depot, IPermissionService droits)
{
    public const string SansSession = "Sans session de caisse";

    public async Task<RapportRemisesDons> ExecuterAsync(PeriodeRapport p, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.RapportsVentes, "consulter les rapports", ct);
        var titulaire = await droits.EstTitulaireAsync(utilisateurId, ct);
        var lignes = await depot.ParCaissierEtPosteAsync(p.Du, p.Au, ct);
        var parCaissier = lignes.GroupBy(l => (l.EmployeId, l.Employe)).Select(g => Somme(g.Key.Employe, g.Key.EmployeId, g))
            .OrderByDescending(l => l.Remises + l.Dons).ThenBy(l => l.Libelle, StringComparer.CurrentCulture).ToList();
        var parPoste = lignes.GroupBy(l => l.Poste).Select(g => Somme(g.Key.Length == 0 ? SansSession : g.Key, null, g))
            .OrderByDescending(l => l.Remises + l.Dons).ThenBy(l => l.Libelle, StringComparer.CurrentCulture).ToList();
        return new RapportRemisesDons(p, titulaire ? parCaissier : null, parPoste, Somme("Total", null, lignes), !titulaire);
    }

    private static LigneRemisesDons Somme(string libelle, long? employeId, IEnumerable<ActiviteCaissierPoste> l)
    {
        var liste = l as IReadOnlyCollection<ActiviteCaissierPoste> ?? l.ToList();
        return new(libelle, employeId, liste.Sum(x => x.Ventes), liste.Sum(x => x.VentesRemise), liste.Sum(x => x.Remises),
            liste.Sum(x => x.VentesDon), liste.Sum(x => x.Dons));
    }
}

/// <summary>
/// Patients bénéficiaires de remises ou de dons (2026-12-07) : liste nominative, donc droit des rapports ET droit de l'historique des
/// patients ; consultation inscrite au journal (chaque page lue, numéro de page noté), sans nom ni produit. Noms et filtre des caissiers : titulaire seul.
/// </summary>
public sealed class ListerBeneficiairesRemises(IRemisesDons depot, IPermissionService droits, IJournal journal)
{
    public const string ActionConsultation = "remises_dons_patients_consultes";

    public async Task<PageBeneficiaires> ExecuterAsync(PeriodeRapport p, string? type, long? employeId, DemandePage page, long utilisateurId,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.RapportsVentes, "consulter les rapports", ct);
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsHistorique, "voir les patients bénéficiaires de remises ou de dons", ct);
        type = type?.Trim().ToLowerInvariant() switch
        {
            null or "" or "tous" => null,
            "remise" => "remise",
            "don" => "don",
            _ => throw new RegleMetierException("Type inconnu : remise, don ou tous.", "type")
        };
        var titulaire = await droits.EstTitulaireAsync(utilisateurId, ct);
        if (!titulaire) employeId = null;

        var resultat = await depot.BeneficiairesAsync(new FiltreBeneficiaires(p.Du, p.Au, type, employeId), page, ct);
        if (!titulaire)
            resultat = new Page<PatientBeneficiaire>(resultat.Lignes.Select(b => b with { Caissiers = null }).ToList(), resultat.Total, resultat.Numero, resultat.Taille);
        IReadOnlyList<CaissierPeriode> caissiers = !titulaire ? [] :
            (await depot.ParCaissierEtPosteAsync(p.Du, p.Au, ct)).Where(l => l.VentesRemise + l.VentesDon > 0)
                .Select(l => new CaissierPeriode(l.EmployeId, l.Employe)).Distinct().OrderBy(c => c.Nom, StringComparer.CurrentCulture).ToList();

        // Toute page lue est journalisée : aucune partie de la liste nominative ne se lit sans trace
        await journal.EcrireAsync(utilisateurId, ActionConsultation, null, null, new Dictionary<string, object?>
        {
            ["du"] = p.Du.ToString("yyyy-MM-dd"), ["au"] = p.Au.ToString("yyyy-MM-dd"), ["type"] = type ?? "tous", ["patients"] = resultat.Total,
            ["page"] = resultat.Numero
        }, Permissions.PatientsHistorique, ct);
        return new PageBeneficiaires(resultat, caissiers, !titulaire, await depot.VentesReduitesSansPatientAsync(p.Du, p.Au, ct));
    }
}
