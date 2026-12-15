using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Notifications;
using Pharma.Domain.Securite;

namespace Pharma.Application.Achats;

// ---- Ruptures et patients en attente (lot 7, M3b, script 116) ----------------------
// Historique des ruptures chez les grossistes, noté à chaque import de catalogue (lot 6) ; file des patients en attente d'un
// produit ; alerte au comptoir quand le produit redevient disponible (stock reçu ou grossiste qui le déclare disponible) ;
// SMS « commande disponible » par le modem GSM local, seulement avec l'accord enregistré du patient. Aucun service étranger.

public enum TransitionRupture { Aucune, Ouvrir, Fermer }

/// <summary>
/// Passage disponible ⇄ indisponible d'un produit chez un grossiste, à l'import de son catalogue : indisponible sans rupture
/// ouverte → une rupture commence ; disponible avec une rupture ouverte → elle se termine (retour en stock chez le grossiste).
/// Disponibilité inconnue (colonne absente, texte non reconnu) : rien ne change.
/// </summary>
public static class RegleHistoriqueRuptures
{
    public static TransitionRupture Transition(bool ruptureOuverte, bool? disponible) => disponible switch
    {
        false when !ruptureOuverte => TransitionRupture.Ouvrir,
        true when ruptureOuverte => TransitionRupture.Fermer,
        _ => TransitionRupture.Aucune
    };
}

/// <summary>Produit en rupture chez tous les grossistes qui le connaissent (aucun ne le déclare disponible). Depuis : début de la
/// dernière rupture ouverte (moment où plus aucun grossiste ne l'avait).</summary>
public sealed record RuptureProduit(long ProduitId, string Produit, int Grossistes, DateTime Depuis, int StockOfficine, int PatientsEnAttente);

/// <summary>Période d'indisponibilité d'un produit chez un grossiste ; Fin : retour en stock (null = toujours en rupture).</summary>
public sealed record PeriodeRupture(long Id, long ProduitId, string Produit, long FournisseurId, string Grossiste, DateTime Debut, DateTime? Fin);

public interface IRupturesGrossistes
{
    Task<Page<RuptureProduit>> PartoutAsync(string? recherche, DemandePage page, CancellationToken ct = default);
    /// <param name="enCours">true : ruptures ouvertes ; false : terminées (retours en stock) ; null : toutes.</param>
    Task<Page<PeriodeRupture>> HistoriqueAsync(string? recherche, bool? enCours, DemandePage page, CancellationToken ct = default);
}

public sealed class ConsulterRuptures(IRupturesGrossistes ruptures)
{
    public Task<Page<RuptureProduit>> PartoutAsync(string? recherche, DemandePage page, CancellationToken ct = default) =>
        ruptures.PartoutAsync(Propre(recherche), page, ct);

    public Task<Page<PeriodeRupture>> HistoriqueAsync(string? recherche, string? etat, DemandePage page, CancellationToken ct = default) =>
        ruptures.HistoriqueAsync(Propre(recherche), etat switch { "en_cours" => true, "terminees" => false, _ => null }, page, ct);

