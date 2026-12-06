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
/// <param name="MontantAnnonce">Montant annoncé au patient (somme prix par boîte x quantité, SHP inclus) : indicatif, pour les statistiques ; nul si inconnu.</param>
public sealed record ReservationAMiroiter(string ReservationId, string DossierId, DateTime ExpireLeUtc, IReadOnlyList<LigneAMettreDeCote> Lignes, decimal? MontantAnnonce = null);

/// <summary>Fin d'une réservation pour le journal statistique : Evenement « annulee » ou « echue », Auteur (patient, employe, central, signalement, compte_supprime, inconnu, echeance), employé éventuel.</summary>
public sealed record FinReservationQarib(string Evenement, string Auteur, long? UtilisateurId, DateTime? SurvenuLeUtc);

public interface IStockReserveQarib
{
    /// <summary>Stock libre (vendable moins les quantités déjà réservées) de chaque produit demandé ; produit sans lot : 0.</summary>
    Task<IReadOnlyDictionary<long, int>> StockLibreAsync(IReadOnlyCollection<long> produits, CancellationToken ct = default);

    /// <summary>
    /// Met de côté les lignes d'une ordonnance jugée conforme, AVANT de prévenir le central (décision du titulaire du 2026-12-05), date limite
    /// provisoire jusqu'à la lecture de la réservation du central. Par produit, tout ou rien : la quantité entière si le stock libre la couvre
    /// (sa propre réservation active comptant comme libre), sinon rien ; une réservation active du dossier pour un produit non retenu est annulée.
    /// Retourne les quantités réellement mises de côté par produit.
    /// </summary>
    Task<IReadOnlyDictionary<long, int>> MettreDeCoteAsync(string dossierId, IReadOnlyList<LigneAMettreDeCote> lignes, DateTime expireLeUtc, CancellationToken ct = default);

    /// <summary>Mise de côté de ce dossier jamais reliée à une réservation du central (active, ou déjà annulée par la relève) : supprimée, pour que le stock libre
    /// ne la compte plus et qu'un nouvel essai puisse mettre de côté à nouveau. Une ligne reliée à une réservation n'est jamais touchée.</summary>
    Task LibererNonTransmiseAsync(string dossierId, CancellationToken ct = default);

    /// <summary>
    /// Comme <see cref="LibererNonTransmiseAsync"/>, mais une mise de côté provisoire ACTIVE modifiée depuis moins de <paramref name="recente"/> est gardée : le central peut encore
    /// traiter l'envoi d'un essai précédent (le nouvel essai la met à jour au lieu de la supprimer). Une provisoire annulée par la relève est toujours supprimée.
    /// </summary>
    Task LibererNonTransmiseSaufRecenteAsync(string dossierId, TimeSpan recente, CancellationToken ct = default);

    /// <summary>Vrai si une mise de côté existe déjà pour ce dossier (quel que soit son état) : trace d'un essai précédent, seul cas où le central est interrogé avant un jugement.</summary>
    Task<bool> MiseDeCoteExisteAsync(string dossierId, CancellationToken ct = default);

    /// <summary>Produits de ce dossier dont la mise de côté est ACTIVE et reliée à une réservation du central.</summary>
    Task<IReadOnlyCollection<long>> ProduitsReliesActifsAsync(string dossierId, CancellationToken ct = default);
    /// <summary>Heure de la base (même horloge que maj_le) : début de lecture comparé sans écart d'horloge entre l'application et la base.</summary>
    Task<DateTime> HeureBaseUtcAsync(CancellationToken ct = default) => Task.FromResult(DateTime.UtcNow);

    /// <summary>Réception incertaine du jugement : la mise de côté provisoire non reliée de ce dossier reçoit une date limite plus proche (jamais prolongée).</summary>
    Task RaccourcirProvisoireAsync(string dossierId, DateTime expireLeUtc, CancellationToken ct = default);

