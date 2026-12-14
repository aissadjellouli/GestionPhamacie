namespace Pharma.Shared;

// ---- Tracodex Qarib, étape « Ordonnance et réservation » (lot C5) : routes du serveur central pour le poste d'une officine ----
// Certificat client et jeton court de l'officine, comme GET /api/v1/gardes ; l'officine est celle du certificat (jamais un champ de la demande). Réponses 200 avec un
// « statut » stable pour tout résultat métier (candidat, prise, etat, inconnu...), 401 certificat ou jeton refusé, 400 identifiant ou corps invalide, 404 service
// absent, 413 corps trop gros, 429 limite, 503 base saturée. Aucune donnée de santé dans les journaux ; wilaya toujours avec son code ET son nom.

/// <summary>GET /api/v1/patients/etat : service ouvert, charte exigée et courante, officine adhérente, délais réglés par l'éditeur (minutes).</summary>
public sealed record EtatQaribCentralDto(bool ServiceOuvert, int? CharteVersionExigee, int? CharteVersionCourante, bool OfficineAdherente,
    int DelaiChoixMinutes, int DelaiPropositionMinutes, int DelaiConfirmationMinutes);

/// <summary>GET /api/v1/patients/charte?langue= : texte de la version courante et empreinte SHA-256 ; 404 si aucune version n'est publiée.</summary>
public sealed record CharteQaribCentralDto(int Version, string Langue, string Texte, string Empreinte);

/// <summary>
/// Un élément de la file de l'officine (GET /api/v1/patients/file?depuis=). Type : ordonnance, proposition, complement, retrait ou effacement.
/// LibellePatient : « Patient 4F2A » propre à l'officine ; jamais le pseudonyme, jamais de téléphone.
/// </summary>
public sealed record ElementFileQaribCentralDto(string Type, Guid DossierId, long? ComplementId, Guid? ReservationId, string? LibellePatient, string? Prenom, int? RangChoix,
    string? CleId, string? EnveloppeEmpreinte, int? TailleOctets, DateTimeOffset? EffacerAvant, string? Etat, DateTimeOffset? Echeance, DateTimeOffset ModifieLe);

public sealed record FileQaribCentralDto(List<ElementFileQaribCentralDto> Elements);

/// <summary>POST /api/v1/patients/dossiers/{id}/accuse : empreinte SHA-256 (hexadécimal) de l'enveloppe rangée ; le central efface alors son exemplaire.</summary>
public sealed record AccuseEnveloppeQaribRequete(string Empreinte);

/// <summary>Réponse simple : statut stable (ok, inconnu, etat, prise, format, empreinte, deja, efface, limite, ferme...).</summary>
public sealed record StatutQaribCentralDto(string Statut);

/// <summary>POST /api/v1/patients/dossiers/{id}/prendre : l'employé (identifiant local) prend le dossier pour 15 minutes.</summary>
public sealed record PrendreQaribRequete(long Employe);

/// <summary>POST /api/v1/patients/dossiers/{id}/juger : conforme, ou non conforme avec un motif de la liste fermée ; commentaire exigé pour « falsification ».</summary>
public sealed record JugerQaribRequete(string Decision, string? Motif, long Employe, bool BasculeAuto, string? Commentaire);

public sealed record JugerQaribCentralDto(string Statut, string? EtatDossier, bool? Compte);

/// <summary>Ligne désignée par le pharmacien (produit de son catalogue) ; ProduitId absent : ligne à voir au comptoir. Jamais de prix (2026-12-13).</summary>
public sealed record LigneQaribCentralRequete(string Libelle, int Quantite, long? ProduitId, bool Disponible);

/// <summary>POST /api/v1/patients/dossiers/{id}/lignes : 1 à 30 lignes.</summary>
public sealed record DesignerLignesQaribRequete(List<LigneQaribCentralRequete> Lignes, long Employe);

public sealed record DesignerLignesQaribCentralDto(string Statut, string? EtatDossier, int? NbDisponibles, int? NbManquants, int? NbAVoirComptoir);

/// <summary>POST /api/v1/patients/dossiers/{id}/signaler : motif (falsification, trafic, menace, autre) et commentaire de 3 à 500 caractères (jamais journalisé).</summary>
public sealed record SignalerQaribRequete(string Motif, string? Commentaire, long Employe);

public sealed record SignalerQaribCentralDto(string Statut, long? SignalementId);

/// <summary>Refus à la réception sans ouvrir la photo (script central 099) : motif de la liste fermée, employé local. Statuts : ok, format, inconnu, ouverte.</summary>
public sealed record DeclinerQaribRequete(string Motif, long Employe);
public sealed record DeclinerQaribCentralDto(string Statut);

/// <summary>Ligne manquante : numéro, libellé de l'ordonnance, quantité, clé produit commune.</summary>
public sealed record LigneManquanteQaribCentralDto(int Ligne, string Libelle, int Quantite, string? Cle);

/// <summary>Officine proposable : wilaya avec son code ET son nom ; Lignes = numéros des lignes qu'elle peut couvrir.</summary>
public sealed record OfficineProposableQaribCentralDto(Guid OfficineId, string Nom, string? Adresse, string? Commune, string? WilayaCode, string? WilayaNom, decimal? DistanceKm,
    bool EstChoixPatient, int? RangChoix, string? Reseau, int NbLignes, bool CouvreTout, bool HorsWilaya, List<int> Lignes);