    private static string? Propre(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
}

// ---- Patients en attente d'un produit ----------------------------------------------

public static class StatutDemandePatient
{
    public const string EnAttente = "en_attente";
    public const string Prevenu = "prevenu";
    public const string Servie = "servie";
    public const string Annulee = "annulee";
}

/// <summary>
/// Demande « Prévenir quand disponible ». DisponibleGrossiste : au moins un grossiste le déclare disponible. ConsentementSms : accord
/// unique du patient « être prévenu par message (SMS ou e-mail) » (script 254) ; PrevenirSms/Email/Appel : canaux qu'il a choisis
/// (fiche du patient) ; AppelAFaire : relais par appel en attente de l'employé ; Relais : ce qui a pris la suite du SMS et pourquoi.
/// </summary>
public sealed record DemandePatient(
    long Id, long PatientId, string Patient, string? Telephone, bool ConsentementSms, DateTime? ConsentementSmsLe,
    long ProduitId, string Produit, int Quantite, DateTime CreeLe, string Statut, DateTime? PrevenuLe, string? PrevenuCanal, string? SmsErreur,
    int StockOfficine, bool DisponibleGrossiste, bool PrevenirSms = false, bool PrevenirEmail = false, bool PrevenirAppel = false,
    string? Email = null, bool AppelAFaire = false, string? Relais = null)
{
    public bool Disponible => RegleDemandesPatients.Disponible(StockOfficine, DisponibleGrossiste);

    /// <summary>Canaux choisis par le patient (l'accord « par message » couvre SMS et e-mail ; l'appel n'en demande pas).</summary>
    public bool SmsChoisi => ConsentementSms && PrevenirSms;
    public bool EmailChoisi => ConsentementSms && PrevenirEmail;

    /// <summary>Canal choisi dont la coordonnée manque ou ne convient pas (ancien accord SMS sans numéro, par exemple) : null si aucun.</summary>
    public string? CoordonneeManquante =>
        SmsChoisi && ControleCoordonnees.Manque(CanalContact.Sms, Telephone, Email) is { } s ? $"SMS : {s}"
        : EmailChoisi && ControleCoordonnees.Manque(CanalContact.Email, Telephone, Email) is { } e ? $"e-mail : {e}"
        : PrevenirAppel && ControleCoordonnees.Manque(CanalContact.Appel, Telephone, Email) is { } a ? $"appel : {a}"
        : null;
}

/// <summary>
/// Canaux par lesquels le patient veut être prévenu (fiche du patient, script 254) et ses coordonnées. Accord : accord unique « être
/// prévenu par message (SMS ou e-mail) », daté (Le) ; FormulaireRecu : formulaire papier signé reçu.
/// </summary>
public sealed record ChoixPrevenir(bool Accord, DateTime? Le, bool Sms, bool Email, bool Appel, string? Telephone, string? AdresseEmail,
    bool FormulaireRecu = false, DateTime? FormulaireRecuLe = null);

/// <summary>
/// Résultat du bouton « Prévenir », montré au vendeur : Canal réellement utilisé (null : personne n'a encore été joint), appel à faire
/// (relais « appel », numéro affiché), et Message qui dit quel canal a pris la suite et pourquoi.
/// </summary>
public sealed record ResultatPrevenir(string Statut, string? Canal, bool AppelAFaire, string Message)
{
    /// <summary>Le patient a été joint (SMS, e-mail, comptoir ou appel), ou l'appel attend l'employé.</summary>
    public bool Traite => Canal is not null || AppelAFaire;
}

/// <summary>Produit dû d'une vente en attente (motif « produit manquant », script 094) : sans patient enregistré.</summary>
public sealed record ProduitDuEnAttente(long PanierId, string Libelle, long ProduitId, string Produit, int Quantite, DateTime CreeLe,
    int StockOfficine, bool DisponibleGrossiste)
{
    public bool Disponible => RegleDemandesPatients.Disponible(StockOfficine, DisponibleGrossiste);
}

/// <summary>Alerte du comptoir : demandes non encore prévenues et produits dus des ventes en attente, devenus disponibles.</summary>
public sealed record AlertesDisponibilite(IReadOnlyList<DemandePatient> Patients, IReadOnlyList<ProduitDuEnAttente> VentesEnAttente)
{
    public int Nombre => Patients.Count + VentesEnAttente.Count;
}

public interface IDemandesPatients
{
    Task<bool> PatientExisteAsync(long patientId, CancellationToken ct = default);
    Task<bool> ProduitExisteAsync(long produitId, CancellationToken ct = default);
    /// <summary>Demande encore ouverte (en attente ou prévenu) du même patient pour le même produit.</summary>
    Task<long?> DemandeOuverteAsync(long patientId, long produitId, CancellationToken ct = default);
    Task<long> CreerAsync(long patientId, long produitId, int quantite, long utilisateurId, CancellationToken ct = default);
    Task<DemandePatient?> LireAsync(long id, CancellationToken ct = default);
    Task<Page<DemandePatient>> PageAsync(string? recherche, string? statut, DemandePage page, CancellationToken ct = default);
    /// <summary>Demandes « en attente » (pas encore prévenues) dont le produit est disponible.</summary>
    Task<IReadOnlyList<DemandePatient>> DisponiblesAsync(CancellationToken ct = default);
    /// <summary>Produits dus des ventes en attente devenus disponibles.</summary>
    Task<IReadOnlyList<ProduitDuEnAttente>> ProduitsDusDisponiblesAsync(CancellationToken ct = default);
    /// <summary>Statut « prévenu » par le canal réellement utilisé ; appelAFaire : un appel de relais reste à faire (« ou les deux »).</summary>
    Task MarquerPrevenuAsync(long id, string canal, long utilisateurId, DateTime quandUtc, bool appelAFaire = false, string? relais = null,
        CancellationToken ct = default);
    Task NoterEchecSmsAsync(long id, string erreur, CancellationToken ct = default);
    /// <summary>Personne n'a été joint : la demande reste « en attente » ; appelAFaire : elle passe « À appeler ».</summary>
    Task NoterRelaisAsync(long id, bool appelAFaire, string relais, CancellationToken ct = default);
    /// <summary>Appel de relais coché par l'employé : prévenu (canal « appel » s'il n'avait pas déjà été joint), plus d'appel à faire.</summary>
    Task<bool> MarquerAppelFaitAsync(long id, long utilisateurId, DateTime quandUtc, CancellationToken ct = default);
    Task<bool> CloturerAsync(long id, string statut, long utilisateurId, DateTime quandUtc, CancellationToken ct = default);
    /// <summary>Canaux choisis et coordonnées du patient ; null s'il n'existe pas.</summary>
    Task<ChoixPrevenir?> ChoixAsync(long patientId, CancellationToken ct = default);
    /// <summary>
    /// Enregistre les canaux choisis, l'accord « par message » (daté s'il change) et les coordonnées saisies sur place (null : inchangées).
    /// </summary>
    Task EnregistrerChoixAsync(long patientId, bool sms, bool email, bool appel, string? telephone, string? adresseEmail, DateTime quandUtc,
        CancellationToken ct = default);
}

public static class RegleDemandesPatients
{
    public const int QuantiteMax = 1000;

