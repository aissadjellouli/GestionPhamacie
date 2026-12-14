using System.Text.Json;
using System.Text.Json.Serialization;

namespace Pharma.Shared.Patient;

// ---- Tracodex Qarib, étape « Ordonnance et réservation » (lot Q2) : contrat « qarib-relais-v1 » entre le SERVICE PATIENT et le CENTRAL ----
// Le relais est un port PRIVÉ du service patient, appelé SEULEMENT par le central (connexions initiées par le central) :
//   POST /relais/v1/releve                       : le central relève ce que les patients ont déposé (et accuse ce qu'il a déjà pris)
//   GET  /relais/v1/enveloppes/{ordonnance}/{ordre}/{n} : un morceau d'enveloppe chiffrée (application/octet-stream)
//   POST /relais/v1/evenements                   : le central pousse des événements (officines, états de dossier, sanctions, effacements...)
//   GET  /sante                                  : état du service (certificat client exigé)
// Sécurité de chaque appel (même procédé que l'instantané de la vitrine, plan P0 § 6.1) : TLS, certificat client du central ÉPINGLÉ
// (SHA-256), signature ECDSA P-256 / SHA-256 du contenu canonique (voir SignatureRelais), numéro strictement croissant par canal
// (« releve », « evenements »), fenêtre de temps de la date signée, idempotence (même numéro et même empreinte : réponse mémorisée
// rendue, « deja_recu »), rejeu d'un ancien numéro refusé (409 « numero_ancien »).
// Aucun téléphone ne passe par le relais : le central ne connaît qu'un pseudonyme (32 hexadécimaux) et un prénom.

/// <summary>Réglages communs du format JSON du relais : noms en camelCase, valeurs nulles omises, membres inconnus REFUSÉS à la lecture.</summary>
public static class JsonRelais
{
    public static readonly JsonSerializerOptions Options = new(JsonSerializerDefaults.Web)
    {
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
        AllowOutOfOrderMetadataProperties = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
    };

    /// <summary>
    /// Relecture d'une vue DÉJÀ ENREGISTRÉE (contrôlée à sa réception) : membres inconnus ignorés. Sert aux vues reçues avant le 2026-12-13 qui portaient encore
    /// un prix par ligne : ce prix reste en base (aucune donnée effacée) mais n'est plus jamais lu ni montré. Jamais pour un message reçu du réseau.
    /// </summary>
    public static readonly JsonSerializerOptions OptionsVueEnregistree = new(Options) { UnmappedMemberHandling = JsonUnmappedMemberHandling.Skip };
}

/// <summary>Motifs de refus d'ordonnance (valeurs stables, communes au poste, au central et au service patient). « illisible » n'est jamais compté.</summary>
public static class MotifsRelais
{
    public const string Illisible = "illisible";
    public const string PsychotropeSensible = "psychotrope_sensible";
    public const string Expiree = "expiree";
    public const string Incomplete = "incomplete";
    public const string Falsification = "falsification";
    public static readonly string[] Tous = [Illisible, PsychotropeSensible, Expiree, Incomplete, Falsification];

    /// <summary>
    /// Motif de fin d'un dossier dont la réservation n'a pas été retirée (annulée par le pharmacien ou échue) : motif de la VUE seulement, jamais un refus d'ordonnance
    /// (donc absent de <see cref="Tous"/>) ; compté à part par le central (compteur des réservations non retirées).
    /// </summary>
    public const string NonRetiree = "non_retiree";
}

/// <summary>Suite du compteur des réservations non retirées, décidée par le central : rien, rappel à l'ordre, ou suspension des réservations.</summary>
public static class SuitesNonRetireeV1
{
    public const string Aucune = "aucune";
    public const string Rappel = "rappel";
    public const string Suspension = "suspension";
    public static readonly string[] Toutes = [Aucune, Rappel, Suspension];
}

/// <summary>États d'un dossier (plan § 4.2) : le central est maître, le service patient les recopie pour la PWA.</summary>
public static class EtatsDossierV1
{
    public const string Recu = "recu";
    public const string ChezChoix1 = "chez_choix_1";
    public const string ChezChoix2 = "chez_choix_2";
    public const string ChezChoix3 = "chez_choix_3";
    public const string JugeConforme = "juge_conforme";
    public const string ComplementEnProposition = "complement_en_proposition";
    public const string ComplementEnAttentePatient = "complement_en_attente_patient";
    public const string ComplementEnConfirmation = "complement_en_confirmation";
    public const string Reserve = "reserve";
    public const string ReservePartiel = "reserve_partiel";
    public const string Retire = "retire";
    public const string Expire = "expire";
    public const string Annule = "annule";
    public const string RefuseIllisible = "refuse_illisible";
    public const string RefuseMotif = "refuse_motif";
    public const string RefusePsychotrope = "refuse_psychotrope";
    public const string Signale = "signale";
    public const string SansReponse = "sans_reponse";

