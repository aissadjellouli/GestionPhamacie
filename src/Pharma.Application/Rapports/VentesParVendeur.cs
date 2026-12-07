using Pharma.Application.Securite;
using Pharma.Domain.Rapports;
using Pharma.Domain.Securite;

namespace Pharma.Application.Rapports;

/// <summary>
/// Activité d'un vendeur sur la période. Ventes, chiffre d'affaires, remises, dons et patients bénéficiaires : ses ventes validées
/// (les retours clients ne sont pas déduits). AnnuleesVendues : ventes de la période qu'IL avait faites et qui sont annulées, quel que soit
/// l'auteur de l'annulation. AnnuleesParLui : ventes qu'IL a annulées pendant la période (journal « vente_annulee »), quel que soit le vendeur.
/// </summary>
public sealed record ActiviteVendeur(long EmployeId, string Employe, int Ventes, decimal ChiffreAffaires, int VentesRemise, decimal Remises,
    int VentesDon, decimal Dons, int Beneficiaires, int AnnuleesVendues, decimal MontantAnnuleesVendues, int AnnuleesParLui, decimal MontantAnnuleesParLui);

public sealed record RapportVendeurs(PeriodeRapport Periode, IReadOnlyList<ActiviteVendeur> Vendeurs, ActiviteVendeur Total);

public interface IVentesParVendeur
{
    /// <summary>Une ligne par employé ayant vendu, vu une de ses ventes annulée ou annulé une vente pendant la période.</summary>
    Task<IReadOnlyList<ActiviteVendeur>> ParVendeurAsync(DateOnly du, DateOnly au, CancellationToken ct = default);
}

/// <summary>
/// Rapport « Par vendeur » (2026-12-07) : chiffre d'affaires, remises, dons, bénéficiaires et ventes annulées de chaque vendeur.
/// Nominatif : réservé au titulaire (décision du titulaire), en plus du droit des rapports.
/// </summary>
public sealed class ObtenirVentesParVendeur(IVentesParVendeur depot, IPermissionService droits)
{
    public async Task<RapportVendeurs> ExecuterAsync(PeriodeRapport p, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.RapportsVentes, "consulter les rapports", ct);
        await droits.ExigerTitulaireAsync(utilisateurId, "voir le détail par vendeur", ct);
        var vendeurs = (await depot.ParVendeurAsync(p.Du, p.Au, ct))
            .OrderByDescending(v => v.ChiffreAffaires).ThenBy(v => v.Employe, StringComparer.CurrentCulture).ToList();
        // Le total des patients bénéficiaires n'est pas la somme des lignes (un patient peut être servi par deux vendeurs) : non calculé ici
        var total = new ActiviteVendeur(0, "Total", vendeurs.Sum(v => v.Ventes), vendeurs.Sum(v => v.ChiffreAffaires), vendeurs.Sum(v => v.VentesRemise),
            vendeurs.Sum(v => v.Remises), vendeurs.Sum(v => v.VentesDon), vendeurs.Sum(v => v.Dons), 0, vendeurs.Sum(v => v.AnnuleesVendues),
            vendeurs.Sum(v => v.MontantAnnuleesVendues), vendeurs.Sum(v => v.AnnuleesParLui), vendeurs.Sum(v => v.MontantAnnuleesParLui));
        return new RapportVendeurs(p, vendeurs, total);
    }
}
