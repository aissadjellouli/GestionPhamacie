using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Stock;

/// <summary>Lot en stock, tel qu'on le propose à la sortie (périmé ou cassé). BoitesIdentifiees : boîtes du lot en stock suivies à la boîte
/// (étiquette interne ou n° de série Data Matrix).</summary>
/// <param name="UnitesEntamees">Vente au détail (script 257) : unités des boîtes ouvertes du lot, sorties à part (périmé ou cassé).</param>
public sealed record LotEnStock(long LotId, long ProduitId, string Produit, string NumeroLot, DateOnly DatePeremption, int Quantite, bool Bloque,
    bool SousRegistre, int BoitesIdentifiees = 0, int UnitesEntamees = 0);

/// <summary>Sortie de stock : boîtes périmées ou cassées retirées de la vente et détruites (registre des psychotropes tenu par la base).</summary>
/// <param name="Journal">Entrée du journal à écrire dans la transaction, d'après le nombre de boîtes détruites.</param>
/// <param name="Boites">Revue n° 33 : boîtes identifiées scannées (sortie partielle d'un lot suivi à la boîte) : seules celles-ci sortent ;
/// null : sortie de tout le lot, ses boîtes identifiées sortent toutes.</param>
/// <param name="Unites">Vente au détail (script 257) : unités des boîtes ouvertes sorties (périmé ou cassé), en plus des boîtes entières.</param>
public sealed record SortieStockAEcrire(long LotId, int Quantite, string Motif, string Reference, long UtilisateurId,
    Func<int, JournalDansTransaction>? Journal = null, IReadOnlyList<long>? Boites = null, int Unites = 0);

public interface ISortiesStock
{
    Task<IReadOnlyList<LotEnStock>> LotsAsync(long produitId, CancellationToken ct = default);
    Task<LotEnStock?> LotAsync(long lotId, CancellationToken ct = default);
    /// <summary>Lot, mouvement de stock, boîtes détruites, en une transaction ; renvoie le nombre de boîtes identifiées détruites.</summary>
    Task<int> SortirAsync(SortieStockAEcrire s, CancellationToken ct = default);
    /// <summary>Boîtes identifiées du lot encore en stock (code : étiquette interne, sinon n° de série).</summary>
    Task<IReadOnlyList<Achats.BoiteEnStock>> BoitesEnStockAsync(long lotId, CancellationToken ct = default) =>
        Task.FromResult<IReadOnlyList<Achats.BoiteEnStock>>([]);
}

public sealed class ListerLotsEnStock(ISortiesStock sorties)
{
    public Task<IReadOnlyList<LotEnStock>> ExecuterAsync(long produitId, CancellationToken ct = default) => sorties.LotsAsync(produitId, ct);
}

