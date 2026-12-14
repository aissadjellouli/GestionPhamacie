using System.Security.Cryptography;
using System.Text;

namespace Pharma.Shared;

// ---- Échanges officine <-> serveur central (lot S2, docs/conception-synchronisation.md § 12) ----
// Partagés par l'API de l'officine (client) et l'API centrale (serveur).

/// <summary>Activation : code à usage unique + demande de certificat (CSR PEM, clé générée dans l'officine) + code de l'officine installée.</summary>
public sealed record DemandeActivationDto(string Code, string DemandePem, Guid OfficineId);

/// <summary>
/// Certificat client délivré (PEM), certificat de l'autorité à épingler (PEM), échéance. Lot MN2 (script central 118) : pour une officine qui
/// vient de passer de la version légère au logiciel complet, fiche saisie par l'éditeur (pré-remplissage de la fiche publique du poste,
/// sans accord de publication) ; null sinon. Un poste plus ancien ignore ce champ.
/// </summary>
public sealed record ReponseActivationDto(Guid OfficineId, string Serveur, string CertificatPem, string AutoritePem, DateTimeOffset Echeance,
    FicheLegereDto? FicheLegere = null);

/// <summary>Fiche d'une officine légère au central (nom, adresse, téléphone au format du central : « +213… » ou « 0… »).</summary>
public sealed record FicheLegereDto(string Nom, string Adresse, string Telephone);

/// <summary>Renouvellement (avant échéance) : nouvelle demande signée par une nouvelle clé.</summary>
public sealed record DemandeRenouvellementDto(string DemandePem);

public sealed record ReponseJetonDto(string Jeton, DateTimeOffset Expire);

/// <summary>Accusé d'un lot : statut (accepte, deja_recu, trou, empreinte_differente), dernier lot reçu pour l'époque et changements
/// descendants non encore appliqués par l'officine (si elle a donné sa version dans l'en-tête X-Sync-Descendants).</summary>
public sealed record AccuseLotDto(int Epoque, long Numero, string Statut, long DernierRecu, ChangementsDescendantsDto? Descendants = null);

/// <summary>
/// Voie descendante (contrat desc-v1, première brique de S3) : éléments que le serveur central fait descendre dans la base de l'officine.
/// Chaque élément : table locale de destination, clé, version (monotone par officine) et données (objet JSON). L'officine n'applique
/// jamais une version plus ancienne que celle qu'elle a, et redonne la plus grande version appliquée à l'échange suivant (acquittement) ;
/// le serveur central ne renvoie que les versions plus grandes.
/// DateCentrale (facultatif, 2026-11-27) : date du serveur central au moment de la réponse (échange léger et accusé d'un lot) ; l'officine
/// s'en sert comme date plancher de l'offre (docs/offre-et-options.md). Absente (null) pour un serveur central antérieur ; une officine
/// antérieure ignore ce champ. Ne change ni le contrat desc-v1 ni sync-v1.
/// </summary>
public sealed record ChangementsDescendantsDto(string Contrat, long VersionMax, IReadOnlyList<ChangementDescendantDto> Changements,
    DateTimeOffset? DateCentrale = null)
{
    public const string ContratV1 = "desc-v1";
    /// <summary>En-tête HTTP portant la plus grande version descendante appliquée par l'officine.</summary>
    public const string EnTeteVersion = "X-Sync-Descendants";

    /// <summary>Réponse lue au plus par l'officine (toutes routes du central) : au-delà, l'appel échoue.</summary>
    public const int MaxReponse = 1024 * 1024;
    /// <summary>Éléments par réponse : le central n'en met pas davantage, l'officine ne garde pas davantage.</summary>
    public const int MaxElements = 1000;
    /// <summary>Taille d'un élément (données JSON) : au-delà, l'officine l'écarte.</summary>
    public const int MaxDonnees = 64 * 1024;
    /// <summary>
    /// Éléments mis au plus dans une réponse par le central, mesurés TELS QU'ÉCRITS (JSON de la réponse, échappements compris : un
    /// guillemet ou une lettre accentuée des données peut prendre 6 octets) (revue du 2026-11-22) : laisse sous <see cref="MaxReponse"/>
    /// la place de l'enveloppe ; les éléments suivants partent au passage suivant (l'officine n'acquitte que ce qu'elle a reçu).
    /// </summary>
    public const int OctetsDonneesParReponse = 768 * 1024;
}

public sealed record ChangementDescendantDto(string Table, string Cle, long Version, string DonneesJson);

/// <summary>Échange léger (chaque passage, même sans lot à envoyer) : version descendante appliquée par l'officine.</summary>
public sealed record EchangeDescendantDto(long VersionAppliquee);

/// <summary>Réponse de GET /api/v1/etat. EpoqueMax (facultatif, 2026-11-18) : plus grande époque reçue de l'officine appelante ; absent
/// (null) pour un serveur central antérieur. Une officine antérieure ignore ce champ.</summary>
public sealed record EtatCentralDto(int Epoque, long DernierRecu, int? EpoqueMax = null);