    public static readonly string[] Tous =
    [
        Recu, ChezChoix1, ChezChoix2, ChezChoix3, JugeConforme, ComplementEnProposition, ComplementEnAttentePatient, ComplementEnConfirmation,
        Reserve, ReservePartiel, Retire, Expire, Annule, RefuseIllisible, RefuseMotif, RefusePsychotrope, Signale, SansReponse,
    ];

    /// <summary>États où le patient peut encore annuler. Décision du titulaire du 2026-12-05 : aussi après la réservation (réservée, réservée en partie) ;
    /// le central annule alors les réservations encore actives et les officines remettent le stock en vente (script officine 215).</summary>
    public static bool Annulable(string etat) =>
        etat is Recu or ChezChoix1 or ChezChoix2 or ChezChoix3 or JugeConforme or ComplementEnProposition or ComplementEnAttentePatient or ComplementEnConfirmation or Reserve or ReservePartiel;

    /// <summary>États qui ferment le dossier (plus aucune action du patient).</summary>
    public static bool Termine(string etat) =>
        etat is Retire or Expire or Annule or RefuseIllisible or RefuseMotif or RefusePsychotrope or Signale or SansReponse;
}

// ===================================================================================================================================
// Annuaire des officines adhérentes (événement « officines »)
// ===================================================================================================================================

/// <summary>Officine adhérente à « Ordonnance et réservation » (charte signée). ClePublique : point P-256 non compressé (65 octets) en base64url sans remplissage (87 caractères).</summary>
public sealed record OfficineAdherenteV1(string Id, string Nom, string Adresse, int CommuneId, string CommuneNom, string? CommuneNomAr,
    string WilayaCode, string WilayaNom, string? WilayaNomAr, string ClePublique);

// ===================================================================================================================================
// Vue du dossier (événement « dossier ») : ce que la PWA affiche
// ===================================================================================================================================

/// <summary>Ligne mise de côté : produit et quantité. JAMAIS de prix : Qarib ne donne aucun prix (décision du titulaire du 2026-12-13, loi 18-05 art. 3).</summary>
public sealed record LigneVueV1(string Nom, int Quantite);

/// <summary>Réservation chez une officine. Rang 1 : code 1 (officine du jugement) ; rang 2 : code 2 (officine du complément, envoyé après sa confirmation).</summary>
public sealed record ReservationVueV1(string OfficineId, int Rang, string Code, DateTimeOffset LimiteLe, List<LigneVueV1> Lignes);

/// <summary>Produit non réservé : « a_voir_comptoir » (sans clé commune ou ligne illisible) ou « manquant_partout ».</summary>
public sealed record ManquantVueV1(string Nom, int Quantite, string Statut);

/// <summary>Proposition d'officine pour le complément, à accepter ou refuser par le patient. HorsWilaya : l'accord explicite du patient est exigé.</summary>
public sealed record PropositionVueV1(string OfficineId, bool HorsWilaya, DateTimeOffset ExpireLe, string Origine);

/// <summary>État d'un dossier, envoyé par le central. Version : croissante par dossier (une version plus ancienne est ignorée).</summary>
public sealed record DossierVueV1(Guid OrdonnanceId, long Version, string Etat, int? ChoixCourant, string? Motif, List<ReservationVueV1> Reservations,
    List<ManquantVueV1> Manquants, PropositionVueV1? Proposition);

// ===================================================================================================================================
// Relève : service patient -> central (POST /relais/v1/releve)
// ===================================================================================================================================

/// <summary>Demande de relève : éléments déjà pris (accusés : le service les efface, et efface les morceaux d'enveloppes de ceux de type « ordonnance »), et nombre maximal d'éléments voulus.</summary>
public sealed record DemandeReleveV1(string Format, List<long> Accuses, int Limite);

/// <summary>Réponse de la relève : les éléments non accusés (rendus tant qu'ils ne sont pas accusés), et « Reste » s'il y en a encore.</summary>
public sealed record ReponseReleveV1(string Format, List<ElementReleveV1> Elements, bool Reste);