/// <summary>GET /api/v1/patients/dossiers/{id}/officines-proposables : statut (ok, inconnu, etat), manquants, échéance de la proposition, officines (vides si le dossier n'est plus en proposition).</summary>
public sealed record PropositionQaribCentralDto(string Statut, DateTimeOffset? Echeance, List<LigneManquanteQaribCentralDto> Manquants, List<OfficineProposableQaribCentralDto> Officines);

/// <summary>POST /api/v1/patients/dossiers/{id}/proposer.</summary>
public sealed record ProposerQaribCentralRequete(Guid OfficineId, long Employe);

public sealed record ProposerQaribCentralDto(string Statut, string? EtatComplement, string? AccordRequis);

/// <summary>Complément à confirmer : prénom seulement, jamais la photo (T9).</summary>
public sealed record ComplementQaribCentralDto(long ComplementId, Guid DossierId, string? LibellePatient, string Prenom, string Etat, DateTimeOffset RecuLe, DateTimeOffset? Echeance,
    List<LigneManquanteQaribCentralDto> Lignes);

public sealed record ComplementsQaribCentralDto(List<ComplementQaribCentralDto> Complements);

/// <summary>Ligne mise de côté par l'officine du complément : numéro de la ligne demandée, produit de son catalogue. Jamais de prix (2026-12-13).</summary>
public sealed record LigneReponseQaribRequete(int Ligne, long ProduitId);

/// <summary>POST /api/v1/patients/complements/{id}/repondre : confirmation (lignes) ou refus (motif : rupture, ferme, autre).</summary>
public sealed record RepondreComplementQaribRequete(bool Confirme, string? Motif, List<LigneReponseQaribRequete>? Lignes, long Employe);

public sealed record RepondreComplementQaribCentralDto(string Statut, string? EtatDossier);

/// <summary>POST /api/v1/patients/retrait/ouvrir : code saisi ou scanné ; codes faux comptés par officine.</summary>
public sealed record RetraitOuvrirQaribRequete(string Code);

/// <summary>Ligne mise de côté lue au central : produit, quantité. Aucun prix (2026-12-13).</summary>
public sealed record LigneRetraitQaribCentralDto(int Ligne, long ProduitId, int Quantite);

public sealed record RetraitOuvrirQaribCentralDto(string Statut, Guid? ReservationId, string? Role, string? Prenom, DateTimeOffset? ExpireLe, List<LigneRetraitQaribCentralDto> Lignes);

/// <summary>POST /api/v1/patients/retrait/consommer : encaissement fait ; Reference : identifiant de la vente (idempotence).</summary>
public sealed record RetraitConsommerQaribRequete(Guid ReservationId, string Reference, long Employe);

/// <summary>POST /api/v1/patients/activation/lecture et /activation : jeton lu dans le QR (jamais journalisé, jamais gardé).</summary>
public sealed record ActivationQaribRequete(string Jeton, long Employe);

/// <summary>Réponse de la lecture : statut (ok ou code stable du service patient : code_inconnu, code_expire, code_utilise, compte_non_activable, limite, ferme), prénom et 4 derniers chiffres.</summary>
public sealed record ActivationLueQaribCentralDto(string Statut, string? Prenom, string? QuatreDerniers);

// ---- Ticket de préparation et annulation sans encaissement (script central 096, 2026-12-05) ----

/// <summary>Réservation active de l'officine pour un dossier : fin du code (4 caractères), limite de retrait, lignes mises de côté (sans prix : Qarib ne donne jamais de prix, script central 137).</summary>
public sealed record ReservationQaribCentralDto(Guid ReservationId, Guid DossierId, string Role, string? Prenom, string? CodeFin, DateTimeOffset ExpireLe, List<LigneRetraitQaribCentralDto> Lignes);

/// <summary>GET /api/v1/patients/dossiers/{id}/reservations (un dossier) ou GET /api/v1/patients/reservations (toutes, 200 au plus) : Statut « ok » (réservations actives) ou « aucune ».</summary>
public sealed record ReservationsQaribCentralDto(string Statut, List<ReservationQaribCentralDto> Reservations);

/// <summary>POST /api/v1/patients/reservations/{id}/annuler : le patient n'est pas venu retirer sa réservation ; Employe : identifiant local de l'employé.</summary>
public sealed record AnnulerReservationQaribRequete(long Employe);

/// <summary>Statut : ok, format, inconnu, deja_retiree, annulee, expiree. EtatDossier : état du dossier après l'annulation ; Suite : aucune, rappel ou suspension (compteur des non retirées).</summary>
public sealed record AnnulerReservationQaribCentralDto(string Statut, string? EtatDossier, string? Suite);

// ---- Réservations terminées (script central 101, 2026-12-06) : pourquoi une réservation n'est plus active ----

/// <summary>Réservation annulée ou échue de l'officine : Etat « annulee » ou « expiree » ; FinAuteur : patient, employe, echeance, signalement, compte_supprime, central ou inconnu ; FinEmploye : identifiant local de l'employé (employe ou signalement) ; jamais le prénom, le code ni les lignes.</summary>
public sealed record ReservationTermineeQaribCentralDto(Guid ReservationId, Guid DossierId, string Etat, string FinAuteur, long? FinEmploye, DateTimeOffset FinLe);

/// <summary>GET /api/v1/patients/reservations/terminees?depuis= : réservations de CETTE officine terminées depuis la date (8 jours par défaut, 31 au plus, 200 au plus), les plus récentes d'abord.</summary>
public sealed record ReservationsTermineesQaribCentralDto(List<ReservationTermineeQaribCentralDto> Reservations);
