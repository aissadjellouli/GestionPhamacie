using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;

namespace Pharma.Application.Chifa;

/// <summary>Produits lus pour le contrôle avant signature : catalogue, code CNAS (v_produit_code_cnas) et stock vendable au jour donné.</summary>
public interface IProduitsControleChifa
{
    Task<IReadOnlyList<ProduitControleChifa>> LireAsync(IReadOnlyCollection<long> produitIds, DateOnly aujourdhui, CancellationToken ct = default);
}

/// <summary>
/// Contrôle de notre vente avant la signature dans CHIFA-Officine (lot B, 2026-12-01) : droit de vendre ; lecture seule (rien n'est écrit,
/// rien n'est journalisé) ; règles dans ControleAvantSignatureChifa. Au plus 200 lignes.
/// </summary>
public sealed class ControlerVenteChifa(IProduitsControleChifa produits, IPermissionService droits, IHorloge horloge)
{
    public const int LignesMax = 200;

    public async Task<IReadOnlyList<ResultatControleChifa>> ExecuterAsync(IReadOnlyList<LigneControleChifa>? lignes, long utilisateurId,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVendre, "contrôler une vente Chifa avant signature", ct);
        if (lignes is null || lignes.Count == 0) return [];
        if (lignes.Count > LignesMax) throw new RegleMetierException($"Au plus {LignesMax} lignes à contrôler.", "lignes");
        if (lignes.Any(l => l.Quantite < 0 || l.Prix < 0)) throw new RegleMetierException("Quantité ou prix négatif.", "lignes");
        var ids = lignes.Select(l => l.ProduitId).Distinct().ToList();
        var lus = await produits.LireAsync(ids, horloge.Aujourdhui, ct);
        return ControleAvantSignatureChifa.Comparer(lignes, lus.ToDictionary(p => p.ProduitId));
    }
}

/// <summary>
/// Liste CHIFA de la vente à la caisse (passerelle, lot P1, 2026-12-01) : code CNAS, nom CNAS, quantité et durée des produits à saisir dans
/// CHIFA-Officine, calculées par le serveur (règles dans ListeChifaVente). Lecture seule : rien n'est écrit ni journalisé. Au plus 200 lignes.
/// La durée est celle de l'ordonnance saisie à la caisse, pour un psychotrope ou stupéfiant seulement ; sinon elle n'est pas connue.
/// </summary>
public sealed class ListerChifaVente(IProduitsControleChifa produits, IPermissionService droits, IHorloge horloge)
{
    public async Task<IReadOnlyList<LigneListeChifa>> ExecuterAsync(IReadOnlyList<EntreeListeChifa>? lignes, int? dureeOrdonnanceJours, long utilisateurId,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVendre, "lister une vente Chifa pour CHIFA-Officine", ct);
        if (lignes is null || lignes.Count == 0) return [];
        if (lignes.Count > ControlerVenteChifa.LignesMax) throw new RegleMetierException($"Au plus {ControlerVenteChifa.LignesMax} lignes à lister.", "lignes");
        if (lignes.Any(l => l.Quantite < 0)) throw new RegleMetierException("Quantité négative.", "lignes");
        var lus = (await produits.LireAsync(lignes.Select(l => l.ProduitId).Distinct().ToList(), horloge.Aujourdhui, ct)).ToDictionary(p => p.ProduitId);
        return ListeChifaVente.Construire(
            lignes.Select(l => l with { DureeJours = lus.TryGetValue(l.ProduitId, out var p) ? ListeChifaVente.DureePourProduit(p.SousRegistre, dureeOrdonnanceJours) : null }),
            lus);
    }
}
