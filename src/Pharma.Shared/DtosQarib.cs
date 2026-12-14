namespace Pharma.Shared;

// ---- Tracodex Qarib, étape « Ordonnance et réservation » (lot L1, script 212) : API locale du poste, routes /api/patients/qarib ----
// Heures en UTC avec décalage (DateTimeOffset). Aucune donnée de santé ni numéro de téléphone : « Patient 4F2A » et un prénom seulement.

/// <summary>Réglage local : interrupteur, validité d'une réservation (120 à 2 880 minutes), réserve de boîtes (vide : stock minimum du produit, sinon 2), accord du titulaire.</summary>
public sealed record ReglageQaribDto(bool Active, int DelaiRetraitMinutes, int? ReserveBoites, bool Accord, int? CharteVersion, DateTimeOffset? AccordLe, string? AccordPar,
    DateTimeOffset? RetraitLe);

/// <summary>Clé publique Qarib de l'officine en service (la clé privée ne sort jamais du PC serveur).</summary>
public sealed record CleQaribDto(string CleId, string ClePublique, int Version, DateTimeOffset CreeLe);

/// <summary>GET /api/patients/qarib/etat : réglage, clé en service et nombre d'ordonnances à juger.</summary>
/// <summary>GET /api/patients/qarib/compteur : nombre d'ordonnances à juger et échéance la plus proche, pour tous les postes (aucune donnée du patient, 2026-12-05).</summary>
public sealed record CompteurQaribDto(int AJuger, DateTimeOffset? ProchaineEcheance);

public sealed record EtatQaribDto(ReglageQaribDto Reglage, CleQaribDto? Cle, int AJuger);

/// <summary>PUT /api/patients/qarib/reglage (titulaire).</summary>
public sealed record ReglageQaribRequete(bool Active, int DelaiRetraitMinutes, int? ReserveBoites);

/// <summary>POST /api/patients/qarib/cle et /retrait-accord (titulaire, mot de passe ressaisi).</summary>
public sealed record MotDePasseQaribRequete(string? MotDePasse);

/// <summary>GET /api/patients/qarib/charte (titulaire) : charte lue au serveur central.</summary>
public sealed record CharteQaribDto(int Version, string Langue, string Texte, string Empreinte);

/// <summary>POST /api/patients/qarib/accord (titulaire) : version et empreinte de la charte lue, mot de passe ressaisi.</summary>
public sealed record AccordQaribRequete(int Version, string? Empreinte, string? Langue, string? MotDePasse);

/// <summary>Une ligne de la file (DeclinaisonEnCours : un collègue la décline en ce moment, retenue de refus de 10 minutes) : état « a_juger », « prise », « jugee_conforme » ou « effacee » ; rang du choix du patient (1 à 3) ; échéance de réponse (compte à rebours).</summary>
public sealed record DemandeQaribDto(string DossierId, int RangChoix, string Pseudonyme, string Prenom, string Etat, DateTimeOffset RecueLe, DateTimeOffset? EcheanceReponse,
    DateTimeOffset EffacerAvant, string? PrisPar, DateTimeOffset? PriseJusqua, string? Jugement, string? MotifRefus, bool DeclinaisonEnCours = false);

/// <summary>POST …/prendre : accordée, ou déjà prise par un autre employé jusqu'à une heure.</summary>
public sealed record PriseQaribDto(bool Accordee, string? PrisPar, DateTimeOffset? PriseJusqua);

/// <summary>Une page de la photo (déchiffrée en mémoire, jamais enregistrée) : type MIME et contenu en base64.</summary>
public sealed record PageOrdonnanceQaribDto(string TypeMime, string Donnees);

/// <summary>GET …/image : pages de l'ordonnance, réponse « no-store ».</summary>
public sealed record OrdonnanceOuverteQaribDto(string DossierId, string Pseudonyme, string Prenom, List<PageOrdonnanceQaribDto> Pages);

/// <summary>Ligne désignée par le pharmacien : produit du catalogue, quantité, en stock ou non. Jamais de prix : Qarib ne donne aucun prix (décision du titulaire du 2026-12-13).</summary>
public sealed record LigneQaribRequete(long ProduitId, int Quantite, bool EnStock);

/// <summary>POST …/lignes/controle : lignes désignées.</summary>
public sealed record ControleLignesQaribRequete(List<LigneQaribRequete>? Lignes);

/// <summary>Produit classé psychotrope ou sensible (colonnes produit.classe et produit.sensible).</summary>
public sealed record ProduitSensibleQaribDto(long ProduitId, string Nom, string Classe, bool Sensible);