    /// <summary>
    /// Relais montré sur la ligne : seulement tant que la demande attend (le vendeur sait ce qui a pris la suite du SMS et pourquoi) ;
    /// une fois le patient prévenu (e-mail parti, appel fait, comptoir), la ligne ne montre plus que « Prévenu par … le … ».
    /// Le relais reste gardé sur la demande et dans le journal.
    /// </summary>
    public static string? RelaisAffiche(string statut, string? relais) =>
        statut == StatutDemandePatient.EnAttente && !string.IsNullOrWhiteSpace(relais) ? relais : null;

    /// <summary>Le produit redevient disponible : du stock vendable reçu à l'officine, OU un grossiste le déclare disponible.</summary>
    public static bool Disponible(int stockOfficine, bool disponibleGrossiste) => stockOfficine > 0 || disponibleGrossiste;

    /// <summary>
    /// Texte du SMS : aucune donnée de santé (ni produit, ni patient) ; nom de la pharmacie s'il est réglé. Court, sans accents
    /// (TexteSms.Preparer) : un seul SMS.
    /// </summary>
    public static string TexteSms(string? pharmacie) =>
        TexteSms_Preparer(string.IsNullOrWhiteSpace(pharmacie)
            ? "Votre commande est disponible a la pharmacie."
            : $"Votre commande est disponible a la pharmacie {pharmacie.Trim()}.");

    private static string TexteSms_Preparer(string t) => Pharma.Domain.Notifications.TexteSms.Preparer(t);

    /// <summary>Objet de l'e-mail au patient : aucune donnée de santé.</summary>
    public const string ObjetEmail = "Votre commande est disponible";

    /// <summary>
    /// Texte de l'e-mail au patient (décision du 2026-12-15) : le même que le SMS, aucune donnée de santé (ni produit, ni patient), nom de
    /// la pharmacie (ici avec ses accents : l'e-mail n'a pas la limite du jeu de caractères GSM).
    /// </summary>
    public static string TexteEmail(string? pharmacie) =>
        string.IsNullOrWhiteSpace(pharmacie)
            ? "Votre commande est disponible à la pharmacie."
            : $"Votre commande est disponible à la pharmacie {pharmacie.Trim()}.";