    /// <summary>Copie locale des réservations lues au central : identifiant de réservation et date limite reliés ; une réservation déjà
    /// retirée ou annulée ici n'est jamais rouverte. listeComplete (toutes les réservations actives de l'officine) : une mise de côté reliée à
    /// une réservation absente de la liste (retirée, annulée ou échue au central) est annulée ici.</summary>
    /// <param name="terminees">Lecture (paresseuse : appelée seulement si une mise de côté locale est annulée) des réservations terminées du central, cause de fin ; sans elle ou en échec, l'heuristique de <see cref="RegleStockReserveQarib.ClasserFin"/>.</param>
    /// <param name="lectureDebutUtc">Instant où la lecture de la liste au central a commencé : une mise de côté reliée ou modifiée après cet instant (une réservation créée pendant la lecture) n'est pas annulée par cette liste. Sans lui, aucune protection.</param>
    Task MiroiterAsync(IReadOnlyList<ReservationAMiroiter> reservations, bool listeComplete, CancellationToken ct = default,
        Func<CancellationToken, Task<IReadOnlyDictionary<string, ReservationTerminee>?>>? terminees = null, DateTime? maintenantUtc = null, DateTime? lectureDebutUtc = null);

    /// <summary>Réservation annulée (« le patient n'est pas venu », ou plus valable au central) : le stock redevient vendable.</summary>
    /// <param name="utilisateurId">Employé qui annule (statistiques) : renseigné seulement quand le central a confirmé l'annulation par l'officine.</param>
    Task AnnulerAsync(string reservationId, CancellationToken ct = default, long? utilisateurId = null);
}

/// <summary>Règles du stock réservé, sans base (testées seules).</summary>
public static class RegleStockReserveQarib
{
    /// <summary>Nombre maximal de réservations rendues par le central en une lecture sans filtre : à ce nombre ou au-delà, la liste peut être tronquée.</summary>
    public const int ReservationsMaxCentral = 200;

    /// <summary>Date limite provisoire d'une mise de côté tant que le central n'a pas donné celle de la réservation (24 h, comme la réservation) :
    /// couvre l'appel au central et la liaison qui suit.</summary>
    public static readonly TimeSpan DelaiProvisoire = TimeSpan.FromHours(24);

    /// <summary>Date limite d'une mise de côté provisoire gardée après un échec « incertain » (le central a peut-être reçu le jugement) : courte, pour que les boîtes
    /// ne restent pas bloquées à la caisse sans réservation. 15 minutes : largement plus que l'intervalle de la relève (15 secondes par défaut, 5 minutes au plus), qui relie la mise
    /// de côté à la réservation du central ou l'annule (si elle n'a pas été modifiée depuis 15 minutes, jamais pendant que le central peut encore traiter l'envoi) ; la date limite
    /// ne joue que si le central reste injoignable. Bien moins que 24 h.</summary>
    public static readonly TimeSpan DelaiProvisoireIncertain = TimeSpan.FromMinutes(15);

