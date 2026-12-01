using Pharma.Domain.Commun;

namespace Pharma.Domain.Catalogue;

/// <summary>
/// Indication thérapeutique (script 104, 2026-11-15) : « Toux », « Fièvre »… associée aux produits (plusieurs par produit) pour la
/// recherche au comptoir. Jamais supprimée : désactivée, elle n'est plus proposée. NbProduits : produits associés.
/// </summary>
public sealed record Indication(long Id, string Libelle, bool Actif, int NbProduits = 0);

/// <summary>Libellé d'une indication : 1 à 80 caractères, unique sans tenir compte de la casse ; association : indications distinctes.</summary>
public static class RegleIndication
{
    public const int LibelleMax = 80;
    public const int ParProduitMax = 20;

    public static string VerifierLibelle(string? libelle)
    {
        var l = string.Join(' ', (libelle ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries));
        if (l.Length is 0 or > LibelleMax) throw new RegleMetierException($"Libellé de l’indication : 1 à {LibelleMax} caractères.", "libelle");
        return l;
    }

    /// <summary>
    /// Indications d'un produit : sans doublon ; chacune doit exister ; une indication désactivée ne peut être ajoutée (celles déjà
    /// associées peuvent rester).
    /// </summary>
    public static IReadOnlyList<long> VerifierAssociation(IEnumerable<long>? demandees, IReadOnlyCollection<Indication> connues,
        IReadOnlyCollection<long> actuelles)
    {
        var ids = (demandees ?? []).Distinct().ToList();
        if (ids.Count > ParProduitMax) throw new RegleMetierException($"{ParProduitMax} indications au plus par produit.", "indications");
        foreach (var id in ids)
        {
            var i = connues.FirstOrDefault(x => x.Id == id) ?? throw new RegleMetierException("Indication introuvable.", "indications");
            if (!i.Actif && !actuelles.Contains(id))
                throw new RegleMetierException($"L’indication « {i.Libelle} » est désactivée : elle ne peut pas être ajoutée.", "indications");
        }
        return ids;
    }

    /// <summary>Produits ajoutés ou retirés en une fois depuis l'écran « Produits de l'indication » (2026-12-01, lot C).</summary>
    public const int EnMasseMax = 500;

    /// <summary>
    /// Ajout en masse à une indication (2026-12-01, lot C) : l'indication doit être proposée (une indication désactivée ne peut pas
    /// être ajoutée) ; 1 à <see cref="EnMasseMax"/> produits, tous connus ; ceux déjà associés sont ignorés ; si un produit à ajouter a
    /// déjà <see cref="ParProduitMax"/> indications, rien n'est ajouté (refus nommant les produits). Rend les produits à ajouter.
    /// </summary>
    public static IReadOnlyList<long> VerifierAjoutEnMasse(Indication indication, IEnumerable<long>? demandes, IReadOnlyCollection<EtatProduitIndication> etats)
    {
        if (!indication.Actif)
            throw new RegleMetierException($"L’indication « {indication.Libelle} » est désactivée : elle ne peut pas être ajoutée.", "indications");
        var ids = VerifierNombre(demandes, "à ajouter");
        if (ids.Any(id => etats.All(e => e.ProduitId != id))) throw new RegleMetierException("Produit introuvable.", "produits");
        var aAjouter = etats.Where(e => ids.Contains(e.ProduitId) && !e.Associe).ToList();
        var pleins = aAjouter.Where(e => e.NbIndications >= ParProduitMax).Select(e => e.Nom).ToList();
        if (pleins.Count > 0)
            throw new RegleMetierException($"{ParProduitMax} indications au plus par produit : {string.Join(", ", pleins.Take(3))}"
                + (pleins.Count > 3 ? $" et {pleins.Count - 3} autre(s)" : "") + $" en ont déjà {ParProduitMax}. Aucun produit n’a été ajouté.", "produits");
        return aAjouter.Select(e => e.ProduitId).ToList();
    }

    /// <summary>Retrait en masse (lot C) : 1 à <see cref="EnMasseMax"/> produits, sans doublon ; permis même si l'indication est désactivée.</summary>
    public static IReadOnlyList<long> VerifierRetraitEnMasse(IEnumerable<long>? demandes) => VerifierNombre(demandes, "à retirer");

    private static List<long> VerifierNombre(IEnumerable<long>? demandes, string action)
    {
        var ids = (demandes ?? []).Distinct().ToList();
        if (ids.Count == 0) throw new RegleMetierException($"Aucun produit {action}.", "produits");
        if (ids.Count > EnMasseMax) throw new RegleMetierException($"{EnMasseMax} produits au plus en une fois.", "produits");
        return ids;
    }
}

/// <summary>Produit à relier à une indication (lot C) : nombre d'indications déjà associées, et lien avec cette indication déjà présent.</summary>
public sealed record EtatProduitIndication(long ProduitId, string Nom, int NbIndications, bool Associe);