    /// <summary>
    /// Pourquoi le SMS ne peut pas partir (texte montré au vendeur, sans la coordonnée), ou null s'il peut partir : choix du patient,
    /// numéro de mobile, modem configuré et présent sur le PC serveur.
    /// </summary>
    public static string? SmsImpossible(bool choisi, string? telephone, bool modemConfigure, bool modemPresent) =>
        !choisi ? "SMS non choisi par le patient"
        : ControleCoordonnees.Manque(CanalContact.Sms, telephone, null) is { } manque ? $"SMS impossible : {manque}"
        : !modemConfigure ? "SMS impossible : modem non configuré"
        : !modemPresent ? "SMS impossible : modem absent"
        : null;
}

/// <summary>Saisie « Prévenir quand disponible » au comptoir (patient + produit).</summary>
public sealed class DemanderPrevenirPatient(IDemandesPatients demandes, IPermissionService droits, IJournal journal)
{
    public async Task<long> ExecuterAsync(long patientId, long produitId, int quantite, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVendre, "noter un patient en attente d’un produit", ct);
        if (quantite is < 1 or > RegleDemandesPatients.QuantiteMax)
            throw new RegleMetierException($"Quantité entre 1 et {RegleDemandesPatients.QuantiteMax}.", "quantite");
        if (!await demandes.PatientExisteAsync(patientId, ct)) throw new RegleMetierException("Choisissez le patient.", "patient");
        if (!await demandes.ProduitExisteAsync(produitId, ct)) throw new RegleMetierException("Choisissez le produit.", "produit");
        if (await demandes.DemandeOuverteAsync(patientId, produitId, ct) is { } existante) return existante;
        var id = await demandes.CreerAsync(patientId, produitId, quantite, utilisateurId, ct);
        // Journal : identifiants seulement (ni nom ni téléphone du patient)
        await journal.EcrireAsync(utilisateurId, "demande_patient_creee", "demande_patient", id,
            new Dictionary<string, object?> { ["produit_id"] = produitId, ["quantite"] = quantite }, Permissions.CaisseVendre, ct);
        return id;
    }
}

public sealed class ConsulterDemandesPatients(IDemandesPatients demandes)
{
    public Task<Page<DemandePatient>> PageAsync(string? recherche, string? statut, DemandePage page, CancellationToken ct = default) =>
        demandes.PageAsync(string.IsNullOrWhiteSpace(recherche) ? null : recherche.Trim(), string.IsNullOrWhiteSpace(statut) ? null : statut, page, ct);

    public async Task<AlertesDisponibilite> AlertesAsync(CancellationToken ct = default) =>
        new(await demandes.DisponiblesAsync(ct), await demandes.ProduitsDusDisponiblesAsync(ct));
}

/// <summary>Ce que l'employé demande sur une ligne de la file : prévenir (SMS puis relais), prévenu au comptoir, appel de relais fait.</summary>
public static class ModePrevenir
{
    public const string Prevenir = "prevenir";
    public const string Comptoir = "comptoir";
    public const string AppelFait = "appel_fait";
}