/// <summary>Réponse du contrôle : Basculer vrai = le poste passe en jugement « psychotrope ou sensible » (aucun choix « conforme »).</summary>
public sealed record ControleLignesQaribDto(bool Basculer, List<ProduitSensibleQaribDto> Produits);

/// <summary>POST …/juger : conforme avec ses lignes, ou non conforme avec son motif (illisible, expiree, incomplete, psychotrope_sensible, falsification) ; Confirme exigé pour « psychotrope_sensible ».</summary>
public sealed record JugementQaribRequete(bool Conforme, string? Motif, List<LigneQaribRequete>? Lignes, bool Confirme);

/// <summary>Résultat d'un jugement ou d'un signalement : Statut « ok » ou « central_indisponible » (rien n'a changé) ; PhotoEffacee ; CentralPrevenu (faux seulement pour un refus psychotrope fait sans réseau).</summary>
public sealed record ResultatJugementQaribDto(string Statut, bool PhotoEffacee, bool CentralPrevenu, string? Motif, string? Message);

/// <summary>POST …/signaler : motif (falsification, trafic, usurpation, autre) et commentaire de 500 caractères au plus, sans donnée de santé.</summary>
public sealed record SignalementQaribRequete(string? Motif, string? Commentaire);

/// <summary>Refus à la réception sans ouvrir la photo (script 216) : motif de la liste fermée, commentaire obligatoire pour « autre ».</summary>
public sealed record RefusQaribLocalRequete(string? Motif, string? Commentaire);
public sealed record ResultatRefusQaribDto(string Statut, string? Message);
public sealed record SuiviRefusQaribDto(long UtilisateurId, string Employe, int Jour, int Semaine, int Mois, Dictionary<string, int> ParMotif);
public sealed record RefusQaribDto(long Id, string DossierId, string Employe, string? Poste, string Motif, string? Commentaire, DateTimeOffset RefuseLe);
public sealed record RefusQaribPageDto(List<SuiviRefusQaribDto> Suivi, List<RefusQaribDto> Derniers, int Total, int Numero, int Taille, int SeuilJour, int SeuilSemaine);

// ---- Proposition d'officine, compléments à confirmer, activation d'un compte au comptoir (lots E1 et E3 du poste ; DTO déplacés de Pharma.Desktop) ----
// Aucune donnée de santé : prénom, pseudonyme, produits manquants identifiés. Wilaya toujours avec son code ET son nom.

/// <summary>Officine qui peut compléter l'ordonnance : le 2e ou 3e choix du patient (Origine « choix_patient », RangChoix 2 ou 3) ou une officine de mes réseaux (« reseau »). HorsWilaya : l'accord du patient sera demandé par le serveur central.</summary>
public sealed record OfficineProposableQaribDto(string OfficineId, string Nom, string Commune, int WilayaCode, string WilayaNom, double? DistanceKm, string Origine, int? RangChoix,
    bool HorsWilaya = false, bool CouvreTout = false, int NbLignes = 0);

/// <summary>Ligne d'un complément à confirmer : numéro de ligne, produit du catalogue retrouvé (vide si inconnu), quantité. Jamais de prix (2026-12-13).</summary>
public sealed record LigneComplementQaribDto(long? ProduitId, string Produit, int Quantite, int Ligne = 0);

/// <summary>GET …/demandes/{id}/officines-proposables : candidates, produits manquants et échéance de la proposition (15 min, réglable au central).</summary>
public sealed record PropositionsQaribDto(List<OfficineProposableQaribDto> Officines, List<LigneComplementQaribDto> Manquants, DateTimeOffset? EcheanceProposition);

/// <summary>POST …/demandes/{id}/proposer : identifiant (uuid) de l'officine choisie.</summary>
public sealed record ProposerQaribRequete(string OfficineId);

/// <summary>Réponse de la proposition : EtatComplement « attente_patient » (le patient doit accepter) ou « en_confirmation » ; AccordRequis « proposition », « hors_wilaya » ou vide.</summary>
public sealed record PropositionFaiteQaribDto(string? EtatComplement, string? AccordRequis);

/// <summary>Un complément à confirmer : prénom du patient (jamais la photo), produits manquants, échéance de réponse (30 min).</summary>
public sealed record ComplementQaribDto(string ComplementId, string Prenom, string Etat, DateTimeOffset RecuLe, DateTimeOffset? EcheanceConfirmation, List<LigneComplementQaribDto> Lignes,
    string? DossierId = null);

/// <summary>Ligne mise de côté en confirmant : numéro de ligne du complément, produit du catalogue. Jamais de prix (2026-12-13).</summary>
public sealed record LigneReponseComplementQaribRequete(int Ligne, long ProduitId);

