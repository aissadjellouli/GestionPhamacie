using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Patients.Qarib;

// ---- Tracodex Qarib, étape « Ordonnance et réservation » (ticket de préparation, 2026-12-05) : réservations actives d'un dossier à l'officine ----
// Après la mise de côté, le pharmacien prépare le sachet et imprime un ticket (prénom, n° de dossier, FIN du code, lignes et prix annoncés, date limite) ; si le
// patient ne vient pas, il annule la réservation sans encaissement. Le central (script 096) tient les réservations : le poste ne garde rien. Le code complet n'arrive
// jamais ici (le central ne le garde qu'en empreinte) : seuls ses 4 derniers caractères servent au ticket. Droit « patients.retirer » (même cycle que le retrait).

/// <summary>Ligne mise de côté à l'officine, avec le nom lu dans le catalogue (prix annoncé par boîte).</summary>
public sealed record LigneReservationQarib(int Ligne, long ProduitId, string Nom, int Quantite, decimal Prix);

/// <summary>Réservation active de l'officine pour un dossier : Role « principale » (code 1) ou « complement » (code 2) ; CodeFin = 4 derniers caractères du code.</summary>
public sealed record ReservationQarib(string ReservationId, string DossierId, string Role, string? Prenom, string? CodeFin, DateTime ExpireLeUtc, IReadOnlyList<LigneReservationQarib> Lignes);

/// <summary>Réservation lue au central : produits désignés par identifiant (le nom vient du catalogue de l'officine).</summary>
public sealed record ReservationCentrale(string ReservationId, string DossierId, string Role, string? Prenom, string? CodeFin, DateTime ExpireLeUtc, IReadOnlyList<LigneRetraitCentrale> Lignes);

/// <summary>Résultat de l'annulation au central : Statut (ok, format, inconnu, deja_retiree, annulee, expiree), état du dossier ensuite et suite du compteur (aucune, rappel, suspension).</summary>
public sealed record ResultatAnnulationCentral(string Statut, string? EtatDossier, string? Suite);

/// <summary>Accès au central pour les réservations d'un dossier (routes <c>/api/v1/patients/dossiers/{id}/reservations</c> et <c>/patients/reservations/{id}/annuler</c>).</summary>
public interface IClientQaribReservations
{
    /// <summary>cloud_poste_patient_reservations : réservations actives de CETTE officine pour ce dossier, ou toutes (200 au plus) si <paramref name="dossierId"/> est null ; liste vide si aucune.</summary>
    Task<IReadOnlyList<ReservationCentrale>> ReservationsAsync(string adresse, string? dossierId, CancellationToken ct = default);
    /// <summary>cloud_poste_patient_reservation_annuler : le patient n'est pas venu (p_employe = identifiant local de l'employé).</summary>
    Task<ResultatAnnulationCentral> AnnulerReservationAsync(string adresse, string reservationId, long employeId, CancellationToken ct = default);
}

/// <summary>Résultat de la lecture des réservations : Ok avec la liste (vide si rien d'actif), ou un statut stable avec son message.</summary>
public sealed record ResultatReservationsQarib(string Statut, string? Message, IReadOnlyList<ReservationQarib> Reservations)
{
    public const string Ok = "ok", Format = "format", CentralIndisponible = "central_indisponible";
    public const string TexteProduitInconnu = "(produit retiré du catalogue)";
}

/// <summary>Réservations actives de l'officine pour un dossier (ou toutes, filtrées par rôle) : de quoi imprimer le ticket de préparation ou annuler. Rien n'est écrit, rien n'est journalisé.</summary>
public sealed class ListerReservationsQarib(IClasseProduitsQarib classes, IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribReservations client, IPermissionService droits,
    IHorloge horloge, IStockReserveQarib? stock = null, IClientQaribReservationsTerminees? terminees = null)
{
    public async Task<ResultatReservationsQarib> ExecuterAsync(string? dossierId, string? role, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsRetirer, "lire les réservations Tracodex Qarib d'une ordonnance", ct);
        if (dossierId is not null && !RegleQarib.DossierIdValide(dossierId)) return new(ResultatReservationsQarib.Format, PrendreDemandeQarib.RefusInconnue, []);
        if (role is not null && role is not ("principale" or "complement")) return new(ResultatReservationsQarib.Format, PrendreDemandeQarib.RefusInconnue, []);
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse)
            return new(ResultatReservationsQarib.CentralIndisponible, CentralVitrine.MessageNonActivee, []);
        IReadOnlyList<ReservationCentrale> lues;
        var debutLecture = stock is not null ? await stock.HeureBaseUtcAsync(ct) : horloge.MaintenantUtc;   // horloge de la base (comme maj_le) ; une mise de côté reliée pendant la lecture n'est pas annulée à tort par la liste lue
        try { lues = await client.ReservationsAsync(adresse, dossierId, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { return new(ResultatReservationsQarib.CentralIndisponible, CentralVitrine.Message(motif), []); }

        // Script 215 : copie locale du stock mis de côté tenue à jour à chaque lecture (liste complète : réservations disparues annulées ici)
        if (stock is not null)
        {
            // Liste complète seulement sans filtre de dossier ET sous le plafond de 200 du central (même garde que la relève) : sinon rien n'est annulé ici
            var complete = dossierId is null && lues.Count < RegleStockReserveQarib.ReservationsMaxCentral;
            await stock.MiroiterAsync(RegleStockReserveQarib.Miroir(lues), listeComplete: complete, ct,
                complete && terminees is not null ? c => SynchroniserStockReserveQarib.LireTermineesAsync(terminees, adresse, horloge, c) : null, horloge.MaintenantUtc, debutLecture);
        }
        var noms = (await classes.LireAsync(lues.SelectMany(r => r.Lignes).Select(l => l.ProduitId).Distinct().ToList(), ct)).ToDictionary(p => p.Id, p => p.Nom);
        var reservations = lues.Where(r => RegleRetraitQarib.ReservationIdValide(r.ReservationId) && (role is null || r.Role == role))
            .Select(r => new ReservationQarib(r.ReservationId, r.DossierId, r.Role, RegleQarib.TexteAffichable(r.Prenom, 60), CodeFinValide(r.CodeFin), r.ExpireLeUtc,
                r.Lignes.OrderBy(l => l.Ligne).Select(l => new LigneReservationQarib(l.Ligne, l.ProduitId, noms.GetValueOrDefault(l.ProduitId) ?? ResultatReservationsQarib.TexteProduitInconnu, l.Quantite, l.Prix)).ToList()))
            .ToList();
        return new(ResultatReservationsQarib.Ok, null, reservations);
    }

    /// <summary>Fin du code : 4 caractères de l'alphabet des codes (sans I, L, O ni U), sinon rien (le ticket n'invente rien).</summary>
    public static string? CodeFinValide(string? fin) => fin is { Length: 4 } && fin.All(c => c is (>= '0' and <= '9') or (>= 'A' and <= 'H') or 'J' or 'K' or 'M' or 'N' or (>= 'P' and <= 'T') or (>= 'V' and <= 'Z')) ? fin : null;
}