/// <summary>
/// Bouton « Prévenir » (décisions du titulaire du 2026-12-15) : SMS si le patient l'a choisi et qu'il est possible (mobile, modem
/// configuré et présent) ; si le SMS n'est pas choisi, impossible ou en échec, RELAIS selon le choix du patient : e-mail envoyé tout de
/// suite par le serveur d'envoi de la pharmacie, appel (la demande passe « À appeler », numéro affiché, l'employé coche après l'appel),
/// ou les deux. Le vendeur est toujours informé : le message dit quel canal a pris la suite et pourquoi, et la ligne le garde (relais).
/// SMS et e-mail : accord « par message » du patient, aucune donnée de santé (ni produit, ni patient), nom de la pharmacie. Canal
/// réellement utilisé noté : comptoir, sms, email, appel. Journal : canal et motifs seulement, jamais de coordonnée.
/// </summary>
public sealed class PrevenirPatient(IDemandesPatients demandes, INotificationsDepot reglages, IEnvoiSms sms, Administration.IPharmacie pharmacie,
    IPermissionService droits, IJournal journal, IHorloge horloge, IEnvoiEmail? email = null, IProtectionSecret? secrets = null)
{
    public async Task<ResultatPrevenir> ExecuterAsync(long demandeId, string? mode, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVendre, "prévenir un patient", ct);
        var d = await demandes.LireAsync(demandeId, ct) ?? throw new RegleMetierException("Demande introuvable.");
        if (d.Statut is not (StatutDemandePatient.EnAttente or StatutDemandePatient.Prevenu))
            throw new RegleMetierException("Cette demande est close (servie ou annulée).");
        var maintenant = horloge.MaintenantUtc;

        switch (mode ?? ModePrevenir.Prevenir)
        {
            case ModePrevenir.Comptoir:
                await demandes.MarquerPrevenuAsync(demandeId, "comptoir", utilisateurId, maintenant, ct: ct);
                await JournaliserAsync("comptoir", false, null);
                return new ResultatPrevenir(StatutDemandePatient.Prevenu, "comptoir", false, "Patient noté comme prévenu au comptoir.");
            case ModePrevenir.AppelFait:
                if (!d.AppelAFaire) throw new RegleMetierException("Aucun appel n’est à faire pour cette demande.");
                if (!await demandes.MarquerAppelFaitAsync(demandeId, utilisateurId, maintenant, ct))
                    throw new RegleMetierException("Demande introuvable ou déjà close.");
                await JournaliserAsync(d.PrevenuCanal ?? "appel", false, null, appelFait: true);
                return new ResultatPrevenir(StatutDemandePatient.Prevenu, d.PrevenuCanal ?? "appel", false, "Appel noté : le patient est prévenu.");
            case ModePrevenir.Prevenir:
                break;
            default:
                throw new RegleMetierException("Action inconnue : prévenir, comptoir ou appel fait.");
        }

        var r = await reglages.ReglagesAsync(ct);
        var nomPharmacie = (await pharmacie.LireAsync(ct)).Nom;

        // 1. SMS
        var modemPresent = r.SmsActifs && (sms is not IPresenceModem presence || presence.PortPresent(r.ModemPort!));
        var raisonSms = RegleDemandesPatients.SmsImpossible(d.SmsChoisi, d.Telephone, r.SmsActifs, modemPresent);
        if (raisonSms is null)
        {
            try
            {
                await sms.EnvoyerAsync(r.ModemPort!, d.Telephone!.Trim(), RegleDemandesPatients.TexteSms(nomPharmacie), ct);
                await demandes.MarquerPrevenuAsync(demandeId, "sms", utilisateurId, maintenant, ct: ct);
                await JournaliserAsync("sms", false, null);
                return new ResultatPrevenir(StatutDemandePatient.Prevenu, "sms", false, $"SMS envoyé au {d.Telephone!.Trim()}.");
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                await demandes.NoterEchecSmsAsync(demandeId, ex.Message, ct);
                raisonSms = $"SMS en échec ({ex.Message})";
            }
        }

        // 2. Relais selon le choix du patient : e-mail, appel, ou les deux. « parties » : pour le vendeur (avec la coordonnée) ;
        // « ligne » : gardé sur la demande, sans coordonnée ni détail d'erreur (le numéro s'affiche depuis la fiche du patient)
        var parties = new List<string>();
        var ligne = new List<string>();
        var emailParti = false;
        if (d.EmailChoisi)
        {
            if (await EnvoyerEmailAsync(d, r, nomPharmacie, ct) is { } echec) { parties.Add(echec); ligne.Add(MotifSansDetail(echec)); }
            else { emailParti = true; parties.Add($"e-mail envoyé à {d.Email!.Trim()}"); ligne.Add("e-mail envoyé"); }
        }
        var appel = false;
        if (d.PrevenirAppel)
        {
            if (ControleCoordonnees.Manque(CanalContact.Appel, d.Telephone, null) is { } manque)
            {
                parties.Add($"appel impossible : {manque}");
                ligne.Add($"appel impossible : {manque}");
            }
            else { appel = true; parties.Add($"appel à faire au {d.Telephone!.Trim()}"); ligne.Add("appel à faire"); }
        }
        if (!d.EmailChoisi && !d.PrevenirAppel)
        {
            parties.Add("aucun relais choisi par le patient (e-mail ou appel)");
            ligne.Add("aucun relais choisi");
        }

        var message = $"{raisonSms}. Relais : {string.Join(" ; ", parties)}.";
        var relais = Limiter($"{MotifSansDetail(raisonSms)}. Relais : {string.Join(" ; ", ligne)}.");
        if (emailParti)
        {
            await demandes.MarquerPrevenuAsync(demandeId, "email", utilisateurId, maintenant, appel, relais, ct);
            await JournaliserAsync("email", appel, raisonSms);
            return new ResultatPrevenir(StatutDemandePatient.Prevenu, "email", appel, message);
        }
        await demandes.NoterRelaisAsync(demandeId, appel, relais, ct);
        await JournaliserAsync(null, appel, raisonSms);
        return new ResultatPrevenir(d.Statut, d.Statut == StatutDemandePatient.Prevenu ? d.PrevenuCanal : null, appel,
            appel ? message : $"{message} Le patient n’est pas encore prévenu : prévenez-le au comptoir à son passage, ou complétez ses choix.");

        Task JournaliserAsync(string? canal, bool appelAFaire, string? motifRelais, bool appelFait = false) =>
            // Identifiants, canal et motif seulement : ni nom, ni numéro, ni adresse
            journal.EcrireAsync(utilisateurId, "demande_patient_prevenue", "demande_patient", demandeId,
                new Dictionary<string, object?>
                {
                    ["canal"] = canal, ["appel_a_faire"] = appelAFaire, ["appel_fait"] = appelFait,
                    ["relais"] = motifRelais is null ? null : MotifSansDetail(motifRelais)
                }, Permissions.CaisseVendre, ct);
    }

    /// <summary>Envoi immédiat de l'e-mail au patient : null s'il est parti, sinon la raison (texte court pour le vendeur).</summary>
    private async Task<string?> EnvoyerEmailAsync(DemandePatient d, ReglagesNotification r, string? nomPharmacie, CancellationToken ct)
    {
        if (ControleCoordonnees.Manque(CanalContact.Email, null, d.Email) is { } manque) return $"e-mail impossible : {manque}";
        if (!r.SmtpConfigure || email is null || secrets is null) return "e-mail impossible : serveur d’envoi des e-mails non configuré";
        try
        {
            var chiffre = await reglages.MotDePasseChiffreAsync(ct);
            var connexion = new ConnexionSmtp(r.SmtpServeur!, r.SmtpPort, r.SmtpTls, r.SmtpExpediteur!, r.SmtpIdentifiant,
                chiffre is null ? null : secrets.Dechiffrer(chiffre), NomOfficine: nomPharmacie);
            var texte = RegleDemandesPatients.TexteEmail(nomPharmacie);
            var signature = string.IsNullOrWhiteSpace(nomPharmacie) ? null : nomPharmacie.Trim();
            await email.EnvoyerAsync(connexion, d.Email!.Trim(), RegleDemandesPatients.ObjetEmail,
                signature is null ? texte : $"{texte}\n\n{signature}", NotificationService.HtmlAlerte(RegleDemandesPatients.ObjetEmail, texte, signature), ct);
            return null;
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return $"e-mail en échec ({ex.Message})";
        }
    }

    /// <summary>Motif du relais pour le journal : la partie avant la parenthèse (le détail d'une erreur peut citer une coordonnée).</summary>
    private static string MotifSansDetail(string motif) => motif.Split(" (")[0];

    private static string Limiter(string s) => s.Length <= 500 ? s : s[..500];
}

