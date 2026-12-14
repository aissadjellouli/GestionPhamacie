using Pharma.Application.Commun;

namespace Pharma.Application.Patients.Qarib;

// ---- Tracodex Qarib, étape « Ordonnance et réservation » (lot L1, script 212) : ports de l'officine ----

/// <summary>Réglage local (une ligne, table patient_reglage) : interrupteur, validité d'une réservation, réserve, accord du titulaire.</summary>
public sealed record ReglageQarib(bool Active, int DelaiRetraitMinutes, int? ReserveBoites, bool Accord, int? CharteVersion, DateTime? AccordLeUtc, string? AccordParNom,
    DateTime? RetraitLeUtc)
{
    public static readonly ReglageQarib Vide = new(false, RegleQarib.DelaiRetraitDefautMinutes, null, false, null, null, null, null);
}

/// <summary>Clé publique de l'officine (la clé privée n'est jamais en base).</summary>
public sealed record CleQarib(string CleId, string ClePublique, int Version, DateTime CreeLeUtc, DateTime? RetireeLeUtc);

/// <summary>Demande reçue du central, avant rangement : métadonnées en clair (jamais le nom ni le téléphone) et enveloppe chiffrée.</summary>
public sealed record DemandeRecue(string DossierId, int RangChoix, string CleId, string Pseudonyme, string Prenom, byte[] Enveloppe, string EmpreinteHex,
    DateTime RecueLeUtc, DateTime EffacerAvantUtc, DateTime? EcheanceReponseUtc);

/// <summary>Une ligne de la file des ordonnances (aucune enveloppe).</summary>
public sealed record DemandeQarib(string DossierId, int RangChoix, string Pseudonyme, string Prenom, string Etat, DateTime RecueLeUtc, DateTime? EcheanceReponseUtc,
    DateTime EffacerAvantUtc, string? PrisParNom, DateTime? PriseJusquaUtc, string? Jugement, string? MotifRefus, long? PrisParId = null);

/// <summary>Résultat d'une prise (verrou) : accordée, ou déjà prise par un autre jusqu'à une heure donnée.</summary>
public sealed record ResultatPrise(bool Accordee, string? PrisParNom, DateTime? PriseJusquaUtc);