/// <summary>Élément relevable (Id : numéro de l'élément, à accuser à la relève suivante).</summary>
[JsonPolymorphic(TypeDiscriminatorPropertyName = "type", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(ElementOrdonnanceV1), "ordonnance")]
[JsonDerivedType(typeof(ElementAnnulationV1), "annulation")]
[JsonDerivedType(typeof(ElementReponsePropositionV1), "reponse_proposition")]
[JsonDerivedType(typeof(ElementAjoutOfficineV1), "ajout_officine")]
[JsonDerivedType(typeof(ElementRecoursV1), "recours")]
[JsonDerivedType(typeof(ElementCompteSupprimeV1), "compte_supprime")]
[JsonDerivedType(typeof(ElementDemandeTracodexV1), "demande_tracodex")]
[JsonDerivedType(typeof(ElementLienBloqueV1), "lien_bloque")]
public abstract record ElementReleveV1(long Id);

/// <summary>Une enveloppe chiffrée par officine choisie (Ordre 1 à 3). Taille et Morceaux : à télécharger un par un ; Empreinte : SHA-256 (hexadécimal) de l'enveloppe entière, pour vérifier le téléchargement.</summary>
public sealed record ChoixEnveloppeV1(int Ordre, string OfficineId, int Taille, int Morceaux, string Empreinte);

/// <summary>Nouvelle ordonnance déposée par un patient actif. RenvoiDe : ordonnance refusée « illisible » dont c'est la nouvelle photo (une seule officine alors).</summary>
public sealed record ElementOrdonnanceV1(long Id, Guid OrdonnanceId, string Pseudonyme, string Prenom, string Langue, DateTimeOffset CreeLe, int? NbPages,
    Guid? RenvoiDe, string VersionOrdonnance, string VersionAvertissement, List<ChoixEnveloppeV1> Choix) : ElementReleveV1(Id);

/// <summary>Le patient annule : à effacer partout (enveloppes comprises).</summary>
public sealed record ElementAnnulationV1(long Id, Guid OrdonnanceId, string Pseudonyme) : ElementReleveV1(Id);

/// <summary>Réponse du patient à la proposition d'officine pour le complément (accepter, ou garder son choix) ; AccordHorsWilaya : accord explicite pour cette seule ordonnance.</summary>
public sealed record ElementReponsePropositionV1(long Id, Guid OrdonnanceId, string Pseudonyme, bool Accepte, bool AccordHorsWilaya) : ElementReleveV1(Id);

/// <summary>Après « manquant partout » : le patient ajoute une officine à la recherche du complément (aucune photo n'est envoyée).</summary>
public sealed record ElementAjoutOfficineV1(long Id, Guid OrdonnanceId, string Pseudonyme, string OfficineId) : ElementReleveV1(Id);

/// <summary>Recours du patient (Decision : « suspension » ou « cloture » ; DecisionLe : date de la décision contestée). Texte : 500 caractères au plus, jamais journalisé.</summary>
public sealed record ElementRecoursV1(long Id, Guid RecoursId, string Pseudonyme, string Decision, DateTimeOffset DecisionLe, string? Texte) : ElementReleveV1(Id);

/// <summary>Compte supprimé par le patient : le central efface tout ce qui le concerne (dossiers, enveloppes, réservations).</summary>
public sealed record ElementCompteSupprimeV1(long Id, string Pseudonyme, List<Guid> OrdonnanceIds) : ElementReleveV1(Id);

// ---- Version légère, sous-lot 1f (2026-12-10) : lien sécurisé de première demande (scripts qarib 007 et central 113) ----

/// <summary>Champs d'une première demande (aucun texte libre). PieceNature : « agrement » seulement (décision du 2026-12-10).</summary>
public sealed record ChampsDemandeV1(string OfficineNom, string Adresse, string WilayaCode, int CommuneId, string Telephone,
    string TitulaireNom, string? TitulaireTelephone, string PieceNature, string PieceNumero);

/// <summary>
/// Première demande déposée par le lien (Formule : « legere » ou « complete »). La photo de la pièce est une enveloppe chiffrée pour la clé de
/// l'éditeur (CleId), téléchargée morceau par morceau (Taille, Morceaux, Empreinte SHA-256 hexadécimale) ; le service patient ne la voit jamais en clair.
/// </summary>
public sealed record ElementDemandeTracodexV1(long Id, Guid DemandeId, Guid LienId, string Formule, ChampsDemandeV1 Champs,
    string VersionConsentement, DateTimeOffset RecueLe, string CleId, int Taille, int Morceaux, string Empreinte) : ElementReleveV1(Id);

