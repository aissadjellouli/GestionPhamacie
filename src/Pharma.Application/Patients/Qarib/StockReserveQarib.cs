using Pharma.Application.Commun;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;

namespace Pharma.Application.Patients.Qarib;

// Stock mis de côté pour une ordonnance Tracodex Qarib (script 215, décisions du titulaire du 2026-12-05, choix A, B, C) :
// - PAR PRODUIT : le lot est choisi au retrait, premier à expirer, comme pour toute vente (A) ;
// - retiré de la vente jusqu'au retrait (consommé dans la transaction de l'encaissement), à l'annulation, ou à la date limite de retrait (B) ;
// - un retour de la vente du retrait remet le stock sans rouvrir la réservation (C).
// Le serveur central reste la référence des réservations (code, lignes, date limite) : l'officine en garde une copie locale, créée au
// jugement conforme (clé dossier + produit), puis reliée à la réservation du central dès qu'elle est lue.

/// <summary>Ligne à mettre de côté : produit du catalogue et quantité.</summary>
public sealed record LigneAMettreDeCote(long ProduitId, int Quantite);

/// <summary>Réservation lue au central, réduite à ce que l'officine garde : identifiants, date limite, produits et quantités.</summary>
public sealed record ReservationAMiroiter(string ReservationId, string DossierId, DateTime ExpireLeUtc, IReadOnlyList<LigneAMettreDeCote> Lignes);

public interface IStockReserveQarib
{
    /// <summary>Stock libre (vendable moins les quantités déjà réservées) de chaque produit demandé ; produit sans lot : 0.</summary>
    Task<IReadOnlyDictionary<long, int>> StockLibreAsync(IReadOnlyCollection<long> produits, CancellationToken ct = default);

    /// <summary>Met de côté les lignes d'une ordonnance jugée conforme (date limite provisoire jusqu'à la lecture de la réservation du central).</summary>
    Task MettreDeCoteAsync(string dossierId, IReadOnlyList<LigneAMettreDeCote> lignes, DateTime expireLeUtc, CancellationToken ct = default);

    /// <summary>Copie locale des réservations lues au central : identifiant de réservation et date limite reliés ; une réservation déjà
    /// retirée ou annulée ici n'est jamais rouverte. listeComplete (toutes les réservations actives de l'officine) : une mise de côté reliée à
    /// une réservation absente de la liste (retirée, annulée ou échue au central) est annulée ici.</summary>
    Task MiroiterAsync(IReadOnlyList<ReservationAMiroiter> reservations, bool listeComplete, CancellationToken ct = default);

    /// <summary>Réservation annulée (« le patient n'est pas venu », ou plus valable au central) : le stock redevient vendable.</summary>
    Task AnnulerAsync(string reservationId, CancellationToken ct = default);
}

/// <summary>Règles du stock réservé, sans base (testées seules).</summary>
public static class RegleStockReserveQarib
{
    /// <summary>Date limite provisoire d'une mise de côté tant que le central n'a pas donné celle de la réservation (24 h, comme la réservation).</summary>
    public static readonly TimeSpan DelaiProvisoire = TimeSpan.FromHours(24);

    /// <summary>« J'ai » est décidé par le serveur : vrai seulement si le pharmacien l'a coché ET si le stock libre couvre la quantité.
    /// Les quantités des lignes précédentes du même produit sont déduites (même produit désigné deux fois).</summary>
    public static IReadOnlyList<LigneProposee> AppliquerStock(IReadOnlyList<LigneProposee> lignes, IReadOnlyDictionary<long, int> stockLibre)
    {
        var restant = new Dictionary<long, int>(stockLibre);
        var resultat = new List<LigneProposee>(lignes.Count);
        foreach (var l in lignes)
        {
            var dispo = restant.GetValueOrDefault(l.ProduitId);
            var enStock = l.EnStock && dispo >= l.Quantite;
            if (enStock) restant[l.ProduitId] = dispo - l.Quantite;
            resultat.Add(enStock || !l.EnStock ? l : l with { EnStock = false, Prix = null });   // passée « à compléter » : plus de prix annoncé
        }
        return resultat;
    }

    /// <summary>Réservations du central réduites à la copie locale : lignes regroupées par produit, identifiants valides seulement.</summary>
    public static IReadOnlyList<ReservationAMiroiter> Miroir(IReadOnlyList<ReservationCentrale> lues) =>
        lues.Where(r => RegleRetraitQarib.ReservationIdValide(r.ReservationId) && RegleQarib.DossierIdValide(r.DossierId))
            .Select(r => new ReservationAMiroiter(r.ReservationId, r.DossierId, r.ExpireLeUtc,
                r.Lignes.Where(l => l.Quantite > 0).GroupBy(l => l.ProduitId).Select(g => new LigneAMettreDeCote(g.Key, g.Sum(l => l.Quantite))).ToList()))
            .ToList();

    /// <summary>Lignes à mettre de côté : celles « J'ai », regroupées par produit.</summary>
    public static IReadOnlyList<LigneAMettreDeCote> AMettreDeCote(IReadOnlyList<LigneProposee> lignes) =>
        lignes.Where(l => l.EnStock).GroupBy(l => l.ProduitId).Select(g => new LigneAMettreDeCote(g.Key, g.Sum(l => l.Quantite))).ToList();
}

/// <summary>
/// Relève (tâche de fond) : la copie locale suit les réservations ACTIVES du central. Une réservation annulée par le patient, retirée,
/// annulée ou échue là-bas libère le stock ici (décision du titulaire du 2026-12-05 : « si le patient annule, on libère la réservation »).
/// Central injoignable : rien ne change (la date limite libère de toute façon le stock).
/// </summary>
public sealed class SynchroniserStockReserveQarib(IStockReserveQarib stock, IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribReservations client, IHorloge horloge)
{
    public async Task<bool> ExecuterAsync(CancellationToken ct = default)
    {
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return false;
        IReadOnlyList<ReservationCentrale> lues;
        try { lues = await client.ReservationsAsync(adresse, null, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is not null) { return false; }
        // Au plus 200 réservations rendues par le central : au-delà, la liste n'est pas complète et rien n'est annulé ici
        await stock.MiroiterAsync(RegleStockReserveQarib.Miroir(lues), listeComplete: lues.Count < 200, ct);
        return true;
    }
}