/// <summary>Demande servie (produit remis) ou annulée : elle sort de la file.</summary>
public sealed class CloturerDemandePatient(IDemandesPatients demandes, IPermissionService droits, IJournal journal, IHorloge horloge)
{
    public async Task ExecuterAsync(long demandeId, bool servie, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVendre, "clore une demande de patient", ct);
        var statut = servie ? StatutDemandePatient.Servie : StatutDemandePatient.Annulee;
        if (!await demandes.CloturerAsync(demandeId, statut, utilisateurId, horloge.MaintenantUtc, ct))
            throw new RegleMetierException("Demande introuvable ou déjà close.");
        await journal.EcrireAsync(utilisateurId, "demande_patient_close", "demande_patient", demandeId,
            new Dictionary<string, object?> { ["statut"] = statut }, Permissions.CaisseVendre, ct);
    }
}


/// <summary>
/// Choix du patient pour être prévenu (décisions du titulaire du 2026-12-15) : SMS et/ou e-mail et/ou appel. Un canal n'est enregistré
/// qu'avec sa coordonnée valable, vérifiée AU MOMENT DU CHOIX (contrôle commun) : si elle manque, la saisie sur place l'enregistre sur la
/// fiche ; sans elle, le choix est refusé et rien n'est enregistré. Le contrôle porte sur chaque canal nouvellement choisi, et sur un canal
/// gardé dont la coordonnée change ; un ancien accord SMS sans numéro reste tel quel (affiché « numéro manquant », SMS bloqué).
/// L'accord unique « par message » (SMS ou e-mail) suit les cases SMS et e-mail, daté à chaque changement ; l'appel seul n'en demande pas.
/// Journal : canaux choisis et « coordonnée modifiée » seulement, jamais la coordonnée.
/// </summary>
public sealed class ChoixPrevenirPatient(IDemandesPatients demandes, IPermissionService droits, IJournal journal, IHorloge horloge)
{
    public async Task<ChoixPrevenir> LireAsync(long patientId, CancellationToken ct = default) =>
        await demandes.ChoixAsync(patientId, ct) ?? throw new RegleMetierException("Patient introuvable.");