/// <summary>Lien bloqué après 5 codes faux : l'éditeur le voit (et en crée un autre s'il le juge bon).</summary>
public sealed record ElementLienBloqueV1(long Id, Guid LienId, DateTimeOffset BloqueLe) : ElementReleveV1(Id);

// ===================================================================================================================================
// Événements : central -> service patient (POST /relais/v1/evenements)
// ===================================================================================================================================

/// <summary>Lot d'événements, traités dans l'ordre (500 au plus). Chaque événement a un identifiant propre : un événement déjà traité n'est pas rejoué.</summary>
public sealed record LotEvenementsV1(string Format, List<EvenementRelaisV1> Evenements);

[JsonPolymorphic(TypeDiscriminatorPropertyName = "type", UnknownDerivedTypeHandling = JsonUnknownDerivedTypeHandling.FailSerialization)]
[JsonDerivedType(typeof(EvenementOfficinesV1), "officines")]
[JsonDerivedType(typeof(EvenementDossierV1), "dossier")]
[JsonDerivedType(typeof(EvenementRefusV1), "refus")]
[JsonDerivedType(typeof(EvenementSuspensionV1), "suspension")]
[JsonDerivedType(typeof(EvenementSignalementConfirmeV1), "signalement_confirme")]
[JsonDerivedType(typeof(EvenementRetablissementV1), "retablissement")]
[JsonDerivedType(typeof(EvenementAppareilRevoqueV1), "appareil_revoque")]
[JsonDerivedType(typeof(EvenementActivationResumeV1), "activation_resume")]
[JsonDerivedType(typeof(EvenementActivationConfirmerV1), "activation_confirmer")]
[JsonDerivedType(typeof(EvenementEffacementV1), "effacement")]
[JsonDerivedType(typeof(EvenementRecoursReponseV1), "recours_reponse")]
[JsonDerivedType(typeof(EvenementNonRetireeV1), "non_retiree")]
[JsonDerivedType(typeof(EvenementLimitesV1), "limites")]
[JsonDerivedType(typeof(EvenementInterrupteurV1), "interrupteur")]
[JsonDerivedType(typeof(EvenementLienDemandeV1), "lien_demande")]
[JsonDerivedType(typeof(EvenementLienAnnuleV1), "lien_annule")]
public abstract record EvenementRelaisV1(Guid Id);

/// <summary>
/// Interrupteur « ordonnance et réservation » de l'éditeur (central, écran Tracodex Qarib ; 2026-12-08, « go fermeture qarib ») : coupé, le service
/// patient refuse les NOUVEAUX comptes et les NOUVEAUX envois (503 « envois_suspendus ») ; suivi, annulation, recours et suppression du compte restent permis.
/// </summary>
public sealed record EvenementInterrupteurV1(Guid Id, bool EnvoisOuverts) : EvenementRelaisV1(Id);

/// <summary>
/// Lien de première demande créé par l'éditeur (version légère, sous-lot 1f). JetonEmpreinte : SHA-256 (hexadécimal) du jeton du lien, jamais le jeton ;
/// CodeEmpreinte : SHA-256 (hexadécimal) de « tracodex-demande-v1|{LienId}|{code} », jamais le code (envoyé au courriel par le central seulement) ;
/// Indice : adresse masquée ; CleId et ClePublique : clé de l'éditeur pour chiffrer la pièce (point P-256 en base64url, 87 caractères).
/// </summary>
public sealed record EvenementLienDemandeV1(Guid Id, Guid LienId, string JetonEmpreinte, string CodeEmpreinte, DateTimeOffset ExpireLe,
    string Indice, string CleId, string ClePublique) : EvenementRelaisV1(Id);

/// <summary>Lien annulé par l'éditeur : refusé dès réception ; une demande pas encore relevée est EFFACÉE (décision du 2026-12-10).</summary>
public sealed record EvenementLienAnnuleV1(Guid Id, Guid LienId) : EvenementRelaisV1(Id);

/// <summary>Empreinte du code d'un lien de première demande, calculée pareil au central (à l'envoi) et au service patient (à la vérification).</summary>
public static class EmpreinteCodeDemandeV1
{
    public static string Calculer(Guid lienId, string code) =>
        Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes($"tracodex-demande-v1|{lienId:D}|{code}")));
}

/// <summary>Limites d'envoi réglées par l'éditeur (script central 098, 2026-12-05) : ordonnances en cours et envois sur 24 heures par patient ; appliquées aux nouveaux envois.</summary>
public sealed record EvenementLimitesV1(Guid Id, int OrdonnancesActivesMax, int OrdonnancesJourMax) : EvenementRelaisV1(Id);