/// <summary>Accès à la base de l'officine pour Qarib (script 212). Les écritures qui journalisent le font dans leur transaction.</summary>
public interface IQaribDepot
{
    Task<ReglageQarib> LireReglageAsync(CancellationToken ct = default);
    /// <summary>Crée la ligne au besoin ; l'accord ne change pas.</summary>
    Task EnregistrerReglageAsync(bool active, int delaiRetraitMinutes, int? reserveBoites, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    Task EnregistrerAccordAsync(int charteVersion, string charteEmpreinte, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Retire l'accord (et coupe l'interrupteur) ; faux s'il n'y avait pas d'accord.</summary>
    Task<bool> RetirerAccordAsync(long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);

    Task<CleQarib?> LireCleEnServiceAsync(CancellationToken ct = default);
    Task<IReadOnlyList<CleQarib>> ListerClesAsync(CancellationToken ct = default);
    /// <summary>Retire la clé en service (si elle existe) et enregistre la nouvelle, dans une seule transaction avec le journal.</summary>
    Task EnregistrerCleAsync(string cleId, string clePublique, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Enveloppes non effacées chiffrées avec cette clé.</summary>
    Task<int> CompterEnveloppesAsync(string cleId, CancellationToken ct = default);

    /// <summary>Range une demande reçue ; faux si le dossier est déjà connu (reçu deux fois : rien n'est réécrit).</summary>
    Task<bool> RecevoirAsync(DemandeRecue demande, CancellationToken ct = default);
    Task<Page<DemandeQarib>> ListerAsync(string? etat, DemandePage page, CancellationToken ct = default);
    Task<DemandeQarib?> LireAsync(string dossierId, CancellationToken ct = default);
    /// <summary>Enveloppe et identifiant de clé ; null si le dossier est inconnu ou effacé.</summary>
    Task<(byte[] Enveloppe, string CleId)?> LireEnveloppeAsync(string dossierId, CancellationToken ct = default);
    /// <summary>Prend le dossier pour <paramref name="minutes"/> minutes s'il est libre, déjà pris par cet employé, ou si la prise d'un autre est échue.</summary>
    Task<ResultatPrise> PrendreAsync(string dossierId, long utilisateurId, int minutes, DateTime maintenantUtc, CancellationToken ct = default);
    Task<bool> RelacherAsync(string dossierId, long utilisateurId, CancellationToken ct = default);
    /// <summary>Vrai si l'employé tient la prise (non échue) de ce dossier non effacé, état « prise ». La retenue d'un refus à la réception
    /// (état resté « à juger ») ne compte pas : celui qui décline sans ouvrir ne peut pas ouvrir la photo.</summary>
    Task<bool> PriseParAsync(string dossierId, long utilisateurId, DateTime maintenantUtc, CancellationToken ct = default);
    Task EcrireOuvertureAsync(string dossierId, long utilisateurId, string? poste, string action, CancellationToken ct = default);
    /// <summary>Jugement conforme : état « jugee_conforme » (la photo reste jusqu'à l'échéance). Journal dans la même transaction.</summary>
    Task<bool> MarquerConformeAsync(string dossierId, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Jugement non conforme : photo effacée, jugement et motif gardés. Journal dans la même transaction.</summary>
    /// <param name="parSignalement">Vrai pour un signalement (statistiques : événement « signalee » seul) ; faux pour un refus de jugement (« non_conforme » avec son motif).</param>
    Task<bool> RefuserAsync(string dossierId, long utilisateurId, string motif, JournalDansTransaction journal, CancellationToken ct = default, bool parSignalement = false);
    Task<bool> EffacerAsync(string dossierId, CancellationToken ct = default);
    Task<int> PurgerAsync(DateTime maintenantUtc, CancellationToken ct = default);
    /// <summary>
    /// Même purge, avec le nombre de lignes supprimées 30 jours après leur effacement (carnet des opérations, script 253) ; sans
    /// implémentation propre (doublures de tests) : enveloppes seulement.
    /// </summary>
    async Task<(int Enveloppes, int Lignes)> PurgerDetailAsync(DateTime maintenantUtc, CancellationToken ct = default) => (await PurgerAsync(maintenantUtc, ct), 0);
    /// <summary>
    /// Filet des refus interrompus : en une seule écriture (UPDATE ... RETURNING, un seul poste obtient chaque ligne), libère les ordonnances « à juger » dont la
    /// retenue de refus est échue (une prise ordinaire passe l'état à « prise » : elle n'est jamais touchée) et rend leur dossier et l'employé qui les retenait.
    /// Une entrée du journal d'audit (<paramref name="actionJournal"/>, au nom de l'employé qui retenait, dossier en détail) est écrite par ligne dans la même transaction.
    /// </summary>
    Task<IReadOnlyList<RefusInterrompuQarib>> LibererRefusEchusAsync(DateTime maintenantUtc, string actionJournal, CancellationToken ct = default);
}

/// <summary>Ordonnance remise à juger parce que son refus à la réception n'a jamais abouti (poste planté pendant l'appel au central).</summary>
public sealed record RefusInterrompuQarib(string DossierId, long UtilisateurId);

/// <summary>Magasin de la clé privée Qarib de l'officine (fichier protégé du PC serveur, jamais la base). Seule la clé publique sort.</summary>
public interface IMagasinCleQarib
{
    /// <summary>Tire une nouvelle paire ECDH P-256, range la clé privée protégée et rend l'identifiant et la clé publique (base64url, 87 caractères).</summary>
    (string CleId, string ClePublique) Generer();
    bool Existe(string cleId);
    /// <summary>Déchiffre l'enveloppe en mémoire avec la clé privée de cet identifiant ; <see cref="EnveloppeInvalideException"/> si elle est refusée.</summary>
    ContenuOrdonnance Dechiffrer(string cleId, byte[] enveloppe);
    void Supprimer(string cleId);
}

/// <summary>Demande annoncée par le central à la relève (le contrat exact est à figer avec le lot C6 : À VÉRIFIER).</summary>
public sealed record DemandeCentrale(string DossierId, int RangChoix, string CleId, string Pseudonyme, string Prenom, DateTime EffacerAvantUtc, DateTime? EcheanceReponseUtc,
    int TailleOctets, string EmpreinteHex);

/// <summary>Jugement envoyé au central (le central tient le dossier : états, minuteurs, refus comptés).</summary>
public sealed record JugementCentral(string DossierId, string Jugement, string? Motif, IReadOnlyList<LigneJugee>? Lignes, long EmployeId = 0, string? Commentaire = null);

/// <summary>Ligne désignée par le pharmacien dans son catalogue.</summary>
public sealed record LigneJugee(long ProduitId, int Quantite, bool EnStock, string? Libelle = null);

/// <summary>Charte Qarib lue au central (version et empreinte du texte affiché au titulaire).</summary>
public sealed record CharteQarib(int Version, string Langue, string Texte, string Empreinte);

/// <summary>
/// Accès au serveur central pour l'étape « Ordonnance et réservation ». Le central (lots C4 à C6) n'existe pas encore : l'implémentation fournie
/// par défaut (<c>ClientQaribCentralAbsent</c>) refuse tout ; les tests la simulent. Toutes les connexions sont initiées par l'officine.
/// </summary>
public interface IClientQaribCentral
{
    Task<IReadOnlyList<DemandeCentrale>> ReleverAsync(string adresse, CancellationToken ct = default);
    Task<byte[]> TelechargerEnveloppeAsync(string adresse, string dossierId, CancellationToken ct = default);
    /// <summary>Accuse la réception : le central efface alors SON exemplaire de l'enveloppe (plan, § 4.1, étape 3).</summary>
    Task AccuserReceptionAsync(string adresse, string dossierId, string empreinteHex, CancellationToken ct = default);
    Task EnvoyerJugementAsync(string adresse, JugementCentral jugement, CancellationToken ct = default);
    Task SignalerAsync(string adresse, string dossierId, string motif, string? commentaire, long employeId, CancellationToken ct = default);
    Task<CharteQarib> CharteAsync(string adresse, string langue, CancellationToken ct = default);

    // ---- Complément, proposition d'officine, activation au comptoir : à la forme des fonctions centrales des scripts 091 et 092 (le client HTTP est le lot C5) ----
    /// <summary>cloud_poste_patient_officines_proposables : choix 2 et 3 du patient et officines des réseaux du pharmacien 1 (wilaya avec code ET nom).</summary>
    Task<PropositionCentrale> OfficinesProposablesAsync(string adresse, string dossierId, CancellationToken ct = default);
    /// <summary>cloud_poste_patient_proposer : le pharmacien 1 propose une officine (p_employe = identifiant local de l'employé).</summary>
    Task<ResultatProposerCentral> ProposerAsync(string adresse, string dossierId, string officineId, long employeId, CancellationToken ct = default);
    /// <summary>Compléments à confirmer par cette officine (cloud_poste_patient_file, type « complement », avec le détail de chacun).</summary>
    Task<IReadOnlyList<ComplementCentral>> ComplementsAsync(string adresse, CancellationToken ct = default);
    /// <summary>cloud_poste_patient_complement_repondre : confirmation (lignes) ou refus (motif rupture, ferme, autre).</summary>
    Task<ResultatReponseCentral> RepondreComplementAsync(string adresse, long complementId, bool confirme, string? motif, IReadOnlyList<LigneReponseCentrale>? lignes, long employeId,
        CancellationToken ct = default);
    /// <summary>Événement relais « activation_resume » (Q2) : prénom et 4 derniers chiffres du téléphone du patient. Le jeton n'est jamais journalisé.</summary>
    Task<ActivationLueCentrale> LireActivationAsync(string adresse, string jeton, long employeId, CancellationToken ct = default);
    /// <summary>Événement relais « activation_confirmer » (Q2).</summary>
    Task<ResultatActivationCentral> ConfirmerActivationAsync(string adresse, string jeton, long employeId, CancellationToken ct = default);

    // ---- Retrait par code à la caisse et accusé d'effacement (lot E3, routes /api/v1/patients/retrait/* et /dossiers/{id}/effacement du lot C5) ----
    /// <summary>cloud_poste_patient_retrait_ouvrir : ouvre la réservation par son code. Le code n'est jamais journalisé ni gardé.</summary>
    Task<RetraitOuvertCentral> OuvrirRetraitAsync(string adresse, string code, CancellationToken ct = default);
    /// <summary>cloud_poste_patient_retrait_consommer (idempotent sur la référence) : statut ok, deja, inconnu, expiree, annulee ou format.</summary>
    Task<string> ConsommerRetraitAsync(string adresse, string reservationId, string reference, long employeId, CancellationToken ct = default);
    /// <summary>Ordres d'effacement du central non encore accusés (éléments « effacement » de la file de l'officine) : identifiants de dossiers.</summary>
    Task<IReadOnlyList<string>> OrdresEffacementAsync(string adresse, CancellationToken ct = default);
    /// <summary>cloud_poste_patient_effacement_accuser : la photo de ce dossier est effacée ici. Statut ok, deja ou inconnu (aucun ordre au central : rien à faire).</summary>
    Task<string> AccuserEffacementAsync(string adresse, string dossierId, CancellationToken ct = default);
}

/// <summary>Ligne mise de côté lue au central : produit du catalogue de l'officine, quantité. Aucun prix (2026-12-13).</summary>
public sealed record LigneRetraitCentrale(int Ligne, long ProduitId, int Quantite);

/// <summary>Réponse du central à l'ouverture d'un retrait : Statut (ok, format, inconnu, autre_officine, deja_retiree, expiree, annulee, limite) ; sans donnée du patient hors le prénom.</summary>
public sealed record RetraitOuvertCentral(string Statut, string? ReservationId, string? Role, string? Prenom, DateTime? ExpireLeUtc, IReadOnlyList<LigneRetraitCentrale> Lignes);

/// <summary>Classement d'un produit du catalogue : classe réglementaire et produit sensible (colonnes <c>produit.classe</c> et <c>produit.sensible</c>).</summary>
public sealed record ClasseProduitQarib(long Id, string Nom, string Classe, bool Sensible);

/// <summary>Lecture du classement des produits désignés par le pharmacien (contrôle psychotrope, décision D6).</summary>
public interface IClasseProduitsQarib
{
    Task<IReadOnlyList<ClasseProduitQarib>> LireAsync(IReadOnlyCollection<long> produitIds, CancellationToken ct = default);
}