/// <summary>
/// Lot S6 (conception-synchronisation.md § 30) : réponse de GET /api/v1/maximums, réservée à l'officine appelante. Pour chaque table
/// miroir dont la clé est la seule colonne « id » (bigint), le plus grand id reçu de cette officine, toutes époques confondues
/// (lignes absentes et archivées comprises). Aucune donnée de ligne. Sert à avancer les séquences locales après une restauration.
/// </summary>
public sealed record MaximumsCentralDto(IReadOnlyDictionary<string, long> Tables)
{
    /// <summary>Lot S6.5.4 (S6.5-D6 a) : entrée réservée (jamais un nom de table) portant le plus grand n° de ticket reçu de l'officine.</summary>
    public const string CleTicket = "#ticket";

    /// <summary>
    /// Revue n° 38 (script central 072) : entrée réservée du plus grand n° de document reçu : « #facture-2026 », « #avoir-2026 » (par
    /// année), « #commande », « #retour », « #recu », « #reglement », « #bon_sortie ». Lue par sync_avancer_numeros (script 196).
    /// </summary>
    public static string CleNumero(string compteur, int? annee) =>
        annee is { } a ? $"#{compteur}-{a.ToString("0000", System.Globalization.CultureInfo.InvariantCulture)}" : $"#{compteur}";
}

/// <summary>
/// Lot S6.5 (conception-synchronisation.md § 31) : fin d'une chaîne de l'officine au moment du changement d'époque : journal, clé de
/// chaîne, dernier rang, n° de la ligne et empreinte (hexadécimal, 64 ou 128 caractères). Rang 0 : journal vide.
/// </summary>
public sealed record FinChaineDto(string Journal, string CleChaine, long Rang, string? Id, string? Hash);

/// <summary>
/// Lot S6.5 (S6.5-D1) : déclaration POST /api/v1/epoque, envoyée par l'officine après « Repartir sur une nouvelle époque », AVANT tout
/// lot de la nouvelle époque (le central ne classe une restauration que si la déclaration est arrivée avant). Aucune donnée de
/// ligne, aucun nom : n° du titulaire seulement. Réponse : <see cref="ReponseDeclarationEpoqueDto"/> ; renvoi identique accepté.
/// </summary>
public sealed record DeclarationEpoqueDto(int AncienneEpoque, int NouvelleEpoque, long DernierLotLocal, long? DernierLotCentral,
    DateTimeOffset? DetecteLe, DateTimeOffset DecideLe, long? TitulaireId, IReadOnlyList<FinChaineDto> FinsChaine)
{
    /// <summary>Motif du refus, ou null si la déclaration est recevable (mêmes bornes que la fonction du central).</summary>
    public string? Refus() =>
        AncienneEpoque < 1 || NouvelleEpoque <= AncienneEpoque ? "Époques hors bornes : la nouvelle doit suivre l'ancienne."
        : DernierLotLocal < 0 || DernierLotCentral < 0 ? "N° de lot hors bornes."
        : FinsChaine is null || FinsChaine.Count > 20 ? "Fins de chaîne attendues (20 au plus)."
        : FinsChaine.Any(f => f is null || f.Rang < 0 || string.IsNullOrEmpty(f.Journal) || f.Journal.Length > 63
              || !f.Journal.All(c => c is (>= 'a' and <= 'z') or '_') || string.IsNullOrEmpty(f.CleChaine) || f.CleChaine.Length > 100
              || (f.Id is { Length: > 40 }) || (f.Hash is not null && (f.Hash.Length is not (64 or 128) || !f.Hash.All(c => c is (>= '0' and <= '9') or (>= 'a' and <= 'f')))))
            ? "Fin de chaîne invalide."
        : null;
}

/// <summary>Réponse de POST /api/v1/epoque : n° de la déclaration, date de réception au central, renvoi d'une déclaration déjà reçue,
/// et si elle est arrivée avant tout lot de la nouvelle époque (condition 1 du § 31.2).</summary>
public sealed record ReponseDeclarationEpoqueDto(long Id, DateTimeOffset RecuLe, bool DejaDeclaree, bool AvantPremierLot);

/// <summary>
/// Début d'un chargement complet (lot S6) : n° local du chargement, époque, repère (n° de file des lignes de l'instantané),
/// dernier lot accusé dans l'officine (si le serveur central ne l'a plus, les lots manquants sont abandonnés et remplacés par
/// le chargement), motif et tables chargées.
/// </summary>
public sealed record DebutChargementDto(int Numero, int Epoque, long Repere, long ReprendreApres, string Motif, IReadOnlyList<string> Tables)
{
    public static readonly IReadOnlySet<string> Motifs = new HashSet<string>(StringComparer.Ordinal) { "activation", "demande", "reactivation", "lots_manquants" };

    /// <summary>Motif du refus, ou null si la demande est recevable.</summary>
    public string? Refus() =>
        Numero < 1 || Epoque < 1 || Repere < 0 || ReprendreApres < 0 ? "N° de chargement, époque, repère ou reprise hors bornes."
        : Motif is null || !Motifs.Contains(Motif) ? "Motif de chargement inconnu."
        : Tables is null || Tables.Count is 0 or > 300 || Tables.Any(t => t is null || t.Length > 63 || !t.All(c => c is (>= 'a' and <= 'z') or (>= '0' and <= '9') or '_'))
            ? "Liste des tables invalide."
        : null;
}

/// <summary>Début accusé : dernier lot attendu avant les suivants, nombre de lots abandonnés (perdus par le serveur central).</summary>
public sealed record ReponseDebutChargementDto(int Numero, long DernierRecu, long LotsAbandonnes);