/// <summary>
/// Déclaration de boîtes périmées ou cassées (droit stock.declarer_perime) : elles sortent du stock et sont détruites ; pour un
/// psychotrope, le registre est tenu par la base (destruction ou casse). Inscrit au journal.
/// </summary>
public sealed class DeclarerSortieStock(ISortiesStock sorties, IPermissionService droits, Surveillance.Surveiller? surveillance = null,
    IHorloge? horloge = null, ICampagnesInventaire? campagnes = null)
{
    /// <summary>Message de refus d'un don de lot bloqué ou périmé (null si le don est possible). Contrôle refait par la base sous verrou du lot.</summary>
    public static string? RefusDon(string produit, string numeroLot, bool bloque, bool perime) =>
        bloque ? $"{produit}, lot {numeroLot} : lot bloqué, il ne peut pas être donné."
        : perime ? $"{produit}, lot {numeroLot} : lot périmé, il ne peut pas être donné (déclarez-le en périmé)."
        : null;

    /// <summary>echantillon : échantillon ou gratuité donné (à qui et pourquoi, obligatoire) ; jamais un produit sous registre.</summary>
    public static readonly string[] Motifs = ["perime", "casse", "echantillon"];

    /// <summary>
    /// Revue n° 33 (validé par le titulaire le 2026-11-30) : sortie partielle d'un lot suivi à la boîte (casse, don, périmé) : les boîtes
    /// identifiées sorties sont scannées, comme au retour fournisseur ; au moins autant que de boîtes sorties au-delà des boîtes sans
    /// identité du lot. Rend les identifiants des boîtes scannées (null : sortie de tout le lot, aucun scan exigé).
    /// </summary>
    public static IReadOnlyList<long>? BoitesScannees(LotEnStock lot, int quantite, IReadOnlyList<string>? codes, IReadOnlyList<Achats.BoiteEnStock> enStock)
    {
        var lus = (codes ?? []).Select(c => c?.Trim() ?? "").Where(c => c.Length > 0).ToList();
        if (quantite >= lot.Quantite && lus.Count == 0) return null;
        if (lus.Distinct().Count() != lus.Count)
            throw new RegleMetierException($"Lot {lot.NumeroLot} : une même boîte a été scannée deux fois.", "boites_sortie");
        var ids = new List<long>();
        foreach (var code in lus)
        {
            // Étiquette interne ou n° de série ; un Data Matrix complet est lu pour son n° de série
            var serie = Gs1DataMatrix.TryParse(code, out var dm) && dm?.NumeroSerie is { Length: > 0 } s ? s : null;
            var boite = enStock.FirstOrDefault(b => b.Code == code) ?? (serie is null ? null : enStock.FirstOrDefault(b => b.Code == serie))
                ?? throw new RegleMetierException($"La boîte {code} n’est pas en stock dans le lot {lot.NumeroLot}.", "boites_sortie");
            if (ids.Contains(boite.Id)) throw new RegleMetierException($"Lot {lot.NumeroLot} : une même boîte a été scannée deux fois.", "boites_sortie");
            ids.Add(boite.Id);
        }
        var sansIdentite = Math.Max(0, lot.Quantite - enStock.Count);
        var aScanner = Math.Max(0, quantite - sansIdentite);
        if (ids.Count > quantite)
            throw new RegleMetierException($"Lot {lot.NumeroLot} : {ids.Count} boîtes scannées pour {quantite} à sortir.", "boites_sortie");
        if (ids.Count < aScanner)
            throw new RegleMetierException(
                $"Lot {lot.NumeroLot} : boîtes suivies une à une, scannez au moins {aScanner} boîte(s) sortie(s) ({ids.Count} scannée(s)) : jamais une autre boîte du lot à sa place.",
                "boites_sortie");
        return ids;
    }

    /// <param name="unites">Vente au détail (script 257) : unités des boîtes ouvertes à sortir (périmé ou cassé seulement ; 0 : aucune).</param>
    public async Task<int> ExecuterAsync(long lotId, int quantite, string? motif, string? commentaire, long utilisateurId, CancellationToken ct = default,
        IReadOnlyList<string>? codesBoites = null, int unites = 0)
    {
        var m = motif?.Trim().ToLowerInvariant();
        if (m is null || !Motifs.Contains(m)) throw new RegleMetierException("Choisissez le motif : périmé, cassé, ou échantillon.", "motif_sortie");
        // Don (échantillon, gratuité, nécessiteux) : droit spécial ; périmé ou cassé : droit de déclaration
        var permission = m == "echantillon" ? Permissions.StockDonner : Permissions.StockDeclarerPerime;
        if (!await droits.APermissionAsync(utilisateurId, permission, ct))
            throw new DroitRefuseException(permission, m == "echantillon" ? "donner un échantillon ou une gratuité" : "déclarer des boîtes périmées ou cassées",
                m == "echantillon" ? "Don : vous n’avez pas le droit de don (réglé par le titulaire). Faites valider par un employé qui l’a." : null);
        await StockFige.VerifierAsync(campagnes, "les sorties de stock (périmé, cassé, don) reprennent", ct);
        var lot = await sorties.LotAsync(lotId, ct) ?? throw new RegleMetierException("Lot introuvable.");
        if (unites < 0 || unites > lot.UnitesEntamees)
            throw new RegleMetierException($"{lot.Produit}, lot {lot.NumeroLot} : de 0 à {lot.UnitesEntamees} unité(s) des boîtes ouvertes.", "unites_sortie");
        if (unites > 0 && m == "echantillon")
            throw new RegleMetierException("Unités d’une boîte ouverte : sortie pour périmé ou cassé seulement, jamais en don.", "unites_sortie");
        if (unites > 0 ? quantite < 0 || quantite > lot.Quantite : quantite < 1 || quantite > lot.Quantite)
            throw new RegleMetierException($"{lot.Produit}, lot {lot.NumeroLot} : de {(unites > 0 ? 0 : 1)} à {lot.Quantite} boîte(s).", "quantite_sortie");
        var texte = string.IsNullOrWhiteSpace(commentaire) ? null : commentaire.Trim();
        if (texte is { Length: > 200 }) throw new RegleMetierException("Commentaire trop long (200 caractères au plus).", "commentaire_sortie");
        if (m == "casse" && texte is null) throw new RegleMetierException("Indiquez ce qui s’est passé (boîte cassée, abîmée…).", "commentaire_sortie");
        if (m == "echantillon" && lot.SousRegistre)
            throw new RegleMetierException($"{lot.Produit} : produit sous registre (psychotrope), jamais donné en échantillon.", "motif_sortie");
        if (m == "echantillon" && texte is null)
            throw new RegleMetierException("Échantillon, gratuité ou don : indiquez à qui et pourquoi (ex. Dr X, visite médicale ; personne dans le besoin).", "commentaire_sortie");
        if (m == "echantillon" && RefusDon(lot.Produit, lot.NumeroLot, lot.Bloque, lot.DatePeremption <= (horloge?.Aujourdhui ?? DateOnly.FromDateTime(DateTime.Today))) is { } refus)
            throw new RegleMetierException(refus, "motif_sortie");

        var boitesScannees = quantite == 0 ? null : BoitesScannees(lot, quantite, codesBoites, await sorties.BoitesEnStockAsync(lotId, ct));

        var reference = (m switch { "perime" => "Périmé", "casse" => "Cassé", _ => "Don" }) + (texte is null ? "" : " : " + texte);
        // Journal écrit dans la transaction de la sortie (même connexion), pas après coup
        var detruites = await sorties.SortirAsync(new SortieStockAEcrire(lotId, quantite, m, reference, utilisateurId,
            boites => new JournalDansTransaction("sortie_stock", "lot", lotId,
                new Dictionary<string, object?>
                {
                    ["produit"] = lot.Produit, ["lot"] = lot.NumeroLot, ["quantite"] = quantite, ["unites"] = unites == 0 ? null : unites,
                    ["motif"] = m, ["commentaire"] = texte,
                    ["boites_detruites"] = boites, ["boites_scannees"] = boitesScannees?.Count
                }, permission), boitesScannees, unites), ct);
        // Surveillance : casses et échantillons par employé (anomalies au titulaire)
        if (m != "perime" && surveillance is not null) await surveillance.ExecuterAsync(ct);
        return detruites;
    }
}