/// <summary>Résultat de l'annulation : statut stable et message clair ; jamais le code, jamais de donnée du patient.</summary>
public sealed record ResultatAnnulationReservationQarib(string Statut, string? Message, string? Suite)
{
    public const string Ok = "ok", Format = "format", Inconnu = "inconnu", DejaRetiree = "deja_retiree", Annulee = "annulee", Expiree = "expiree", CentralIndisponible = "central_indisponible";
}

/// <summary>
/// Annulation d'une réservation non encaissée : « le patient n'est pas venu ». Le sachet est défait, la mise de côté levée, le code invalidé, la réservation prend le motif
/// « non retirée », le patient est prévenu dans Qarib et compte une réservation non retirée (rappel au 3e, suspension des réservations au 5e en 30 jours : réglages du central).
/// Droit « patients.retirer ». Journal « patient_reservation_annulee » : réservation, suite du compteur ; ni le prénom, ni le code, ni un produit.
/// </summary>
public sealed class AnnulerReservationQarib(IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribReservations client, IPermissionService droits, IHorloge horloge, IJournal journal,
    IStockReserveQarib? stock = null)
{
    public const string Action = "patient_reservation_annulee";

    public const string MessageInconnu = "Cette réservation n'est plus connue du serveur central pour cette officine.";
    public const string MessageDejaRetiree = "Cette réservation a déjà été retirée : elle ne peut plus être annulée.";
    public const string MessageAnnulee = "Cette réservation est déjà annulée.";
    public const string MessageExpiree = "Cette réservation est arrivée à échéance : elle est déjà comptée comme non retirée.";
    public const string MessageFormat = "Réservation invalide.";

    public async Task<ResultatAnnulationReservationQarib> ExecuterAsync(string reservationId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsRetirer, "annuler une réservation Tracodex Qarib non retirée", ct);
        if (!RegleRetraitQarib.ReservationIdValide(reservationId)) return new(ResultatAnnulationReservationQarib.Format, MessageFormat, null);
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse)
            return new(ResultatAnnulationReservationQarib.CentralIndisponible, CentralVitrine.MessageNonActivee, null);
        ResultatAnnulationCentral r;
        try { r = await client.AnnulerReservationAsync(adresse, reservationId, utilisateurId, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { return new(ResultatAnnulationReservationQarib.CentralIndisponible, CentralVitrine.Message(motif), null); }

        // Script 215 : annulée, déjà annulée ou échue au central : le stock mis de côté redevient vendable ici
        if (stock is not null && r.Statut is "ok" or "annulee" or "expiree" or "inconnu") await stock.AnnulerAsync(reservationId, ct, r.Statut == "ok" ? utilisateurId : null);
        switch (r.Statut)
        {
            case "ok":
                await journal.EcrireAsync(utilisateurId, Action, "patient_reservation_locale", null,
                    new Dictionary<string, object?> { ["reservation"] = reservationId, ["suite"] = r.Suite is "rappel" or "suspension" ? r.Suite : "aucune" }, Permissions.PatientsRetirer, ct);
                return new(ResultatAnnulationReservationQarib.Ok, null, r.Suite is "rappel" or "suspension" ? r.Suite : "aucune");
            case "inconnu": return new(ResultatAnnulationReservationQarib.Inconnu, MessageInconnu, null);
            case "deja_retiree": return new(ResultatAnnulationReservationQarib.DejaRetiree, MessageDejaRetiree, null);
            case "annulee": return new(ResultatAnnulationReservationQarib.Annulee, MessageAnnulee, null);
            case "expiree": return new(ResultatAnnulationReservationQarib.Expiree, MessageExpiree, null);
            default: return new(ResultatAnnulationReservationQarib.Format, MessageFormat, null);
        }
    }
}
