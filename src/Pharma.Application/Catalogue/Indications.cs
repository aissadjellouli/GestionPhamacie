using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Catalogue;

// ---- Indications thérapeutiques (2026-11-15, modèle Pharma, lot 5, script 104) ----

public interface IIndications
{
    Task<Page<Indication>> ListerAsync(bool? actif, string? recherche, DemandePage page, CancellationToken ct = default);
    Task<IReadOnlyList<Indication>> ParIdsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default);
    /// <summary>Crée (id null) ou modifie l'indication ; libellé déjà pris : RegleMetierException (409).</summary>
    Task<long> EnregistrerAsync(long? id, string libelle, bool actif, CancellationToken ct = default);
    /// <summary>Indications associées au produit (actives ou non), par libellé.</summary>
    Task<IReadOnlyList<Indication>> DuProduitAsync(long produitId, CancellationToken ct = default);
    /// <summary>Remplace les indications du produit ; produit inconnu : RegleMetierException.</summary>
    Task RemplacerDuProduitAsync(long produitId, IReadOnlyList<long> indicationIds, CancellationToken ct = default);

    // ---- Produits de l'indication et recherche au comptoir (2026-12-01, lot C) ----

    /// <summary>Produits associés à l'indication (actifs ou non), filtrés sur le nom ou la DCI (accents ignorés), par nom.</summary>
    Task<Page<ProduitIndique>> ProduitsAsync(long indicationId, string? recherche, DemandePage page, CancellationToken ct = default);
    /// <summary>Produits actifs de la DCI de ce nom (casse ignorée) ; null si aucune DCI ne porte ce nom.</summary>
    Task<IReadOnlyList<long>?> ProduitsDeLaDciAsync(string dci, CancellationToken ct = default);
    /// <summary>Produits connus parmi ces identifiants : nom, nombre d'indications, déjà associés à l'indication ou non.</summary>
    Task<IReadOnlyList<EtatProduitIndication>> EtatProduitsAsync(long indicationId, IReadOnlyCollection<long> produitIds, CancellationToken ct = default);
    /// <summary>Ajoute les liens absents (jamais au-delà de 20 indications par produit) ; rend les produits réellement ajoutés.</summary>
    Task<IReadOnlyList<long>> AjouterProduitsAsync(long indicationId, IReadOnlyCollection<long> produitIds, CancellationToken ct = default);
    /// <summary>Retire les liens présents ; rend les produits réellement retirés.</summary>
    Task<IReadOnlyList<long>> RetirerProduitsAsync(long indicationId, IReadOnlyCollection<long> produitIds, CancellationToken ct = default);
    /// <summary>Indications proposées (actives), par libellé : pastille de la caisse.</summary>
    Task<IReadOnlyList<Indication>> ActivesAsync(CancellationToken ct = default);
}

/// <summary>Produit associé à une indication (lot C) : Stock = stock vendable (lots ni périmés ni bloqués) ; NbIndications : toutes les siennes.</summary>
public sealed record ProduitIndique(long Id, string NomCommercial, string? Dci, string? Dosage, string? Forme, int Stock, bool Actif, int NbIndications);

/// <summary>Aperçu de « tous les produits de cette DCI » avant confirmation (lot C).</summary>
public sealed record ApercuAjoutIndication(int Produits, int DejaAssocies, int AAjouter, int AuMaximum);

/// <summary>Ajout en masse fait : produits ajoutés et produits qui l'étaient déjà.</summary>
public sealed record ResultatAjoutIndication(int Ajoutes, int DejaAssocies);