/// <summary>Fin d'un chargement : nombre de lignes de l'instantané par table.</summary>
public sealed record FinChargementDto(int Numero, IReadOnlyDictionary<string, long> Lignes);

/// <summary>Fin accusée : lignes du serveur central absentes de l'officine (signalées, jamais effacées), par table.</summary>
public sealed record ReponseFinChargementDto(int Numero, long Absentes, IReadOnlyDictionary<string, long> AbsentesParTable, IReadOnlyDictionary<string, long> LignesVues);

/// <summary>
/// Familles de données nominatives réglables au serveur central (2026-11-16, docs/conception-synchronisation.md § 14). Une colonne
/// d'une famille non autorisée ne quitte jamais l'officine (retirée à la constitution des lots, script 130) et le serveur central
/// l'efface s'il la reçoit quand même (script central 004). Même liste dans database/migration/officine/130 (sync_famille_colonne) et
/// database/migration/cloud/004 (cloud_famille_colonne) : test FamillesNominativesTests.
/// </summary>
public static class FamillesNominativesSync
{
    public const string Employes = "employes";
    public const string Pharmacie = "pharmacie";
    public const string Fournisseurs = "fournisseurs";
    public const string CourrielCommandes = "courriel_commandes";
    public const string Banque = "banque";
    public const string ClientsFactures = "clients_factures";

    /// <summary>Famille -> (libellé, défaut au serveur central, colonnes « table.colonne »).</summary>
    public static readonly IReadOnlyDictionary<string, (string Libelle, bool Defaut, IReadOnlyList<string> Colonnes)> Familles =
        new Dictionary<string, (string, bool, IReadOnlyList<string>)>(StringComparer.Ordinal)
        {
            [Employes] = ("Noms et identifiants du personnel", false, ["utilisateur.nom_complet", "utilisateur.identifiant"]),
            [Pharmacie] = ("Nom, titulaire, identifiants fiscaux et coordonnées de la pharmacie", true,
                ["pharmacie.titulaire", "pharmacie.adresse", "pharmacie.telephone", "parametre_notification.smtp_expediteur",
                 "pharmacie.nom", "pharmacie.nif", "pharmacie.nis", "pharmacie.rc", "pharmacie.article_imposition"]),
            [Fournisseurs] = ("Coordonnées des fournisseurs", true, ["fournisseur.telephone", "fournisseur.email", "fournisseur.adresse"]),
            [CourrielCommandes] = ("Adresse courriel des commandes envoyées", true, ["commande_fournisseur.envoyee_email_a"]),
            [Banque] = ("Coordonnées bancaires (n° de compte, banque, références, prêteur)", false,
                ["compte_tresorerie.numero_compte", "pret_bancaire.preteur",
                 "compte_tresorerie.banque", "reglement_fournisseur.banque", "reglement_fournisseur.reference",
                 "paiement_effet.reference", "remise_cheques.reference", "pret_bancaire.reference"]),
            [ClientsFactures] = ("Adresse des clients facturés", false, ["client_facture.adresse"])
        };
}

public static class StatutsLot
{
    public const string Accepte = "accepte";
    public const string DejaRecu = "deja_recu";
    public const string Trou = "trou";
    public const string EmpreinteDifferente = "empreinte_differente";
}

/// <summary>
/// Refus 409 d'un dépôt de lot : le serveur central y joint l'accusé (JSON) pour un trou ou un lot déjà reçu avec un autre contenu,
/// afin que l'officine sache où il en est (reprise des lots manquants, détection d'un retour en arrière). Un autre 409 (ProblemDetails
/// d'un central plus ancien) n'a pas d'accusé.
/// </summary>
public static class AccuseConflitLot
{
    public const string TypeJson = "application/json";

    /// <summary>Accusé joint à la réponse, ou null si ce n'est pas un 409 portant un accusé JSON.</summary>
    public static async Task<AccuseLotDto?> LireAsync(HttpResponseMessage reponse, CancellationToken ct = default)
    {
        if (reponse.StatusCode != System.Net.HttpStatusCode.Conflict || reponse.Content.Headers.ContentType?.MediaType != TypeJson) return null;
        try { return await System.Net.Http.Json.HttpContentJsonExtensions.ReadFromJsonAsync<AccuseLotDto>(reponse.Content, ct); }
        catch (System.Text.Json.JsonException) { return null; }
    }
}

/// <summary>
/// Code d'activation : secret à usage unique (20 caractères, 4 groupes de 5, sans I, O, 0, 1), puis « . », puis les 32 premiers
/// caractères hexadécimaux de l'empreinte SHA-256 de l'autorité du serveur central (épinglage dès la première connexion).
/// Seule l'empreinte SHA-256 du secret normalisé est gardée par le serveur central.
/// </summary>
public static class CodeActivationSync
{
    private const string Alphabet = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789";
    public const int LongueurEpinglage = 32;

    public static string Generer(string empreinteAutorite)
    {
        var o = RandomNumberGenerator.GetBytes(20);
        var s = new StringBuilder();
        for (var i = 0; i < 20; i++)
        {
            if (i > 0 && i % 5 == 0) s.Append('-');
            s.Append(Alphabet[o[i] % Alphabet.Length]);
        }
        return s + "." + empreinteAutorite[..LongueurEpinglage].ToLowerInvariant();
    }

