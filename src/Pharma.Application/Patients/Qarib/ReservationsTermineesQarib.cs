namespace Pharma.Application.Patients.Qarib;

// ---- Tracodex Qarib, statistiques (lot 4, script central 101) : pourquoi une réservation n'est plus active ----
// Le central ne rend dans la liste des réservations que les actives : une réservation annulée ou échue « disparaît » sans cause. Cette lecture, séparée de
// IClientQaribReservations, rend les réservations terminées de l'officine avec l'auteur de la fin ; le journal statistique du poste (lot 3) s'en sert pour
// noter la vraie cause. Aucune donnée du patient : ni prénom, ni code, ni lignes.

/// <summary>Réservation terminée au central : Etat « annulee » ou « expiree » ; FinAuteur : patient, employe, echeance, signalement, compte_supprime, central ou inconnu ; FinEmploye : identifiant local de l'employé (employe ou signalement).</summary>
public sealed record ReservationTerminee(string ReservationId, string DossierId, string Etat, string FinAuteur, long? FinEmploye, DateTime FinLeUtc);

/// <summary>Lecture des réservations terminées de l'officine (route <c>/api/v1/patients/reservations/terminees</c>).</summary>
public interface IClientQaribReservationsTerminees
{
    /// <summary>cloud_poste_patient_reservations_terminees : réservations de CETTE officine annulées ou échues depuis <paramref name="depuisUtc"/> (8 jours par défaut, 31 au plus, 200 au plus), les plus anciennes d'abord.
    /// Un central sans cette route (script 101 non passé) lève une <c>ServeurCentralException</c> : l'appelant retombe sur l'auteur « inconnu ».</summary>
    Task<IReadOnlyList<ReservationTerminee>> ReservationsTermineesAsync(string adresse, DateTime? depuisUtc, CancellationToken ct = default);
}