/// <summary>Annuaire COMPLET des officines adhérentes : celles qui n'y figurent plus sont désactivées (jamais proposées, leurs dossiers en cours restent lisibles).</summary>
public sealed record EvenementOfficinesV1(Guid Id, List<OfficineAdherenteV1> Officines) : EvenementRelaisV1(Id);

/// <summary>État d'un dossier (voir DossierVueV1).</summary>
public sealed record EvenementDossierV1(Guid Id, DossierVueV1 Vue) : EvenementRelaisV1(Id);

/// <summary>Refus d'ordonnance : message au patient et, sauf « illisible », refus compté (3e : rappel, 4e : dernier avertissement, 5e en 30 jours : clôture).</summary>
public sealed record EvenementRefusV1(Guid Id, string Pseudonyme, string Motif, DateTimeOffset SurvenuLe) : EvenementRelaisV1(Id);

/// <summary>Signalement ouvert : compte suspendu immédiatement.</summary>
public sealed record EvenementSuspensionV1(Guid Id, string Pseudonyme) : EvenementRelaisV1(Id);

/// <summary>Signalement confirmé par l'éditeur : compte clos et numéro bloqué (2 ans par défaut).</summary>
public sealed record EvenementSignalementConfirmeV1(Guid Id, string Pseudonyme) : EvenementRelaisV1(Id);

/// <summary>Signalement infirmé, ou recours accepté : compte rétabli, blocages levés.</summary>
public sealed record EvenementRetablissementV1(Guid Id, string Pseudonyme) : EvenementRelaisV1(Id);

/// <summary>Nouveau téléphone constaté au comptoir : l'appareil et les sessions sont révoqués.</summary>
public sealed record EvenementAppareilRevoqueV1(Guid Id, string Pseudonyme) : EvenementRelaisV1(Id);

/// <summary>Comptoir : QR d'activation lu. Le résultat porte le prénom et les 4 derniers chiffres (« ActivationResumeV1 »), jamais le numéro entier.</summary>
public sealed record EvenementActivationResumeV1(Guid Id, string Code) : EvenementRelaisV1(Id);

/// <summary>Comptoir : activation confirmée. OfficineRef : référence opaque de l'officine (64 caractères au plus).</summary>
public sealed record EvenementActivationConfirmerV1(Guid Id, string Code, string? OfficineRef) : EvenementRelaisV1(Id);

/// <summary>Ordre d'effacement d'une ordonnance (psychotrope ou sensible, signalement, expiration) : enveloppes effacées tout de suite, dossier affiché comme tel par un événement « dossier ».</summary>
public sealed record EvenementEffacementV1(Guid Id, Guid OrdonnanceId, string Motif) : EvenementRelaisV1(Id);

/// <summary>Réponse motivée de l'éditeur à un recours (affichée au patient ; un rétablissement s'applique par l'événement « retablissement »).</summary>
public sealed record EvenementRecoursReponseV1(Guid Id, Guid RecoursId, bool Accepte, string Texte) : EvenementRelaisV1(Id);

/// <summary>
/// Réservation non retirée (annulée par le pharmacien ou échue), décidée et comptée au central (pseudonyme et date seulement). Suite : « aucune », « rappel » (rappel à
/// l'ordre) ou « suspension » (réservations suspendues jusqu'à Fin ; le compte reste ouvert). Nombre : non retirées sur la période ; Restants : avant la suspension.
/// </summary>
public sealed record EvenementNonRetireeV1(Guid Id, string Pseudonyme, string Suite, int Nombre, int Restants, DateTimeOffset? Fin, DateTimeOffset SurvenuLe) : EvenementRelaisV1(Id);

/// <summary>Réponse du lot : un résultat par événement, dans l'ordre. Statut « ok » ou « refuse » (Code stable) ; Donnees : seulement pour « activation_resume » et « activation_confirmer ».</summary>
public sealed record ReponseEvenementsV1(string Format, List<ResultatEvenementV1> Resultats);

public sealed record ResultatEvenementV1(Guid Id, string Statut, string? Code, DonneesActivationV1? Donnees);

/// <summary>Ce que le comptoir voit avant de confirmer (« activation_resume ») : pseudonyme, prénom, quatre derniers chiffres et langue. Après « activation_confirmer » : le pseudonyme seul.</summary>
public sealed record DonneesActivationV1(string Pseudonyme, string? Prenom, string? QuatreDerniers, string? Langue);