    /// <summary>Secret normalisé et épinglage ; null si le code est mal formé.</summary>
    public static (string Secret, string Epinglage)? Lire(string? code)
    {
        if (string.IsNullOrWhiteSpace(code)) return null;
        var parties = code.Trim().Split('.');
        if (parties.Length != 2) return null;
        var secret = new string(parties[0].Where(c => c != '-' && !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant).ToArray());
        var pin = parties[1].Trim().ToLowerInvariant();
        if (secret.Length != 20 || secret.Any(c => !Alphabet.Contains(c))) return null;
        if (pin.Length != LongueurEpinglage || pin.Any(c => !Uri.IsHexDigit(c))) return null;
        return (secret, pin);
    }

    public static string EmpreinteSecret(string secretNormalise) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(secretNormalise)));
}

// ---- Écran poste « Admin › Synchronisation » (lot S2) ----

/// <summary>État de la synchronisation de cette officine (vu du serveur qui écrit).</summary>
public sealed record EtatSynchronisationDto(bool Active, string? OfficineId, string? Adresse, bool Activee, DateTime? InscriteLe,
    DateTime? DernierEnvoi, DateTime? DernierAccuseLe, long DernierLot, long DernierAccuse, long LignesEnAttente, long LotsEnAttente,
    DateTime? EcheanceCertificat, string? EmpreinteCertificat, string? DerniereErreur, DateTime? DerniereErreurLe, string TextesLibres,
    bool EnvoyerMedecins, int Epoque, string VersionContrat, long LotsAutresEpoques = 0, bool BaseEnLectureSeule = false,
    ChargementSynchronisationDto? Chargement = null, IReadOnlyList<string>? FamillesEnvoyees = null, DateTime? FamillesLuesLe = null,
    long FamillesVersion = 0, SupervisionSynchronisationDto? Supervision = null, IntegriteCentraleDto? IntegriteCentrale = null,
    RetourArriereSynchronisationDto? RetourArriere = null, int DelaiControleDemarrage = 120);

/// <summary>
/// Lot S6.2 : base de l'officine revenue en arrière (restauration, bascule) détectée ; envoi suspendu jusqu'à « Repartir sur une
/// nouvelle époque » (titulaire). Dernier lot de l'époque vu au serveur central et formé ici, avance des n° faite, alerte envoyée.
/// </summary>
public sealed record RetourArriereSynchronisationDto(DateTime DetecteLe, int Epoque, long DernierLotCentral, long DernierLotLocal,
    bool SequencesAvancees, DateTime? AlerteLe);

/// <summary>« Repartir sur une nouvelle époque » : époque affichée à l'écran (confirmation ; refus si elle a changé entre-temps).</summary>
/// <param name="MotDePasse">Mot de passe du titulaire ressaisi (validation de l'action sensible, 2026-11-18).</param>
public sealed record NouvelleEpoqueSynchronisationDto(int EpoqueAffichee, string? MotDePasse = null);

public sealed record ResultatNouvelleEpoqueSynchronisationDto(int Epoque, int AncienneEpoque, int? Chargement);

// ---- Lot S7.2b : accès à distance (code de rattachement tiré par le poste ; docs/ecrans-central.md § 3 ter) ----

/// <summary>API centrale, POST /api/v1/rattachement : identifiant du compte distant visé. L'officine est celle du certificat client,
/// jamais un champ de la demande.</summary>
public sealed record DemandeCodeRattachementDto(string? Compte);

/// <summary>Code de rattachement en clair (montré une seule fois, jamais gardé) et son échéance (30 minutes).</summary>
public sealed record ReponseCodeRattachementDto(string Code, DateTimeOffset Expire);

/// <summary>API centrale, POST /api/v1/cle-restauration (script central 138) : copie CHIFFRÉE du fichier de clé de restauration des sauvegardes
/// (clé privée chiffrée par le mot de passe et par le code de secours du titulaire : illisible au central). Officine = celle du certificat.</summary>
public sealed record DepotCleRestaurationDto(string Empreinte, string FichierBase64);

/// <summary>API centrale, GET /api/v1/cle-restauration : copie gardée pour l'officine du certificat (10 au plus, la plus récente d'abord).</summary>
public sealed record CleRestaurationCentraleDto(string Empreinte, string FichierBase64, DateTimeOffset DeposeeLe);

/// <summary>API locale, Administration › Synchronisation › Accès à distance : compte distant visé et mot de passe du titulaire ressaisi.</summary>
public sealed record DemandeCodeAccesDistantDto(string? Compte, string? MotDePasse);

/// <summary>Code à saisir dans l'écran « Rattacher une officine » du serveur central, échéance (UTC) ; jamais gardé par le poste.</summary>
public sealed record CodeAccesDistantDto(string Code, DateTime ExpireLe);

// ---- Lot S7.3 : comptes distants rattachés, droits par officine, retrait (docs/ecrans-central.md § 3 quater) ----

/// <summary>Droits d'un compte distant sur une officine (liste fermée, scripts centraux 034 et 055). « ordres » et « reseaux » ne
/// s'accordent que depuis le poste ; « reseaux » ouvre les écrans des réseaux d'officines (charte, réseaux par défaut, entraide, votes,
/// plaintes).</summary>
public static class DroitsCompteDistant
{
    public const string Consulter = "consulter", JournalAcces = "journal_acces", Ordres = "ordres", Reseaux = "reseaux";
    public static readonly IReadOnlyList<string> Tous = [Consulter, JournalAcces, Ordres, Reseaux];
}