/// <summary>
/// Indications : liste paginée et filtrée, ajout, libellé, désactivation (jamais de suppression) et association à un produit, avec le
/// droit de créer au catalogue (catalogue.creer). Journalisé (indication_creee / indication_modifiee / produit_indications).
/// </summary>
public sealed class Indications(IIndications indications, IPermissionService droits, IJournal journal)
{
    public async Task<Page<Indication>> ListerAsync(bool? actif, string? recherche, DemandePage page, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CatalogueCreer, "voir les indications", ct);
        var q = string.IsNullOrWhiteSpace(recherche) ? null : recherche.Trim()[..Math.Min(recherche.Trim().Length, 60)];
        return await indications.ListerAsync(actif, q, page, ct);
    }

    public async Task<Indication> EnregistrerAsync(long? id, string? libelle, bool actif, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CatalogueCreer, "gérer les indications", ct);
        var l = RegleIndication.VerifierLibelle(libelle);
        Indication? avant = null;
        if (id is { } i)
            avant = (await indications.ParIdsAsync([i], ct)).FirstOrDefault() ?? throw new RegleMetierException("Indication introuvable.");
        var nouvelId = await indications.EnregistrerAsync(id, l, id is null || actif, ct);
        await journal.EcrireAsync(utilisateurId, id is null ? "indication_creee" : "indication_modifiee", "indication", nouvelId,
            new Dictionary<string, object?>
            {
                ["libelle"] = l, ["actif"] = id is null || actif,
                ["avant"] = avant is null ? null : new { libelle = avant.Libelle, actif = avant.Actif }
            }, Permissions.CatalogueCreer, ct);
        return (await indications.ParIdsAsync([nouvelId], ct)).First();
    }

    public async Task<IReadOnlyList<Indication>> DuProduitAsync(long produitId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CatalogueCreer, "voir les indications d’un produit", ct);
        return await indications.DuProduitAsync(produitId, ct);
    }

    /// <summary>Fiche produit : remplace les indications associées (ajouts et retraits journalisés).</summary>
    public async Task AssocierAsync(long produitId, IReadOnlyList<long>? indicationIds, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CatalogueCreer, "associer des indications à un produit", ct);
        var actuelles = await indications.DuProduitAsync(produitId, ct);
        var demandees = (indicationIds ?? []).Distinct().ToList();
        var connues = demandees.Count == 0 ? [] : await indications.ParIdsAsync(demandees, ct);
        var ids = RegleIndication.VerifierAssociation(demandees, connues, actuelles.Select(a => a.Id).ToList());
        var ajoutees = ids.Where(x => actuelles.All(a => a.Id != x)).ToList();
        var retirees = actuelles.Where(a => !ids.Contains(a.Id)).ToList();
        if (ajoutees.Count == 0 && retirees.Count == 0) return;
        await indications.RemplacerDuProduitAsync(produitId, ids, ct);
        await journal.EcrireAsync(utilisateurId, "produit_indications", "produit", produitId,
            new Dictionary<string, object?>
            {
                ["ajoutees"] = connues.Where(c => ajoutees.Contains(c.Id)).Select(c => c.Libelle).ToList(),
                ["retirees"] = retirees.Select(r => r.Libelle).ToList()
            }, Permissions.CatalogueCreer, ct);
    }

    // ---- Écran « Produits de l'indication » (2026-12-01, lot C) : ajout et retrait en masse, même règle et même journal que la fiche ----

    public async Task<(Indication Indication, Page<ProduitIndique> Produits)> ProduitsAsync(long indicationId, string? recherche, DemandePage page,
        long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CatalogueCreer, "voir les produits d’une indication", ct);
        var indication = await TrouverAsync(indicationId, ct);
        var q = string.IsNullOrWhiteSpace(recherche) ? null : recherche.Trim()[..Math.Min(recherche.Trim().Length, 60)];
        return (indication, await indications.ProduitsAsync(indicationId, q, page, ct));
    }

    /// <summary>« Tous les produits de cette DCI » : nombre de produits actifs, déjà associés, à ajouter, et déjà à 20 indications.</summary>
    public async Task<ApercuAjoutIndication> ApercuDciAsync(long indicationId, string? dci, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CatalogueCreer, "associer des produits à une indication", ct);
        await TrouverAsync(indicationId, ct);
        var ids = await ProduitsDeLaDciAsync(dci, ct);
        var etats = ids.Count == 0 ? [] : await indications.EtatProduitsAsync(indicationId, ids, ct);
        var deja = etats.Count(e => e.Associe);
        return new ApercuAjoutIndication(etats.Count, deja, etats.Count - deja,
            etats.Count(e => !e.Associe && e.NbIndications >= RegleIndication.ParProduitMax));
    }

    /// <summary>
    /// Ajoute des produits à l'indication : la liste donnée, ou tous les produits actifs de la DCI (un seul des deux). Contrôles :
    /// <see cref="RegleIndication.VerifierAjoutEnMasse"/>. Journal par produit ajouté : produit_indications, comme la fiche produit.
    /// </summary>
    public async Task<ResultatAjoutIndication> AjouterProduitsAsync(long indicationId, IReadOnlyList<long>? produitIds, string? dci, long utilisateurId,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CatalogueCreer, "associer des produits à une indication", ct);
        var indication = await TrouverAsync(indicationId, ct);
        var parDci = !string.IsNullOrWhiteSpace(dci);
        if (parDci == (produitIds is { Count: > 0 }))
            throw new RegleMetierException(parDci ? "Choisissez des produits ou une DCI, pas les deux." : "Aucun produit à ajouter.", "produits");
        var demandes = parDci ? await ProduitsDeLaDciAsync(dci, ct) : produitIds!.Distinct().ToList();
        var etats = demandes.Count == 0 ? [] : await indications.EtatProduitsAsync(indicationId, demandes, ct);
        var aAjouter = RegleIndication.VerifierAjoutEnMasse(indication, demandes, etats);
        var ajoutes = aAjouter.Count == 0 ? [] : await indications.AjouterProduitsAsync(indicationId, aAjouter, ct);
        foreach (var produitId in ajoutes)
            await JournaliserAsync(produitId, [indication.Libelle], [], utilisateurId, ct);
        return new ResultatAjoutIndication(ajoutes.Count, etats.Count(e => e.Associe));
    }

    /// <summary>Retire des produits de l'indication (même désactivée) ; journal par produit retiré : produit_indications.</summary>
    public async Task<int> RetirerProduitsAsync(long indicationId, IReadOnlyList<long>? produitIds, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CatalogueCreer, "retirer des produits d’une indication", ct);
        var indication = await TrouverAsync(indicationId, ct);
        var ids = RegleIndication.VerifierRetraitEnMasse(produitIds);
        var retires = await indications.RetirerProduitsAsync(indicationId, ids, ct);
        foreach (var produitId in retires)
            await JournaliserAsync(produitId, [], [indication.Libelle], utilisateurId, ct);
        return retires.Count;
    }

    /// <summary>Indications proposées, pour la pastille de la caisse (droit vérifié par la route : vendre ou consulter le stock).</summary>
    public Task<IReadOnlyList<Indication>> ActivesAsync(CancellationToken ct = default) => indications.ActivesAsync(ct);

    private async Task<Indication> TrouverAsync(long indicationId, CancellationToken ct) =>
        (await indications.ParIdsAsync([indicationId], ct)).FirstOrDefault() ?? throw new RegleMetierException("Indication introuvable.");

    private async Task<IReadOnlyList<long>> ProduitsDeLaDciAsync(string? dci, CancellationToken ct)
    {
        var nom = dci?.Trim() ?? "";
        if (nom.Length == 0) throw new RegleMetierException("Indiquez la DCI.", "dci");
        return await indications.ProduitsDeLaDciAsync(nom, ct) ?? throw new RegleMetierException($"DCI « {nom} » inconnue.", "dci");
    }

    private Task JournaliserAsync(long produitId, IReadOnlyList<string> ajoutees, IReadOnlyList<string> retirees, long utilisateurId, CancellationToken ct) =>
        journal.EcrireAsync(utilisateurId, "produit_indications", "produit", produitId,
            new Dictionary<string, object?> { ["ajoutees"] = ajoutees, ["retirees"] = retirees }, Permissions.CatalogueCreer, ct);
}