/// <summary>POST …/complements/{id}/repondre : confirmation (Lignes obligatoires) ou refus avec son motif (rupture, ferme, autre).</summary>
public sealed record ReponseComplementQaribRequete(bool Confirme, string? Motif, List<LigneReponseComplementQaribRequete>? Lignes = null);

/// <summary>Réponse d'un complément : état du dossier au central après la réponse.</summary>
public sealed record ReponseComplementQaribDto(string? EtatDossier);

/// <summary>POST …/activation/lire : contenu du QR présenté par le patient (« QARIB-ACT: » + 22 caractères) ; rend le prénom et les 4 derniers chiffres du téléphone.</summary>
public sealed record LireActivationQaribRequete(string Qr);

/// <summary>ActivationId : billet opaque (10 minutes, lié à l'employé qui a scanné) ; le jeton du QR ne revient jamais au poste.</summary>
public sealed record ActivationQaribLueDto(string ActivationId, string Prenom, string QuatreDerniers);

/// <summary>POST …/activation/decider : confirmer ou refuser l'activation du compte au comptoir.</summary>
public sealed record DeciderActivationQaribRequete(string ActivationId, bool Accepte);

// ---- Retrait par code à la caisse (lot E3) : POST /api/patients/qarib/retrait/ouvrir ----

/// <summary>Code saisi ou lu dans le QR de retrait (le code de 8 caractères, rien d'autre). Jamais journalisé, jamais gardé.</summary>
public sealed record RetraitOuvrirQaribLocalRequete(string? Code);

/// <summary>Ligne mise de côté : produit du catalogue de l'officine, quantité. Aucun prix : le prix est celui de la caisse, décidé au comptoir (2026-12-13).</summary>
public sealed record LigneRetraitQaribDto(int Ligne, long ProduitId, string Nom, int Quantite);

/// <summary>Réservation ouverte : prénom du patient (jamais son nom ni son téléphone), fin de validité, lignes.</summary>
public sealed record RetraitQaribDto(string ReservationId, string? Prenom, DateTimeOffset ExpireLe, List<LigneRetraitQaribDto> Lignes);

/// <summary>Statut : ok, inactif, format, inconnu, autre_officine, deja_retiree, expiree, annulee, limite, psychotrope, produit_inconnu, central_indisponible. Message clair si pas « ok ».</summary>
public sealed record ResultatRetraitQaribDto(string Statut, string? Message, RetraitQaribDto? Retrait);

/// <summary>
/// Forme d'un code de retrait (8 caractères, alphabet sans I, L, O ni U), pour que le poste n'envoie à l'API que ce qui peut être un code : même normalisation que
/// le serveur (espaces et tirets retirés, majuscules, O devient 0, I et L deviennent 1). Le serveur recontrôle toujours.
/// </summary>
public static class FormeCodeRetraitQarib
{
    public static string? Normaliser(string? saisie)
    {
        if (string.IsNullOrWhiteSpace(saisie) || saisie.Length > 40) return null;
        var t = new string(saisie.Where(c => !char.IsWhiteSpace(c) && c != '-').ToArray()).ToUpperInvariant().Replace('O', '0').Replace('I', '1').Replace('L', '1');
        return t.Length == 8 && t.All(c => c is (>= '0' and <= '9') or (>= 'A' and <= 'H') or 'J' or 'K' or 'M' or 'N' or (>= 'P' and <= 'T') or (>= 'V' and <= 'Z')) ? t : null;
    }
}

// ---- Ticket de préparation et annulation sans encaissement (2026-12-05) : GET …/demandes/{id}/reservations (un dossier) ou GET …/reservations (toutes), POST …/reservations/{id}/annuler (droit « patients.retirer ») ----

/// <summary>
/// Réservation active de l'officine pour une ordonnance : prénom du patient (jamais son nom ni son téléphone), FIN du code de retrait (4 caractères : le code complet
/// n'existe pas au poste), limite de retrait, lignes mises de côté (sans prix : Qarib ne donne jamais de prix, script central 137). Role : « principale » (code 1) ou « complement » (code 2).
/// </summary>
public sealed record ReservationQaribDto(string ReservationId, string DossierId, string Role, string? Prenom, string? CodeFin, DateTimeOffset ExpireLe, List<LigneRetraitQaribDto> Lignes);

/// <summary>Statut : ok (liste, éventuellement vide), format, central_indisponible. Message clair si pas « ok ».</summary>
public sealed record ReservationsQaribDto(string Statut, string? Message, List<ReservationQaribDto> Reservations);

/// <summary>Statut : ok, format, inconnu, deja_retiree, annulee, expiree, central_indisponible. Suite (si ok) : aucune, rappel ou suspension (réservations non retirées).</summary>
public sealed record ResultatAnnulationReservationQaribDto(string Statut, string? Message, string? Suite);