/// <summary>Compte distant rattaché à l'officine du certificat (GET /api/v1/acces-distants ; API locale : même forme).</summary>
public sealed record CompteDistantRattacheDto(string Identifiant, string Nom, IReadOnlyList<string> Droits, DateTimeOffset RattacheLe, bool Actif);

/// <summary>API centrale, POST /api/v1/acces-distants/droits : compte rattaché et droits voulus (consulter, journal_acces, ordres, reseaux).</summary>
public sealed record DemandeDroitsCompteDistantDto(string? Compte, IReadOnlyList<string>? Droits);

/// <summary>API centrale, POST /api/v1/acces-distants/retrait : compte rattaché à retirer (effet immédiat).</summary>
public sealed record DemandeRetraitCompteDistantDto(string? Compte);

/// <summary>Résultat d'un changement de droits ou d'un retrait : ordres encore ouverts de ce compte annulés.</summary>
public sealed record ReponseCompteDistantDto(int OrdresAnnules);

/// <summary>API locale : droits voulus pour un compte rattaché, mot de passe du titulaire ressaisi.</summary>
public sealed record DemandeDroitsAccesDistantDto(string? Compte, IReadOnlyList<string>? Droits, string? MotDePasse);

/// <summary>API locale : retrait d'un compte rattaché, mot de passe du titulaire ressaisi.</summary>
public sealed record DemandeRetraitAccesDistantDto(string? Compte, string? MotDePasse);

/// <summary>
/// Lot S4 : dernière vérification d'intégrité faite par le serveur central (résumé reçu par la voie descendante, format integrite-v1).
/// Statut : ok, attente (une ligne, un ticket ou un sceau attendu n'est pas encore arrivé) ou anomalie.
/// </summary>
public sealed record IntegriteCentraleDto(string Statut, DateTime? VerifieLe, DateTime? CompleteLe, long AnomaliesTotal, long DerniereAnomalieId,
    long SceauxOk, long SceauxAttente, long SceauxIncoherents, long? TicketsVerifiesJusquA, IReadOnlyList<ChaineIntegriteCentraleDto> Chaines,
    IReadOnlyList<AnomalieIntegriteCentraleDto> Anomalies, IReadOnlyList<RestaurationCentraleDto>? Restaurations = null, long AnomaliesClassees = 0);

/// <summary>Lot S6.5 : restauration constatée au central (suite remplacée gardée comme preuve) ; PriseActe : cause notée par le titulaire.</summary>
public sealed record RestaurationCentraleDto(long Id, string Journal, int AncienneEpoque, int NouvelleEpoque, long RangCommun, long? FinAncienneRang,
    long Lignes, DateTime? Du, DateTime? Au, decimal? MontantTtc, long SceauxPerdus, string Classe, bool PriseActe,
    IReadOnlyList<string>? TicketsReattribues = null);

/// <summary>Lot S6.5.4 : prise d'acte du titulaire d'une restauration constatée (époque de la restauration, cause 3 à 500 caractères).</summary>
public sealed record PriseActeRestaurationDto(int NouvelleEpoque, string Cause);

/// <summary>Chaîne vérifiée au central : mode « complet » (empreintes recalculées) ou « liaison » (rangs et chaînage seulement).</summary>
public sealed record ChaineIntegriteCentraleDto(string Journal, string Cle, string Mode, string Statut, long DernierRang, long NonVerifiables);

/// <summary>Anomalie constatée au central (20 plus récentes) ; Nature : code, Libelle : texte affiché.</summary>
public sealed record AnomalieIntegriteCentraleDto(long Id, string Nature, string Libelle, string Journal, long? Rang, string? Ligne, string? Detail,
    DateTime? DetecteeLe, bool Classee = false);

/// <summary>
/// Dernier chargement complet (lot S6) : état (demande, constitution, pret, annonce, termine, remplace), progression (lignes
/// inscrites, dans un lot accusé ; tables faites pendant la constitution), lignes du serveur central absentes de l'officine.
/// </summary>
public sealed record ChargementSynchronisationDto(int Numero, string Motif, string Etat, DateTime DemandeLe, long LignesTotal,
    long LignesAccusees, int TablesFaites, int TablesTotal, DateTime? TermineLe, long? AbsentesCentral);

/// <summary>Supervision (lot S3) : réglages du bandeau, des alertes et de la purge, ce qui attend, état de la purge de la file.</summary>
public sealed record SupervisionSynchronisationDto(int BandeauMinutes, int RetardHeures, int ErreurMinutes, bool PurgeActive, int PurgeJours,
    DateTime? AttenteDepuis, long AttenteOperations, string? ErreurNature, DateTime? ErreurDepuisLe, PurgeSynchronisationDto Purge);

/// <summary>Purge de sync_sortie : lots purgés jusqu'au n° (époque), dernière exécution, cumul, taille de la file.</summary>
public sealed record PurgeSynchronisationDto(int? EpoquePurge, long DernierLotPurge, DateTime? DernierePurgeLe, long DernieresLignes, long TotalLignes,
    string? DerniereErreur, long? LignesGardees, long OctetsFile);

public sealed record ReglagesSupervisionSynchronisationDto(int BandeauMinutes, int RetardHeures, int ErreurMinutes, bool PurgeActive, int PurgeJours);