    /// <param name="telephone">Numéro saisi sur place (null ou vide : celui de la fiche).</param>
    /// <param name="adresseEmail">Adresse saisie sur place (null ou vide : celle de la fiche).</param>
    public async Task EnregistrerAsync(long patientId, bool sms, bool email, bool appel, string? telephone, string? adresseEmail, long utilisateurId,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVendre, "enregistrer comment prévenir un patient", ct);
        var actuel = await demandes.ChoixAsync(patientId, ct) ?? throw new RegleMetierException("Patient introuvable.");

        // Coordonnées saisies sur place : format contrôlé (comme la fiche), enregistrées seulement si elles changent
        var telSaisi = Contacts.RegleContact.Telephone(telephone);
        var mailSaisi = Contacts.RegleContact.Email(adresseEmail);
        var telChange = telSaisi is not null && telSaisi != actuel.Telephone?.Trim();
        var mailChange = mailSaisi is not null && !string.Equals(mailSaisi, actuel.AdresseEmail?.Trim(), StringComparison.OrdinalIgnoreCase);
        var tel = telChange ? telSaisi : actuel.Telephone;
        var mail = mailChange ? mailSaisi : actuel.AdresseEmail;

        Controler(actuel, sms, email, appel, tel, mail, telChange, mailChange);

        await demandes.EnregistrerChoixAsync(patientId, sms, email, appel, telChange ? telSaisi : null, mailChange ? mailSaisi : null,
            horloge.MaintenantUtc, ct);
        await journal.EcrireAsync(utilisateurId, "consentement_sms_patient", "patient", patientId,
            new Dictionary<string, object?>
            {
                ["accord"] = sms || email, ["sms"] = sms, ["email"] = email, ["appel"] = appel,
                ["telephone_modifie"] = telChange, ["email_modifie"] = mailChange
            }, Permissions.CaisseVendre, ct);
    }

    /// <summary>
    /// Fiche du patient (2026-12-15, décision du titulaire) : contrôle les canaux choisis avec les NOUVELLES coordonnées de la fiche, avant
    /// tout enregistrement ; rien n'est écrit ici. Téléphone ou adresse vide : la coordonnée est retirée de la fiche.
    /// </summary>
    public async Task ControlerAvantFicheAsync(long patientId, bool sms, bool email, bool appel, string? telephoneFiche, string? emailFiche,
        long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.CaisseVendre, "enregistrer comment prévenir un patient", ct);
        var actuel = await demandes.ChoixAsync(patientId, ct) ?? throw new RegleMetierException("Patient introuvable.");
        static string? Net(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var tel = Net(telephoneFiche);
        var telChange = tel != Net(actuel.Telephone);
        if (telChange && tel is not null) tel = Contacts.RegleContact.Telephone(tel);   // même format que la fiche ; un ancien numéro inchangé reste accepté
        var mail = Contacts.RegleContact.Email(emailFiche);
        var mailChange = !string.Equals(mail, Net(actuel.AdresseEmail), StringComparison.OrdinalIgnoreCase);
        Controler(actuel, sms, email, appel, tel, mail, telChange, mailChange);
    }

    /// <summary>
    /// Fiche enregistrée sans toucher aux cases (2026-12-15, décision du titulaire) : vider le numéro ou l'adresse dont a besoin un canal
    /// déjà choisi est refusé. Seul le RETRAIT est contrôlé : un ancien choix sans coordonnée reste tel quel (Q4), et un fixe à la place du
    /// mobile reste signalé sans être bloqué ([À CONFIRMER], recommandation validée).
    /// </summary>
    public async Task ControlerRetraitAsync(long patientId, string? telephoneFiche, string? emailFiche, CancellationToken ct = default)
    {
        var actuel = await demandes.ChoixAsync(patientId, ct) ?? throw new RegleMetierException("Patient introuvable.");
        var telRetire = string.IsNullOrWhiteSpace(telephoneFiche) && !string.IsNullOrWhiteSpace(actuel.Telephone);
        var mailRetire = string.IsNullOrWhiteSpace(emailFiche) && !string.IsNullOrWhiteSpace(actuel.AdresseEmail);
        if (telRetire && actuel.Accord && actuel.Sms)
            throw new RegleMetierException("Numéro retiré refusé : le patient est prévenu par SMS. Décochez d’abord SMS, ou gardez un numéro.", "telephone");
        if (telRetire && actuel.Appel)
            throw new RegleMetierException("Numéro retiré refusé : le patient est prévenu par appel. Décochez d’abord Appel, ou gardez un numéro.", "telephone");
        if (mailRetire && actuel.Accord && actuel.Email)
            throw new RegleMetierException("Adresse retirée refusée : le patient est prévenu par e-mail. Décochez d’abord E-mail, ou gardez une adresse.", "email");
    }

    /// <summary>Journal du choix enregistré avec la fiche (même action que <see cref="EnregistrerAsync"/>, coordonnées non saisies ici).</summary>
    public Task JournaliserAvecFicheAsync(long patientId, CanauxFiche c, bool telChange, bool mailChange, long utilisateurId, CancellationToken ct = default) =>
        journal.EcrireAsync(utilisateurId, "consentement_sms_patient", "patient", patientId,
            new Dictionary<string, object?>
            {
                ["accord"] = c.Sms || c.Email, ["sms"] = c.Sms, ["email"] = c.Email, ["appel"] = c.Appel,
                ["telephone_modifie"] = telChange, ["email_modifie"] = mailChange
            }, Permissions.CaisseVendre, ct);

    /// <summary>Un canal nouvellement choisi, ou dont la coordonnée change, exige sa coordonnée valable (ControleCoordonnees).</summary>
    private static void Controler(ChoixPrevenir actuel, bool sms, bool email, bool appel, string? tel, string? mail, bool telChange, bool mailChange)
    {
        if (sms && (!(actuel.Accord && actuel.Sms) || telChange)) ControleCoordonnees.Exiger(CanalContact.Sms, tel, mail);
        if (email && (!(actuel.Accord && actuel.Email) || mailChange)) ControleCoordonnees.Exiger(CanalContact.Email, tel, mail);
        if (appel && (!actuel.Appel || telChange)) ControleCoordonnees.Exiger(CanalContact.Appel, tel, mail);
    }
}