    /// <summary>Alerte au titulaire (sans donnée de patient) : une réservation que le central a annoncée au patient n'a pas pu être mise de côté ici faute de stock.</summary>
    public static string AlerteStockInsuffisant(int produits) =>
        $"Tracodex Qarib : {produits} produit(s) d'une réservation déjà annoncée « en stock » au patient ne sont plus couverts par le stock (boîtes vendues entre-temps) : "
        + "la mise de côté n'a pas été reprise. Vérifiez les réservations Qarib à la caisse.";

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
                r.Lignes.Where(l => l.Quantite > 0).GroupBy(l => l.ProduitId).Select(g => new LigneAMettreDeCote(g.Key, g.Sum(l => l.Quantite))).ToList(),
                r.Lignes.Where(l => l.Quantite > 0).Sum(l => l.Prix * l.Quantite)))
            .ToList();

    /// <summary>
    /// Classe la fin d'une réservation disparue de la liste active du central. Cause lue au central (réservation terminée) : employé (identifiant requis, sinon
    /// inconnu), signalement et compte supprimé gardés distincts, échéance = « echue ». Sans cause : date limite dépassée = « echue », sinon « inconnu »
    /// (décision du titulaire du 2026-12-06).
    /// </summary>
    public static FinReservationQarib ClasserFin(DateTime expireLeUtc, DateTime maintenantUtc, ReservationTerminee? terminee)
    {
        if (terminee is null)
            return expireLeUtc <= maintenantUtc ? new("echue", "echeance", null, null) : new("annulee", "inconnu", null, null);
        return terminee.FinAuteur switch
        {
            "echeance" => new("echue", "echeance", null, terminee.FinLeUtc),
            "patient" => new("annulee", "patient", null, terminee.FinLeUtc),
            "employe" when terminee.FinEmploye is { } e => new("annulee", "employe", e, terminee.FinLeUtc),
            "signalement" => new("annulee", "signalement", null, terminee.FinLeUtc),
            "compte_supprime" => new("annulee", "compte_supprime", null, terminee.FinLeUtc),
            "central" => new("annulee", "central", null, terminee.FinLeUtc),
            _ => new("annulee", "inconnu", null, terminee.FinLeUtc)
        };
    }

    /// <summary>Lignes à mettre de côté : celles « J'ai », regroupées par produit.</summary>
    public static IReadOnlyList<LigneAMettreDeCote> AMettreDeCote(IReadOnlyList<LigneProposee> lignes) =>
        lignes.Where(l => l.EnStock).GroupBy(l => l.ProduitId).Select(g => new LigneAMettreDeCote(g.Key, g.Sum(l => l.Quantite))).ToList();
}

/// <summary>
/// Relève (tâche de fond) : la copie locale suit les réservations ACTIVES du central. Une réservation annulée par le patient, retirée,
/// annulée ou échue là-bas libère le stock ici (décision du titulaire du 2026-12-05 : « si le patient annule, on libère la réservation »).
/// Central injoignable : rien ne change (la date limite libère de toute façon le stock).
/// </summary>
public sealed class SynchroniserStockReserveQarib(IStockReserveQarib stock, IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribReservations client, IHorloge horloge,
    IClientQaribReservationsTerminees? terminees = null)
{
    public async Task<bool> ExecuterAsync(CancellationToken ct = default)
    {
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return false;
        IReadOnlyList<ReservationCentrale> lues;
        var debutLecture = await stock.HeureBaseUtcAsync(ct);   // horloge de la base (comme maj_le) ; une mise de côté reliée après cet instant n'est pas dans la liste lue : elle n'est pas annulée à tort
        try { lues = await client.ReservationsAsync(adresse, null, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is not null) { return false; }
        // Au plus 200 réservations rendues par le central : au-delà, la liste n'est pas complète et rien n'est annulé ici
        var complete = lues.Count < RegleStockReserveQarib.ReservationsMaxCentral;
        await stock.MiroiterAsync(RegleStockReserveQarib.Miroir(lues), listeComplete: complete, ct,
            complete && terminees is not null ? c => LireTermineesAsync(terminees, adresse, horloge, c) : null, lectureDebutUtc: debutLecture);
        return true;
    }

    /// <summary>Réservations terminées des 8 derniers jours, par identifiant : cause des annulations vues à la relève. Central sans cette route ou injoignable : rien (l'heuristique prend le relais).</summary>
    internal static async Task<IReadOnlyDictionary<string, ReservationTerminee>?> LireTermineesAsync(IClientQaribReservationsTerminees client, string adresse, IHorloge horloge, CancellationToken ct)
    {
        try
        {
            var lues = await client.ReservationsTermineesAsync(adresse, horloge.MaintenantUtc.AddDays(-8), ct);
            return lues.GroupBy(t => t.ReservationId).ToDictionary(g => g.Key, g => g.Last());
        }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is not null) { return null; }
        catch (NotSupportedException) { return null; }
    }
}