/// <summary>Bandeau « Synchronisation en attente » d'un poste : Affiche faux = rien à montrer (désactivée, sous le seuil, droit absent).</summary>
public sealed record AttenteSynchronisationDto(bool Affiche, DateTime? Depuis, long Operations);

/// <param name="DelaiControleDemarrage">Script 152 : attente maximale de l'encaissement au démarrage, en secondes (0 à 600) ; null : inchangée.</param>
public sealed record ReglagesSynchronisationDto(bool Active, string? Adresse, string TextesLibres, bool EnvoyerMedecins, int? DelaiControleDemarrage = null);

/// <summary>Script 152 : secondes avant que l'encaissement soit permis (0 : permis) ; bandeau de la Caisse au démarrage.</summary>
public sealed record AttenteEncaissementDto(int Secondes);

public sealed record ActivationSynchronisationDto(string Code);

/// <param name="Avertissement">Envoi suspendu (base revenue en arrière) : message à montrer comme un avertissement, pas une erreur.</param>
public sealed record ResultatEnvoiSynchronisationDto(int LotsAccuses, string? Arret, string? Erreur, string? Avertissement = null);

/// <summary>Lots S5.1 et S5.5 : ordre reçu du serveur central (Resume : texte lisible, employé et rôle nommés d'après la base de l'officine).</summary>
public sealed record OrdreCentralDto(Guid Id, string Type, string Libelle, string Resume, string Auteur, DateTime CreeLe, DateTime ExpireLe,
    string Statut, string? Motif, DateTime RecuLe, DateTime? TraiteLe, bool DemandeMotDePasse,
    bool DemandeMotDePasseTitulaire = false, IReadOnlyList<ComparaisonReglageDto>? Comparaison = null,
    IReadOnlyList<ReglageProposeDto>? Proposes = null, string? TraitePar = null);

/// <summary>Lot S7.4 : réglage commun d'une proposition (valeur proposée), pour l'historique des décisions.</summary>
public sealed record ReglageProposeDto(string Libelle, int Valeur, string Unite);

/// <summary>Lot S7.4 : réglage commun proposé, valeur actuelle de l'officine (avant) et valeur proposée (après).</summary>
public sealed record ComparaisonReglageDto(string Libelle, int Avant, int Apres, string Unite, bool Change);

/// <summary>Page d'ordres reçus ; AConfirmer : nombre d'ordres qui attendent la confirmation du titulaire.</summary>
public sealed record PageOrdresCentrauxDto(PageDto<OrdreCentralDto> Page, int AConfirmer);

/// <summary>MotDePasseTitulaire (lot S7.4) : mot de passe du titulaire qui accepte des réglages communs.</summary>
public sealed record ConfirmerOrdreCentralDto(string? MotDePasse, string? MotDePasseTitulaire = null);

public sealed record RefuserOrdreCentralDto(string? Motif, string? MotDePasseTitulaire = null);

// ---- Réseau d'officines, stock du groupe du titulaire (lot RS2, script central 046) ----
/// <summary>API centrale, POST /api/v1/reseau/groupe : produit (n° d'enregistrement et code-barres de l'officine qui cherche) et quantité
/// souhaitée (1 à 999). L'officine est celle du certificat client, jamais un champ de la demande.</summary>
public sealed record DemandeReseauGroupeDto(string? NumEnregistrement, string? CodeBarre, int Quantite);
/// <summary>Une officine du groupe : résultat quantite (Quantite = boîtes utilisables), disponible, indisponible, plafond, limite ou exclu.</summary>
public sealed record DisponibiliteReseauDto(Guid Officine, string Nom, string? Telephone, string? WilayaCode, string? Commune, string Resultat,
    int? Quantite, DateOnly? PeremptionProche, DateTimeOffset? MajLe);
/// <summary>Statut : ok, non_membre (script 076 : l'officine n'est dans aucun groupe du titulaire), non_adherent (serveur central antérieur au 076),
/// produit_sans_cle, quantite_invalide.</summary>
public sealed record ReponseReseauGroupeDto(string Statut, List<DisponibiliteReseauDto> Officines);
/// <summary>Consultation du stock de cette officine par une autre (Officine : nommée dans le groupe du titulaire).</summary>
public sealed record ConsultationReseauDto(DateTimeOffset Le, string? Officine, string Cercle, string Cle, int QuantiteDemandee, string Resultat);
public sealed record PageConsultationsReseauDto(long Total, List<ConsultationReseauDto> Lignes);

// ---- Confirmation du groupe du titulaire depuis le poste (script central 060, décision M3) ----
/// <summary>API centrale, POST /api/v1/reseau/groupe/confirmation : le titulaire confirme (ou retire sa confirmation) que cette officine fait
/// partie du groupe de son compte. L'officine est celle du certificat client, jamais un champ de la demande.</summary>
public sealed record DemandeConfirmationGroupeDto(bool Confirme);
/// <summary>État de la confirmation : cette officine a-t-elle confirmé (et quand), combien d'autres officines du même titulaire existent et
/// combien ont confirmé. Le groupe n'est actif que si chaque officine du groupe a confirmé.</summary>
public sealed record EtatConfirmationGroupeDto(bool Confirme, DateTimeOffset? ConfirmeLe, int AutresOfficines, int AutresConfirmees);
/// <summary>Réponse du central à une confirmation. Statut : ok (Etat = nouvel état), format.</summary>
public sealed record ReponseConfirmationGroupeDto(string Statut, EtatConfirmationGroupeDto? Etat);

