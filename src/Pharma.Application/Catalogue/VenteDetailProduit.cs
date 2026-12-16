using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Catalogue;

/// <summary>Produit vu pour la vente au détail : nom, contenance saisie (unités par boîte), psychotrope ou stupéfiant, autorisé ou non.</summary>
public sealed record EtatVenteDetail(string Nom, int? Contenance, bool SousRegistre, bool Autorise);

/// <summary>Table produit_vente_detail (script 256).</summary>
public interface IVenteDetailProduits
{
    Task<EtatVenteDetail?> LireAsync(long produitId, CancellationToken ct = default);
    /// <summary>Autorisation posée ou retirée et journal, dans une seule transaction.</summary>
    Task EnregistrerAsync(long produitId, bool autorise, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
}

/// <summary>
/// Vente au détail d'un produit (décisions du titulaire du 2026-12-15) : autorisée produit par produit par qui a le droit des réglages
/// (admin.parametres), seulement avec une contenance saisie d'au moins 2 unités par boîte et jamais pour un psychotrope ou un stupéfiant ;
/// chaque changement est inscrit au journal.
/// </summary>
public sealed class AutoriserVenteDetail(IVenteDetailProduits depot, IPermissionService droits)
{
    public const string ActionAutorisee = "vente_detail_autorisee";
    public const string ActionRetiree = "vente_detail_retiree";

    public async Task<EtatVenteDetail> LireAsync(long produitId, CancellationToken ct = default) =>
        await depot.LireAsync(produitId, ct) ?? throw new RegleMetierException("Produit introuvable.");

    /// <returns>Vrai si l'autorisation a changé.</returns>
    public async Task<bool> EnregistrerAsync(long produitId, bool autorise, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CatalogueVenteDetail, "autoriser la vente au détail d’un produit", ct);
        var etat = await LireAsync(produitId, ct);
        if (etat.Autorise == autorise) return false;
        if (autorise) RegleVenteDetail.VerifierAutorisation(etat.Nom, etat.Contenance, etat.SousRegistre);
        await depot.EnregistrerAsync(produitId, autorise, utilisateurId, new JournalDansTransaction(
            autorise ? ActionAutorisee : ActionRetiree, "produit", produitId,
            new Dictionary<string, object?> { ["produit"] = etat.Nom, ["unites_par_boite"] = etat.Contenance }, Permissions.CatalogueVenteDetail), ct);
        return true;
    }
}