/// <summary>Canaux cochés sur la fiche du patient (SMS, e-mail, appel).</summary>
public sealed record CanauxFiche(bool Sms, bool Email, bool Appel);

/// <summary>
/// Fiche du patient et canaux pour le prévenir enregistrés d'un coup (2026-12-15, décision du titulaire) : les canaux choisis sont
/// contrôlés avec les nouvelles coordonnées AVANT tout enregistrement ; un canal refusé, et rien n'est enregistré (ni la fiche ni le
/// choix). Puis la fiche et le choix dans UNE seule écriture (2026-12-15, décision du titulaire : une seule transaction ;
/// IPatients.ModifierAvecCanauxAsync, un seul UPDATE). Sans canaux envoyés : vider une coordonnée dont un canal choisi a besoin est refusé.
/// </summary>
public sealed class ModifierFichePatientEtChoix(Patients.ModifierPatient modifier, ChoixPrevenirPatient choix)
{
    /// <param name="canaux">Null : canaux inchangés (seul le retrait d'une coordonnée nécessaire est contrôlé).</param>
    public async Task ExecuterAsync(Patients.FichePatient saisie, CanauxFiche? canaux, long utilisateurId, CancellationToken ct = default)
    {
        if (canaux is not { } c)
        {
            await choix.ControlerRetraitAsync(saisie.Id, saisie.Telephone, saisie.Email, ct);
            await modifier.ExecuterAsync(saisie, utilisateurId, ct);
            return;
        }
        await choix.ControlerAvantFicheAsync(saisie.Id, c.Sms, c.Email, c.Appel, saisie.Telephone, saisie.Email, utilisateurId, ct);
        var avant = await choix.LireAsync(saisie.Id, ct);
        await modifier.ExecuterAsync(saisie, utilisateurId, new Patients.CanauxPrevenirFiche(c.Sms, c.Email, c.Appel), ct);
        static string? Net(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        await choix.JournaliserAvecFicheAsync(saisie.Id, c,
            Net(saisie.Telephone) != Net(avant.Telephone),
            !string.Equals(Net(saisie.Email), Net(avant.AdresseEmail), StringComparison.OrdinalIgnoreCase), utilisateurId, ct);
    }
}