// ---- « Mes réseaux » sur le poste (script central 061) ----
/// <summary>Réseau par défaut rejoint (Niveau : national, region, wilaya, daira, commune) avec son libellé.</summary>
public sealed record ReseauDefautPosteDto(string Niveau, string Libelle);
/// <summary>Réseau d'entraide dont l'officine est membre : intitulé, public ou privé, nombre de membres, demandes d'entrée et votes en attente ; jamais de nom de membre.</summary>
public sealed record ReseauEntraidePosteDto(string Intitule, bool Prive, int Membres, int DemandesEnAttente, int VotesEnAttente);
/// <summary>API centrale, GET /api/v1/reseau/mes-reseaux : réseaux de l'officine du certificat (lecture seule). CharteVersion : version courante ;
/// CharteSigneeVersion : dernière version signée par l'officine ; groupe : confirmation de l'officine et des autres officines du titulaire.
/// CharteValable (script central 078) : la signature vaut pour la version courante (même antérieure, si la version courante ne fait que
/// retirer des obligations) ; null : central antérieur.</summary>
public sealed record ReponseMesReseauxDto(int? CharteVersion, int? CharteSigneeVersion, bool GroupeConfirme, int AutresOfficines, int AutresConfirmees,
    int DemandesEnAttente, int VotesEnAttente, List<ReseauDefautPosteDto> Defaut, List<ReseauEntraidePosteDto> Entraide,
    List<ReseauPosteDto>? Reseaux = null, bool? CharteValable = null);

// ---- Départ d'un réseau depuis le poste (script central 066) ----
/// <summary>API centrale, POST /api/v1/reseau/quitter : réseau (« defaut:national|region|wilaya|daira|commune » ou « entraide:&lt;uuid&gt; ») et
/// numéro de l'employé du poste qui quitte (pour le journal du central seulement). L'officine est celle du certificat client, jamais un
/// champ de la demande. Le poste a déjà vérifié le droit « reseau.regler » et le mot de passe de l'employé.</summary>
public sealed record DemandeQuitterReseauCentralDto(string Reseau, long Auteur);
/// <summary>Statut : ok, reseau (clé invalide), auteur (numéro invalide), non_membre (l'officine n'est plus dans ce réseau). Dissous : le réseau
/// d'entraide a disparu faute de membres. Libelle : libellé du réseau quitté (pour le message au titulaire).</summary>
public sealed record ReponseQuitterReseauCentralDto(string Statut, bool Dissous, string? Libelle = null);

// ---- Recherche dans les réseaux par défaut et d'entraide, orientation des patients (lot RS4, script central 062) ----
/// <summary>API centrale, POST /api/v1/reseau/zone : réseau (« defaut:national|region|wilaya|daira|commune » ou « entraide:&lt;uuid&gt; »), produit
/// (n° d'enregistrement et code-barres de l'officine qui cherche) et quantité souhaitée (1 à 20). L'officine est celle du certificat client.</summary>
public sealed record DemandeReseauZoneDto(string Reseau, string? NumEnregistrement, string? CodeBarre, int Quantite);
/// <summary>Une officine qui PEUT fournir la quantité, ou au moins la moitié (jamais une quantité réelle, jamais un prix ni un fournisseur).
/// Zone : niveau commun avec l'officine qui cherche (commune, daira, wilaya, region, national) ; DistanceKm : entre les centres des communes, si connue.
/// Resultat (script central 130) : « disponible » (Oui : toute la quantité, réserve déduite) ou « majorite » (au moins la moitié, sans le tout).</summary>
public sealed record OfficineZoneDto(string Nom, string? Telephone, string? Adresse, string? WilayaCode, string? Commune, string Zone, decimal? DistanceKm, DateTimeOffset? MajLe,
    string Resultat = "disponible");
/// <summary>Statut : ok (Officines peut être vide : personne ne peut fournir), indisponible_rs4 (interrupteur de l'éditeur faux : rien n'est lu),
/// reseau_inconnu, non_membre (script 076 : l'officine n'est pas membre du réseau), non_adherent (central antérieur au 076), charte, suspendu,
/// produit_sans_cle, quantite_invalide, limite, rafale, essais, produit_exclu.</summary>
public sealed record ReponseReseauZoneDto(string Statut, List<OfficineZoneDto> Officines);
/// <summary>Réseau dans lequel l'officine peut chercher : clé (« defaut:commune », « entraide:&lt;uuid&gt; »), libellé, Pret (charte signée ; avant le
/// script central 076 : cercle activé aussi).</summary>
public sealed record ReseauRechercheDto(string Reseau, string Libelle, bool Pret);
/// <summary>API centrale, GET /api/v1/reseau/zone/etat : interrupteur « RS4 activé » ; Reseaux vide quand il est faux. Membre (script 076) : l'officine
/// est membre d'au moins un réseau (groupe du titulaire, réseau par défaut, réseau d'entraide), même interrupteur faux ; null : central antérieur.</summary>
public sealed record EtatReseauZoneDto(bool Actif, List<ReseauRechercheDto> Reseaux, bool? Membre = null);

