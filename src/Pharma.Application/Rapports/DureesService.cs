using Pharma.Application.Securite;
using Pharma.Domain.Rapports;
using Pharma.Domain.Securite;

namespace Pharma.Application.Rapports;

/// <summary>
/// Durées des ventes validées d'un caissier sur un poste (script 220). Mesurees : ventes dont le début est connu ; TotalSecondes : du premier
/// produit à l'encaissement, attente comprise ; AttenteSecondes : attente de ces mêmes ventes. VentesAttente et AttenteSecondesToutes :
/// toutes les ventes mises en attente, début connu ou non. Poste vide : vente sans session de caisse.
/// </summary>
public sealed record DureesCaissierPoste(long EmployeId, string Employe, string Poste, int Mesurees, long TotalSecondes, long AttenteSecondes,
    int VentesAttente, long AttenteSecondesToutes);

/// <summary>Ventes mises en attente pour un motif : libellé de la liste « attente » (ou le code s'il n'y est plus).</summary>
public sealed record DureesMotif(string Motif, int Ventes, long AttenteSecondes);

/// <summary>
/// Moyennes en secondes ; null quand rien n'est mesuré. MoyenneTotale : avec attente ; MoyenneSansAttente : attente retirée ;
/// MoyenneAttente : par vente mise en attente.
/// </summary>
public sealed record LigneDurees(string Libelle, long? EmployeId, int Mesurees, int? MoyenneTotale, int? MoyenneSansAttente, int VentesAttente, int? MoyenneAttente);

public sealed record LigneMotifAttente(string Motif, int Ventes, int MoyenneAttente);

/// <summary>ParCaissier : null si les noms sont réservés (appelant non titulaire).</summary>
public sealed record RapportDurees(PeriodeRapport Periode, IReadOnlyList<LigneDurees>? ParCaissier, IReadOnlyList<LigneDurees> ParPoste, LigneDurees Total,
    IReadOnlyList<LigneMotifAttente> ParMotif, bool NomsReserves);

public interface IDureesService
{
    Task<IReadOnlyList<DureesCaissierPoste>> ParCaissierEtPosteAsync(DateOnly du, DateOnly au, CancellationToken ct = default);
    Task<IReadOnlyList<DureesMotif>> ParMotifAsync(DateOnly du, DateOnly au, CancellationToken ct = default);
}

/// <summary>
/// Durées de service à la caisse (2026-12-07, script 220) : durée totale (avec attente), durée sans attente et durée d'attente, par caissier
/// (titulaire seul) et par poste, et attentes par motif. Droit des rapports.
/// </summary>
public sealed class ObtenirDureesService(IDureesService depot, IPermissionService droits)
{
    public async Task<RapportDurees> ExecuterAsync(PeriodeRapport p, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.RapportsVentes, "consulter les rapports", ct);
        var titulaire = await droits.EstTitulaireAsync(utilisateurId, ct);
        var lignes = await depot.ParCaissierEtPosteAsync(p.Du, p.Au, ct);
        var parCaissier = lignes.GroupBy(l => (l.EmployeId, l.Employe)).Select(g => Moyennes(g.Key.Employe, g.Key.EmployeId, g.ToList()))
            .Where(Utile).OrderBy(l => l.Libelle, StringComparer.CurrentCulture).ToList();
        var parPoste = lignes.GroupBy(l => l.Poste).Select(g => Moyennes(g.Key.Length == 0 ? ObtenirRemisesDons.SansSession : g.Key, null, g.ToList()))
            .Where(Utile).OrderBy(l => l.Libelle, StringComparer.CurrentCulture).ToList();
        var parMotif = (await depot.ParMotifAsync(p.Du, p.Au, ct)).Where(m => m.Ventes > 0)
            .Select(m => new LigneMotifAttente(m.Motif, m.Ventes, Moyenne(m.AttenteSecondes, m.Ventes)!.Value))
            .OrderByDescending(m => m.Ventes).ThenBy(m => m.Motif, StringComparer.CurrentCulture).ToList();
        return new RapportDurees(p, titulaire ? parCaissier : null, parPoste, Moyennes("Total", null, lignes), parMotif, !titulaire);
    }

    private static bool Utile(LigneDurees l) => l.Mesurees > 0 || l.VentesAttente > 0;

    public static LigneDurees Moyennes(string libelle, long? employeId, IReadOnlyCollection<DureesCaissierPoste> l)
    {
        var (mesurees, total, attente) = (l.Sum(x => x.Mesurees), l.Sum(x => x.TotalSecondes), l.Sum(x => x.AttenteSecondes));
        var enAttente = l.Sum(x => x.VentesAttente);
        return new(libelle, employeId, mesurees, Moyenne(total, mesurees), Moyenne(Math.Max(0, total - attente), mesurees), enAttente,
            Moyenne(l.Sum(x => x.AttenteSecondesToutes), enAttente));
    }

    private static int? Moyenne(long secondes, int ventes) =>
        ventes <= 0 ? null : (int)Math.Round((decimal)secondes / ventes, MidpointRounding.AwayFromZero);
}
