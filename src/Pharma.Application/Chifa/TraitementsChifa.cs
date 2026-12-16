using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Chifa;

/// <summary>Durée et posologie proposées pour un produit (réglage du titulaire, script 261).</summary>
public sealed record DefautTraitementProduit(long ProduitId, string Produit, int? DureeJours, PosologieChifa? Posologie);

/// <summary>
/// Durée et posologie d'une vente Chifa (lot 2 du connecteur Chifa, script 261) : réglages (durée générale, durée et posologie par produit)
/// et valeurs retenues pour chaque produit d'une vente, écrites avec la vente (VenteAEnregistrer.Traitements).
/// </summary>
public interface ITraitementsChifa
{
    /// <summary>Durée proposée pour tout produit ; null : aucune.</summary>
    Task<int?> DureeGeneraleAsync(CancellationToken ct = default);
    Task ReglerDureeGeneraleAsync(int? duree, long utilisateurId, CancellationToken ct = default);
    /// <summary>Produits qui ont une durée ou une posologie réglée, par nom.</summary>
    Task<IReadOnlyList<DefautTraitementProduit>> ListerDefautsAsync(CancellationToken ct = default);
    Task<DefautTraitementProduit?> DefautAsync(long produitId, CancellationToken ct = default);
    /// <summary>Règle la durée et la posologie d'un produit ; les deux nulles : réglage retiré. Faux si le produit n'existe pas.</summary>
    Task<bool> ReglerDefautAsync(long produitId, int? duree, PosologieChifa? posologie, long utilisateurId, CancellationToken ct = default);
    /// <summary>Durée et posologie retenues pour les produits d'une vente (vide pour une vente d'avant le script 261).</summary>
    Task<IReadOnlyList<TraitementChifa>> LireVenteAsync(long venteId, CancellationToken ct = default);
}

/// <summary>Réglages de la durée et de la posologie Chifa (droit admin.parametres), journalisés quand ils changent.</summary>
public sealed class ReglerTraitementsChifa(ITraitementsChifa traitements, IPermissionService droits, IJournal journal)
{
    public const string ActionGeneral = "traitement_chifa_general", ActionProduit = "traitement_chifa_produit";

    public async Task<(int? DureeGenerale, IReadOnlyList<DefautTraitementProduit> Produits)> ListerAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.AdminParametres, "consulter les durées et posologies Chifa", ct);
        return (await traitements.DureeGeneraleAsync(ct), await traitements.ListerDefautsAsync(ct));
    }

    public async Task ReglerDureeGeneraleAsync(int? duree, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.AdminParametres, "régler la durée Chifa proposée par défaut", ct);
        if (!RegleTraitementChifa.DureeValide(duree))
            throw new RegleMetierException($"Durée du traitement : de 1 à {RegleTraitementChifa.DureeMax} jours, ou vide.", RegleTraitementChifa.ChampDuree);
        var avant = await traitements.DureeGeneraleAsync(ct);
        if (avant == duree) return;
        await traitements.ReglerDureeGeneraleAsync(duree, utilisateurId, ct);
        await journal.EcrireAsync(utilisateurId, ActionGeneral, "parametre_traitement_chifa", 1,
            new Dictionary<string, object?> { ["avant"] = avant, ["apres"] = duree }, Permissions.AdminParametres, ct);
    }

    public async Task ReglerProduitAsync(long produitId, int? duree, PosologieChifa? posologie, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.AdminParametres, "régler la durée et la posologie Chifa d'un produit", ct);
        var verifie = RegleTraitementChifa.Verifier(new TraitementChifa(produitId, duree, posologie));
        var avant = await traitements.DefautAsync(produitId, ct);
        if (avant is not null && avant.DureeJours == verifie.DureeJours && avant.Posologie == verifie.Posologie) return;
        if (avant is null && verifie.DureeJours is null && verifie.Posologie is null) return;
        if (!await traitements.ReglerDefautAsync(produitId, verifie.DureeJours, verifie.Posologie, utilisateurId, ct))
            throw new RegleMetierException("Produit introuvable.", "produit");
        await journal.EcrireAsync(utilisateurId, ActionProduit, "traitement_defaut_produit", produitId, new Dictionary<string, object?>
        {
            ["produit"] = avant?.Produit, ["duree_avant"] = avant?.DureeJours, ["duree_apres"] = verifie.DureeJours,
            ["posologie_avant"] = avant?.Posologie?.Texte, ["posologie_apres"] = verifie.Posologie?.Texte
        }, Permissions.AdminParametres, ct);
    }
}

/// <summary>
/// Durée et posologie envoyées par le poste à l'encaissement (lot 2 du connecteur Chifa) : vente en tiers payant CNAS ou CASNOS, ou toute vente
/// avec ordonnance (demande du titulaire du 2026-12-16), un traitement par produit retenu de la vente (produitsVente) ; psychotrope ou stupéfiant : toujours la durée de l'ordonnance. Jamais bloquant : un traitement
/// incomplet est gardé tel quel (le pharmacien décide), un produit absent de la vente (liste pas encore rafraîchie) est ignoré, le dernier
/// envoyé pour un produit l'emporte ; refus seulement d'une valeur hors bornes (le poste ne les laisse pas saisir).
/// </summary>
public static class TraitementsVenteChifa
{
    public static IReadOnlyList<TraitementChifa>? Preparer(IReadOnlyList<TraitementChifa>? envoyes, bool venteChifa, bool avecOrdonnance,
        IReadOnlyCollection<long> produitsVente, IReadOnlySet<long> sousRegistre, int? dureeOrdonnance)
    {
        if (!(venteChifa || avecOrdonnance) || envoyes is not { Count: > 0 }) return null;
        var retenus = new List<TraitementChifa>();
        foreach (var e in envoyes.GroupBy(t => t.ProduitId).Select(g => g.Last()))
        {
            if (!produitsVente.Contains(e.ProduitId)) continue;
            var t = RegleTraitementChifa.Verifier(e);
            if (sousRegistre.Contains(e.ProduitId))
                t = t with
                {
                    DureeJours = dureeOrdonnance is > 0 ? dureeOrdonnance : null,
                    SourceDuree = dureeOrdonnance is > 0 ? RegleTraitementChifa.SourceOrdonnance : null
                };
            if (t.DureeJours is not null || t.Posologie is not null) retenus.Add(t);
        }
        return retenus.Count == 0 ? null : retenus;
    }
}