// ---- Recherche en cascade dans tous les réseaux (« go cascade », script central 067) ----
/// <summary>API centrale, POST /api/v1/reseau/cascade : produit (n° d'enregistrement et code-barres de l'officine qui cherche), quantité (1 à 999 ;
/// au-delà de 20, groupe seulement), lieu préféré facultatif (LieuType commune|daira|wilaya et Lieu : identifiant ou code), Precedente : identifiant
/// de la recherche précédente pour « Élargir ». L'officine est celle du certificat client.</summary>
public sealed record DemandeReseauCascadeDto(string? NumEnregistrement, string? CodeBarre, int Quantite, string? LieuType, string? Lieu, Guid? Precedente);
/// <summary>Officine trouvée : Niveau (groupe, entraide, commune, daira, wilaya, region, national), Resultat « quantite » (groupe : Quantite et
/// PeremptionProche) ; ailleurs « disponible » (Oui : toute la quantité) ou « majorite » (au moins la moitié, script central 130) : jamais la quantité.</summary>
public sealed record OfficineCascadeDto(string Niveau, string? Reseau, string? Libelle, string Nom, string? Telephone, string? Adresse, string? WilayaCode,
    string? Commune, decimal? DistanceKm, string Resultat, int? Quantite, DateOnly? PeremptionProche, DateTimeOffset? MajLe);
/// <summary>Niveau non interrogé et sa raison (non_membre, non_adherent, suspendu, charte, indisponible_rs4, quantite, limite, rafale, essais).</summary>
public sealed record NiveauSauteDto(string Niveau, string? Reseau, string? Libelle, string Raison);
/// <summary>Statut : ok, non_membre (script 076 : membre d'aucun réseau), produit_sans_cle, quantite_invalide, lieu_invalide, precedente_inconnue.
/// RechercheId : à renvoyer pour « Élargir ».</summary>
public sealed record ReponseReseauCascadeDto(string Statut, Guid? RechercheId, List<OfficineCascadeDto> Officines, List<NiveauSauteDto> Sautes);

// ---- Liste du stock dans le groupe du titulaire (« go stock réseau », scripts 239 et central 130) ----
/// <summary>API centrale, GET /api/v1/reseau/groupe/stock/officines : officine du groupe qui a ouvert la liste de son stock (MajLe : dernier résumé reçu).</summary>
public sealed record OfficineStockGroupeDto(Guid Officine, string Nom, string? WilayaCode, string? Commune, DateTimeOffset? MajLe);
/// <summary>API centrale, POST /api/v1/reseau/groupe/stock : officine du groupe, filtre (nom du produit, 60 caractères au plus), page (1 à
/// 10 000) et taille (5 à 50). L'officine qui consulte est celle du certificat client.</summary>
public sealed record DemandeStockGroupeDto(Guid Officine, string? Filtre, int Page, int Taille);
/// <summary>Produit de la liste ; Quantite et PeremptionProche seulement si l'officine répond en « quantité exacte » au groupe. Jamais de prix,
/// de fournisseur, de vente, de patient ni de médecin.</summary>
public sealed record LigneStockGroupeDto(string Nom, string? Dosage, string? Forme, int? Quantite, DateOnly? PeremptionProche, DateTimeOffset? MajLe);
/// <summary>Statut : ok, vide, non_autorise (même réponse hors groupe, réglage inactif ou groupe non confirmé).</summary>
public sealed record ReponseStockGroupeDto(string Statut, long Total, List<LigneStockGroupeDto> Lignes);
/// <summary>Page de la liste de MON stock vue par une autre officine du groupe ; Filtre : une recherche était saisie (son texte n'est pas gardé).</summary>
public sealed record VueStockGroupeDto(DateTimeOffset Le, string? Officine, int Page, bool Filtre);
public sealed record PageVuesStockGroupeDto(long Total, List<VueStockGroupeDto> Lignes);

// ---- Référentiels proposés par le serveur central (lot RS3d, script local 183, central 051) ----
/// <summary>API centrale, POST /api/v1/referentiels/empreintes : réponse à l'envoi des empreintes des référentiels géographiques (format
/// empreintes-v1, données publiques seulement). Statut : ok (Ecarts = écarts recalculés), format, trop_tot (une réception par heure).</summary>
public sealed record ReponseEmpreintesReferentielsDto(string Statut, int Ecarts);

// ---- Pharmacies de garde sur le poste (lot RSG, script central 063) ----
/// <summary>Pharmacie de garde du jour dans la zone de l'officine (ZoneNiveau : commune ou wilaya) : informations publiques ; Moi : c'est l'officine du certificat.</summary>
public sealed record GardeJourCentralDto(string ZoneNiveau, string Nom, string? Adresse, string? Telephone, string Type, DateTimeOffset Debut, DateTimeOffset Fin,
    bool Confirmee, bool Moi);
/// <summary>Garde à venir de l'officine du certificat ; Confirmee : le titulaire l'a confirmée au central.</summary>
public sealed record GardeMienneCentralDto(string ZoneNiveau, string Type, DateTimeOffset Debut, DateTimeOffset Fin, bool Confirmee);
/// <summary>API centrale, GET /api/v1/gardes : gardes du jour de la zone de l'officine du certificat et gardes à venir de l'officine (lecture seule).</summary>
public sealed record ReponseGardesCentralDto(List<GardeJourCentralDto> Jour, List<GardeMienneCentralDto> Mes);
