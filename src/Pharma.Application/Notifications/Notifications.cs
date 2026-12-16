using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Domain.Commun;
using Pharma.Domain.Notifications;

namespace Pharma.Application.Notifications;

// ---- Modèles ----------------------------------------------------------------

/// <summary>
/// Réglages lus en base ; le mot de passe SMTP n'en sort jamais, seul son existence est indiquée. SignalerSansDestinataire (défaut :
/// oui) : une alerte, ou le rapport du soir, qui ne part vers aucun destinataire vérifié est signalée au bandeau de l'accueil du
/// titulaire ; les pannes (mise en file impossible, envoi en échec) le sont toujours.
/// </summary>
public sealed record ReglagesNotification(
    string? SmtpServeur, int SmtpPort, bool SmtpTls, string? SmtpExpediteur, string? SmtpIdentifiant, bool MotDePasseEnregistre,
    string? ModemPort, TimeOnly HeureRapport, DateOnly? DernierRapport,
    decimal? SmsSeuilEcart, bool SmsLotBloque, bool SmsSauvegarde, bool SignalerSansDestinataire = true)
{
    public bool SmtpConfigure => !string.IsNullOrWhiteSpace(SmtpServeur) && !string.IsNullOrWhiteSpace(SmtpExpediteur);
    public bool SmsActifs => !string.IsNullOrWhiteSpace(ModemPort);
}

/// <summary>Nouveau mot de passe : null = inchangé, chaîne vide = effacé.</summary>
public sealed record ModificationReglagesNotification(
    string? SmtpServeur, int SmtpPort, bool SmtpTls, string? SmtpExpediteur, string? SmtpIdentifiant, string? NouveauMotDePasse,
    string? ModemPort, TimeOnly HeureRapport, decimal? SmsSeuilEcart, bool SmsLotBloque, bool SmsSauvegarde, bool SignalerSansDestinataire = true);

/// <summary>
/// Nature d'un e-mail de l'officine, qui fixe son expiration (en-tête « Expires », RFC 4021, que respecte Outlook ; un e-mail ne se
/// détruit pas chez le destinataire) : « code » 24 h, « alerte » 60 jours, « autre » (bon de commande, essai) aucune.
/// </summary>
public enum NatureCourriel { Autre, Code, Alerte }

/// <summary>
/// Paramètres de connexion passés à l'adaptateur d'envoi, mot de passe déchiffré en mémoire seulement. Nature et nom de l'officine
/// servent au message : nom affiché de l'expéditeur (« Logiciel de l'officine — nom »), première ligne du texte, expiration.
/// </summary>
public sealed record ConnexionSmtp(string Serveur, int Port, bool Tls, string Expediteur, string? Identifiant, string? MotDePasse,
    NatureCourriel Nature = NatureCourriel.Autre, string? NomOfficine = null);

public sealed record NouveauMessage(
    CanalNotification Canal, long DestinataireId, string Adresse, TypeNotification Type, string? Objet, string Corps, string? CorpsHtml);

/// <summary>
/// Signale : envoi en échec déjà signalé au titulaire (bandeau de l'accueil) ou relayé par e-mail, une seule fois par message.
/// DestinataireId : fiche du destinataire (relais par e-mail d'un SMS en échec, 2026-12-15) ; null si inconnu.
/// </summary>
public sealed record MessageEnFile(
    long Id, CanalNotification Canal, string Destinataire, string Adresse, TypeNotification Type, string? Objet, string Corps,
    string? CorpsHtml, string Statut, int Tentatives, DateTime? ProchaineTentative, string? DerniereErreur, DateTime CreeLe, DateTime? EnvoyeLe,
    bool Signale = false, long? DestinataireId = null);

/// <summary>Contenu d'une notification : texte détaillé pour l'e-mail, texte court pour le SMS (null = pas de SMS).</summary>
public sealed record ContenuNotification(TypeNotification Type, string Objet, string TexteEmail, string? HtmlEmail, string? TexteSms);

public sealed record SaisieDestinataire(
    string? Nom, string? Email, string? Telephone, bool CanalEmail, bool CanalSms, IReadOnlyCollection<TypeNotification> Types, bool Actif);

// ---- Ports ------------------------------------------------------------------

public interface INotificationsDepot
{
    Task<ReglagesNotification> ReglagesAsync(CancellationToken ct = default);
    /// <param name="motDePasseChiffre">Utilisé seulement si <paramref name="changerMotDePasse"/> est vrai (null = effacer).</param>
    Task EnregistrerReglagesAsync(ModificationReglagesNotification reglages, bool changerMotDePasse, byte[]? motDePasseChiffre, CancellationToken ct = default);
    Task<byte[]?> MotDePasseChiffreAsync(CancellationToken ct = default);
    Task NoterRapportEnvoyeAsync(DateOnly jour, CancellationToken ct = default);

    Task<IReadOnlyList<Destinataire>> DestinatairesAsync(CancellationToken ct = default);
    Task<long> CreerDestinataireAsync(SaisieDestinataire d, CancellationToken ct = default);
    Task<bool> ModifierDestinataireAsync(long id, SaisieDestinataire d, CancellationToken ct = default);
    Task<bool> MarquerValideAsync(long id, bool valide, CancellationToken ct = default);

    Task AjouterMessagesAsync(IReadOnlyList<NouveauMessage> messages, CancellationToken ct = default);
    Task<IReadOnlyList<MessageEnFile>> MessagesAEnvoyerAsync(DateTime maintenantUtc, int limite, CancellationToken ct = default);
    Task MarquerEnvoyeAsync(long id, DateTime quandUtc, CancellationToken ct = default);
    /// <param name="prochaineTentativeUtc">Null : abandon, le message passe au statut « echec ».</param>
    Task MarquerEchecAsync(long id, string erreur, DateTime? prochaineTentativeUtc, CancellationToken ct = default);
    /// <summary>Envoi en échec signalé au titulaire : il ne l'est plus aux essais suivants.</summary>
    Task MarquerSignaleAsync(long id, DateTime quandUtc, CancellationToken ct = default);
    Task<IReadOnlyList<MessageEnFile>> FileAsync(int limite, CancellationToken ct = default);
}

/// <summary>Chiffrement des secrets enregistrés en base (DPAPI sur le PC serveur).</summary>
public interface IProtectionSecret
{
    byte[] Chiffrer(string secret);
    string Dechiffrer(byte[] chiffre);
}

public interface IEnvoiEmail
{
    Task EnvoyerAsync(ConnexionSmtp connexion, string adresse, string objet, string texte, string? html, CancellationToken ct = default);
}

public interface IEnvoiSms
{
    /// <summary>Envoi par commandes AT sur le port série du modem GSM.</summary>
    Task EnvoyerAsync(string portSerie, string numero, string texte, CancellationToken ct = default);
}

/// <summary>
/// Présence du port série du modem sur ce PC (2026-12-02, mesure du démarrage de l'API) : vérifiée UNE fois par passe de la file, pour ne
/// pas tenter chaque SMS sur un port absent (15 SMS en attente = 51 exceptions par passe, qui ralentissaient l'API sous le débogueur).
/// Facultative : un envoi qui ne l'implémente pas est essayé message par message, comme avant.
/// </summary>
public interface IPresenceModem
{
    bool PortPresent(string portSerie);
}

/// <summary>Met une notification en file pour chaque destinataire vérifié qui l'a demandée.</summary>
public interface INotificationService
{
    /// <returns>Nombre de messages mis en file.</returns>
    Task<int> MettreEnFileAsync(ContenuNotification contenu, CancellationToken ct = default);
}

/// <summary>Données agrégées du rapport quotidien : aucune donnée de patient ni d'ordonnance.</summary>
public interface IDonneesRapport
{
    Task<DonneesRapportQuotidien> LireAsync(DateOnly jour, CancellationToken ct = default);
}

public sealed record EcartEmploye(string Employe, string Poste, decimal Ecart);
public sealed record AlerteDuJour(string Type, string Produit, string? NumeroLot, string Detail);

public sealed record DonneesRapportQuotidien(
    DateOnly Jour, int NombreVentes, decimal ChiffreAffaires, decimal PartTiersPayant,
    IReadOnlyList<EcartEmploye> Ecarts, int Annulations, decimal MontantAnnule,
    IReadOnlyList<AlerteDuJour> Peremptions, IReadOnlyList<AlerteDuJour> Ruptures);

// ---- Mise en file -------------------------------------------------------------

public sealed class NotificationService(INotificationsDepot depot, Administration.IPharmacie? pharmacie = null,
    IAlertesNonEnvoyees? nonEnvoyees = null, ITraceErreurs? trace = null) : INotificationService
{
    /// <summary>Signature des e-mails : le nom de la pharmacie (Administration, Langue et pharmacie), sinon « Tracodex Officine ».</summary>
    public static async Task<string> SignatureAsync(Administration.IPharmacie? pharmacie, CancellationToken ct = default) =>
        (pharmacie is null ? null : (await pharmacie.LireAsync(ct)).Nom) is { Length: > 0 } nom ? nom.Trim() : "Tracodex Officine";

    public async Task<int> MettreEnFileAsync(ContenuNotification c, CancellationToken ct = default)
    {
        var reglages = await depot.ReglagesAsync(ct);
        var (messages, perdus) = ConstruireAvecRepli(c, await depot.DestinatairesAsync(ct), reglages.SmsActifs, await SignatureAsync(pharmacie, ct));
        if (messages.Count > 0) await depot.AjouterMessagesAsync(messages, ct);
        // SMS sans modem et sans adresse e-mail vérifiée pour le relayer : signalé au bandeau de l'accueil au lieu de disparaître (2026-12-15)
        if (perdus.Count > 0)
            await AlerteNonEnvoyeeSignalee.NoterAsync(nonEnvoyees, trace, c.Type, $"SMS à {string.Join(", ", perdus)} : {c.Objet}",
                SmsSansRepli("modem GSM non configuré"));
        return messages.Count;
    }

    /// <summary>Raison montrée au bandeau quand un SMS n'a pu partir ni être relayé par e-mail.</summary>
    public static string SmsSansRepli(string raison) =>
        $"SMS impossible ({raison}) et aucune adresse e-mail vérifiée pour le relayer : complétez la fiche du destinataire (Administration › Notifications).";

    /// <summary>Un message par canal et par destinataire concerné ; sans modem configuré, SMS relayé par e-mail quand c'est possible.</summary>
    /// <param name="signature">Nom de la pharmacie, en fin d'e-mail (le rapport du soir, mis en forme à part, signe lui-même).</param>
    public static List<NouveauMessage> Construire(ContenuNotification c, IEnumerable<Destinataire> destinataires, bool smsActifs, string? signature = null) =>
        ConstruireAvecRepli(c, destinataires, smsActifs, signature).Messages;

    /// <summary>
    /// Comme <see cref="Construire"/>, avec le relais des alertes du titulaire (décision du 2026-12-15) : sans modem configuré, le SMS
    /// d'un destinataire part par e-mail s'il a une adresse vérifiée (fiche validée, adresse valable) et ne reçoit pas déjà cette alerte par
    /// e-mail ; sinon son nom est rendu dans Perdus, pour le bandeau de l'accueil (l'alerte ne disparaît plus en silence). Le message de test
    /// n'est jamais relayé.
    /// </summary>
    public static (List<NouveauMessage> Messages, List<string> Perdus) ConstruireAvecRepli(ContenuNotification c, IEnumerable<Destinataire> destinataires,
        bool smsActifs, string? signature = null)
    {
        var liste = new List<NouveauMessage>();
        var perdus = new List<string>();
        // E-mail signé du nom de la pharmacie (version texte et version HTML)
        var texte = c.HtmlEmail is null && signature is not null ? $"{c.TexteEmail}\n\n{signature}" : c.TexteEmail;
        var html = c.HtmlEmail ?? HtmlAlerte(c.Objet, c.TexteEmail, signature);
        foreach (var d in destinataires)
        {
            var parEmail = d.Recoit(c.Type, CanalNotification.Email);
            if (parEmail)
                liste.Add(new NouveauMessage(CanalNotification.Email, d.Id, d.Adresse(CanalNotification.Email), c.Type, c.Objet, texte, html));
            if (c.TexteSms is null || !d.Recoit(c.Type, CanalNotification.Sms)) continue;
            if (smsActifs)
                liste.Add(new NouveauMessage(CanalNotification.Sms, d.Id, d.Adresse(CanalNotification.Sms), c.Type, null, TexteSms.Preparer(c.TexteSms), null));
            else if (parEmail || c.Type == TypeNotification.Test) { }
            else if (PeutRelayerParEmail(d))
                liste.Add(new NouveauMessage(CanalNotification.Email, d.Id, d.Email!.Trim(), c.Type, c.Objet, texte, html));
            else
                perdus.Add(d.Nom);
        }
        return (liste, perdus);
    }

    /// <summary>Relais par e-mail possible : destinataire actif, fiche vérifiée, adresse valable (contrôle commun).</summary>
    public static bool PeutRelayerParEmail(Destinataire d) => d.Actif && d.Valide && ControleCoordonnees.PeutRecevoirEmail(d.Email);

    /// <summary>E-mail d'alerte : l'objet de l'alerte en gras en tête, puis le texte (paragraphes et retours à la ligne gardés).</summary>
    public static string HtmlAlerte(string objet, string texte, string? signature = null)
    {
        // Caractères spéciaux du HTML seulement : les accents restent lisibles (e-mail en UTF-8)
        static string E(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;").Replace("\"", "&quot;");
        var paragraphes = texte.Replace("\r\n", "\n").Split("\n\n", StringSplitOptions.RemoveEmptyEntries)
            .Select(p => $"<p style=\"margin: 0 0 10px\">{string.Join("<br />", p.Split('\n').Select(E))}</p>");
        return "<div style=\"font-family: 'Segoe UI', Arial, sans-serif; font-size: 14px; line-height: 1.5; color: #1f2937\">"
               + $"<p style=\"margin: 0 0 14px; font-size: 16px\"><strong>{E(objet)}</strong></p>"
               + string.Concat(paragraphes)
               + (signature is null ? "" : $"<p style=\"margin: 18px 0 0; color: #475467\">{E(signature)}</p>")
               + "</div>";
    }
}

// ---- Envoi de la file (appelé par la tâche de fond) ---------------------------

public sealed record BilanEnvoi(int Envoyes, int Echecs);

public sealed class TraiterFileAttente(INotificationsDepot depot, IEnvoiEmail email, IEnvoiSms sms, IProtectionSecret secrets,
    IAlertesNonEnvoyees? nonEnvoyees = null, ITraceErreurs? trace = null, Administration.IPharmacie? pharmacie = null)
{
    /// <summary>Nature d'un e-mail de la file : tout est une alerte (60 jours), sauf l'essai d'envoi (« test »), sans expiration.</summary>
    public static NatureCourriel NatureDe(TypeNotification type) => type == TypeNotification.Test ? NatureCourriel.Autre : NatureCourriel.Alerte;

    public async Task<BilanEnvoi> ExecuterAsync(DateTime maintenantUtc, CancellationToken ct = default)
    {
        var aEnvoyer = await depot.MessagesAEnvoyerAsync(maintenantUtc, 50, ct);
        if (aEnvoyer.Count == 0) return new BilanEnvoi(0, 0);

        var reglages = await depot.ReglagesAsync(ct);
        // Mot de passe SMTP illisible (base restaurée sur un autre PC) : seuls les e-mails échouent, les SMS partent
        ConnexionSmtp? connexion = null;
        string? erreurSmtp = null;
        if (reglages.SmtpConfigure)
        {
            try
            {
                var chiffre = await depot.MotDePasseChiffreAsync(ct);
                connexion = new ConnexionSmtp(reglages.SmtpServeur!, reglages.SmtpPort, reglages.SmtpTls, reglages.SmtpExpediteur!,
                    reglages.SmtpIdentifiant, chiffre is null ? null : secrets.Dechiffrer(chiffre));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                erreurSmtp = ex.Message;
            }
        }

        // Nom de l'officine (réglages de la pharmacie), pour l'expéditeur et la première ligne ; inconnu = « Logiciel de l'officine »
        string? nomOfficine = null;
        if (connexion is not null && pharmacie is not null)
            try { nomOfficine = (await pharmacie.LireAsync(ct)).Nom; }
            catch (Exception ex) when (ex is not OperationCanceledException) { trace?.Erreur("Nom de l'officine illisible pour l'expéditeur des e-mails", ex); }

        // Modem absent de ce PC : constaté UNE fois pour la passe (2026-12-02), chaque SMS échoue alors sans essai ni exception
        string? erreurModem = !reglages.SmsActifs ? "Modem GSM non configuré."
            : sms is IPresenceModem presence && !presence.PortPresent(reglages.ModemPort!)
                ? $"Modem GSM ({reglages.ModemPort}) indisponible : port série absent de ce PC."
                : null;

        int envoyes = 0, echecs = 0;
        IReadOnlyList<Destinataire>? destinataires = null;   // lus une fois, au premier SMS en échec à relayer
        foreach (var m in aEnvoyer)
        {
            // Échec connu d'avance (SMTP ou modem) : noté sans essai, même règle de nouvelle tentative qu'un échec d'envoi
            var echecConnu = m.Canal == CanalNotification.Email
                ? connexion is null ? erreurSmtp ?? "Serveur SMTP non configuré." : null
                : erreurModem;
            if (echecConnu is not null)
            {
                await NoterEchecAsync(m, echecConnu);
                continue;
            }
            try
            {
                if (m.Canal == CanalNotification.Email)
                {
                    // « 3 lot(s) » → « 3 lots », « 1 boîte(s) » → « 1 boîte » (Accord) : textes venus du code et de la base
                    await email.EnvoyerAsync(connexion! with { Nature = NatureDe(m.Type), NomOfficine = nomOfficine }, m.Adresse,
                        Accord.Texte(m.Objet ?? "Tracodex Officine"), Accord.Texte(m.Corps),
                        m.CorpsHtml is null ? null : Accord.Texte(m.CorpsHtml), ct);
                }
                else
                    await sms.EnvoyerAsync(reglages.ModemPort!, m.Adresse, Accord.Texte(m.Corps), ct);
                await depot.MarquerEnvoyeAsync(m.Id, maintenantUtc, ct);
                envoyes++;
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                // Internet, serveur SMTP ou modem indisponible : nouvelle tentative plus tard
                await NoterEchecAsync(m, ex.Message);
            }
        }
        return new BilanEnvoi(envoyes, echecs);

        async Task RelayerSmsAsync(MessageEnFile m, string raison)
        {
            Destinataire? d = null;
            try
            {
                destinataires ??= await depot.DestinatairesAsync(ct);
                d = destinataires.FirstOrDefault(x => x.Id == m.DestinataireId);
                if (d is not null && d.Recoit(m.Type, CanalNotification.Email)) { }   // il reçoit déjà cette alerte par e-mail
                else if (d is not null && NotificationService.PeutRelayerParEmail(d))
                {
                    var objet = m.Objet ?? $"Alerte du logiciel de l’officine (SMS non parti)";
                    var corps = $"{Accord.Texte(m.Corps)}\n\nCe message devait partir par SMS ; il est relayé par e-mail (SMS non parti : {raison}).";
                    await depot.AjouterMessagesAsync([new NouveauMessage(CanalNotification.Email, d.Id, d.Email!.Trim(), m.Type, objet, corps,
                        NotificationService.HtmlAlerte(objet, corps))], ct);
                }
                else
                    await AlerteNonEnvoyeeSignalee.NoterAsync(nonEnvoyees, trace, m.Type, $"SMS à {m.Destinataire} : {Accord.Texte(m.Corps)}",
                        NotificationService.SmsSansRepli(raison));
                await depot.MarquerSignaleAsync(m.Id, maintenantUtc, ct);
            }
            catch (Exception e) when (e is not OperationCanceledException)
            {
                trace?.Erreur($"SMS en échec non relayé par e-mail (message {m.Id})", e);
                await AlerteNonEnvoyeeSignalee.NoterAsync(nonEnvoyees, trace, m.Type, $"SMS à {m.Destinataire} : {Accord.Texte(m.Corps)}",
                    NotificationService.SmsSansRepli(raison));
            }
        }

        async Task NoterEchecAsync(MessageEnFile m, string raison)
        {
            var prochaine = RegleNouvelleTentative.Prochaine(maintenantUtc, m.CreeLe, m.Tentatives + 1);
            await depot.MarquerEchecAsync(m.Id, raison, prochaine, ct);
            echecs++;
            // SMS en échec dès le premier essai (modem absent, réseau…) : relayé par e-mail si le destinataire a une adresse vérifiée,
            // sinon signalé au bandeau ; une seule fois par message (marqué « signalé »), les essais du SMS continuent (2026-12-15)
            if (m.Canal == CanalNotification.Sms && m.Type != TypeNotification.Test && !m.Signale && m.Tentatives == 0)
            {
                await RelayerSmsAsync(m, raison);
                return;
            }
            // Encore en échec après un jour d'essais (ou abandonné) : signalé une fois au titulaire par le bandeau de l'accueil ;
            // les essais continuent jusqu'à la durée maximale
            if (RegleNouvelleTentative.ASignaler(maintenantUtc, m.CreeLe, m.Signale, prochaine is null))
            {
                try { await depot.MarquerSignaleAsync(m.Id, maintenantUtc, ct); }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    trace?.Erreur($"Envoi en échec non marqué comme signalé (message {m.Id})", e);
                }
                await AlerteNonEnvoyeeSignalee.NoterAsync(nonEnvoyees, trace, m.Type,
                    $"{(m.Canal == CanalNotification.Email ? "E-mail" : "SMS")} à {m.Destinataire} : {m.Objet ?? Accord.Texte(m.Corps)}",
                    prochaine is null
                        ? $"Envoi abandonné après {m.Tentatives + 1} tentative(s) : {raison}"
                        : $"Envoi en échec depuis plus d’un jour ({m.Tentatives + 1} tentative(s)) : {raison}. Le logiciel réessaie jusqu’à "
                          + $"{RegleNouvelleTentative.DureeMaximale.TotalDays:0} jours après la création du message.");
            }
        }
    }
}

// ---- Rapport quotidien ---------------------------------------------------------

public sealed class EnvoyerRapportQuotidien(INotificationsDepot depot, IDonneesRapport donnees, INotificationService notifications, Administration.IPharmacie pharmacie,
    Alertes.IMoteurAlertes? alertes = null, IAlertesNonEnvoyees? nonEnvoyees = null, ITraceErreurs? trace = null)
{
    /// <summary>
    /// Envoie le rapport du jour une fois l'heure réglée passée, une seule fois par jour. Parti vers aucun destinataire vérifié : signalé
    /// au bandeau de l'accueil du titulaire, si le réglage « signaler les alertes sans destinataire » est actif (défaut).
    /// </summary>
    public async Task<bool> ExecuterAsync(DateTime maintenantLocal, CancellationToken ct = default)
    {
        var reglages = await depot.ReglagesAsync(ct);
        var jour = DateOnly.FromDateTime(maintenantLocal);
        if (TimeOnly.FromDateTime(maintenantLocal) < reglages.HeureRapport || reglages.DernierRapport >= jour) return false;
        var envoyes = await EnvoyerAsync(jour, ct);
        await depot.NoterRapportEnvoyeAsync(jour, ct);
        if (envoyes == 0 && reglages.SignalerSansDestinataire)
            await AlerteNonEnvoyeeSignalee.NoterAsync(nonEnvoyees, trace, TypeNotification.RapportQuotidien,
                $"Rapport du {jour:dd/MM/yyyy}", AlertesTitulaire.AucunDestinataire);
        return true;
    }

    public async Task<int> EnvoyerAsync(DateOnly jour, CancellationToken ct = default)
    {
        // Alertes recalculées juste avant : une alerte devenue sans objet (lot qui sera vendu à temps, stock revenu) n'est pas envoyée
        if (alertes is not null) await alertes.GenererAsync(ct);
        var d = await donnees.LireAsync(jour, ct);
        var nom = (await pharmacie.LireAsync(ct)).Nom;
        return await notifications.MettreEnFileAsync(RapportQuotidien.Construire(d, nom), ct);
    }
}

/// <summary>Mise en forme du rapport : texte et HTML, à partir des seules données agrégées.</summary>
public static class RapportQuotidien
{
    private static readonly System.Globalization.CultureInfo Fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    public static ContenuNotification Construire(DonneesRapportQuotidien d, string? pharmacie)
    {
        var titre = $"Rapport du {d.Jour.ToString("dd/MM/yyyy", Fr)}" + (pharmacie is null ? "" : $" · {pharmacie}");
        var texte = new System.Text.StringBuilder();
        texte.AppendLine(titre).AppendLine();
        texte.AppendLine($"Chiffre du jour : {Da(d.ChiffreAffaires)} ({d.NombreVentes} vente(s), dont {Da(d.PartTiersPayant)} en tiers payant)");
        texte.AppendLine($"Annulations : {d.Annulations} ({Da(d.MontantAnnule)})");
        // Rubriques sans rien à signaler : absentes de l'e-mail (ni « 0 » ni « RAS », réservé à l'écran Alertes)
        if (d.Ecarts.Count > 0)
        {
            texte.AppendLine().AppendLine("Écarts de caisse :");
            foreach (var e in d.Ecarts) texte.AppendLine($"  {e.Employe} ({e.Poste}) : {Signe(e.Ecart)}");
        }
        if (d.Peremptions.Count > 0)
        {
            texte.AppendLine().AppendLine($"Nouvelles alertes de péremption : {d.Peremptions.Count}");
            foreach (var a in d.Peremptions) texte.AppendLine($"  {a.Produit}{Lot(a)} : {Detail(a)}");
        }
        if (d.Ruptures.Count > 0)
        {
            texte.AppendLine().AppendLine($"Nouvelles ruptures : {d.Ruptures.Count}");
            foreach (var a in d.Ruptures) texte.AppendLine($"  {a.Produit} : {Detail(a)}");
        }

        var h = new System.Text.StringBuilder();
        h.Append("<!doctype html><html lang=\"fr\"><body style=\"font-family:Segoe UI,Arial,sans-serif;color:#1f2937;max-width:640px\">");
        h.Append($"<h1 style=\"color:#0C655E;font-size:20px\">{E(titre)}</h1>");
        h.Append("<table style=\"border-collapse:collapse\">");
        Ligne(h, "Chiffre du jour", $"{Da(d.ChiffreAffaires)} ({d.NombreVentes} vente(s))");
        Ligne(h, "Dont tiers payant", Da(d.PartTiersPayant));
        Ligne(h, "Annulations", $"{d.Annulations} ({Da(d.MontantAnnule)})");
        h.Append("</table>");
        if (d.Ecarts.Count > 0)
        {
            h.Append("<h2 style=\"font-size:16px\">Écarts de caisse par employé</h2>");
            h.Append("<table style=\"border-collapse:collapse\">");
            foreach (var e in d.Ecarts)
                Ligne(h, $"{e.Employe} ({e.Poste})", Signe(e.Ecart), e.Ecart != 0 ? "#912018" : null);
            h.Append("</table>");
        }
        Liste(h, "Nouvelles alertes de péremption", d.Peremptions);
        Liste(h, "Nouvelles ruptures", d.Ruptures);
        // Signé du nom de la pharmacie
        var signature = string.IsNullOrWhiteSpace(pharmacie) ? "Tracodex Officine" : pharmacie.Trim();
        texte.AppendLine().AppendLine(signature);
        h.Append($"<p style=\"margin:18px 0 0;color:#475467\">{E(signature)}</p>");
        h.Append("<p style=\"color:#6b7280;font-size:12px\">Message automatique. Aucune donnée de patient n’est transmise.</p></body></html>");

        return new ContenuNotification(TypeNotification.RapportQuotidien, titre, texte.ToString(), h.ToString(), null);
    }

    private static void Liste(System.Text.StringBuilder h, string titre, IReadOnlyList<AlerteDuJour> alertes)
    {
        // Rien de nouveau : rubrique absente de l'e-mail
        if (alertes.Count == 0) return;
        h.Append($"<h2 style=\"font-size:16px\">{E(titre)} : {alertes.Count}</h2>");
        h.Append("<ul>");
        foreach (var a in alertes) h.Append($"<li><strong>{E(a.Produit)}</strong>{E(Lot(a))} : {E(Detail(a))}</li>");
        h.Append("</ul>");
    }

    private static void Ligne(System.Text.StringBuilder h, string libelle, string valeur, string? couleur = null) =>
        h.Append($"<tr><td style=\"padding:4px 16px 4px 0\">{E(libelle)}</td><td style=\"padding:4px 0;font-weight:600{(couleur is null ? "" : ";color:" + couleur)}\">{E(valeur)}</td></tr>");

    // Le message de l'alerte reprend déjà le produit et le lot : on ne les répète pas
    private static string Detail(AlerteDuJour a)
    {
        foreach (var prefixe in new[] { $"{a.Produit}, lot {a.NumeroLot} : ", $"{a.Produit} " })
            if (a.Detail.StartsWith(prefixe, StringComparison.Ordinal) && a.Detail.Length > prefixe.Length)
                return char.ToUpper(a.Detail[prefixe.Length]) + a.Detail[(prefixe.Length + 1)..];
        return a.Detail;
    }

    private static string Lot(AlerteDuJour a) => a.NumeroLot is null ? "" : $" · lot {a.NumeroLot}";
    private static string Da(decimal m) => m.ToString("N2", Fr) + " DA";
    private static string Signe(decimal m) => (m > 0 ? "+" : "") + Da(m);
    private static string E(string s) => System.Net.WebUtility.HtmlEncode(s);
}

// ---- Alertes immédiates du titulaire ------------------------------------------

/// <summary>Événements graves signalés au titulaire, par SMS (urgent) et par e-mail.</summary>
public interface IAlertesTitulaire
{
    /// <param name="employe">Celui qui a compté la caisse (clôture ou relève), pas celui qui l'a ouverte.</param>
    /// <param name="releve">Écart constaté à une relève (sinon à la clôture).</param>
    Task EcartCaisseAsync(string employe, string poste, decimal ecart, decimal seuilCaisse, CancellationToken ct = default, bool releve = false);
    Task LotBloqueAsync(string produit, string numeroLot, int boitesEnStock, int boitesVendues, CancellationToken ct = default);
    Task SauvegardeEnEchecAsync(bool disqueAbsent, string detail, CancellationToken ct = default);
    /// <summary>Aucune sauvegarde réussie sur le disque externe depuis « jours » jours (même canal que les sauvegardes en échec).</summary>
    Task SansSauvegardeDisqueAsync(int jours, string detail, CancellationToken ct = default) => SauvegardeEnEchecAsync(false, detail, ct);
    Task EcartsInventaireAsync(string rayon, int lignes, int boites, decimal valeur, CancellationToken ct = default);
    Task AnnulationsAsync(string poste, int annulations, int seuil, CancellationToken ct = default);
    /// <summary>Ordonnances Tracodex Qarib déclinées à la réception au-delà du seuil (par jour ou par semaine) pour un employé (script officine 216).</summary>
    Task RefusQaribAsync(string employe, int refus, int seuil, string periode, CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>
    /// Refus Tracodex Qarib interrompu (poste planté pendant l'appel au central) : l'ordonnance retenue a été remise à juger. Alerte de sécurité : toujours
    /// envoyée, quels que soient les packs (une ordonnance qui reste bloquée ou un refus perdu ne doit jamais passer inaperçu). Aucune donnée de patient.
    /// L'envoi réel (AlertesTitulaire) a son propre texte, qui renvoie à la file des ordonnances et au journal ; ce repli sert aux autres implémentations.
    /// </summary>
    /// <param name="nombre">Nombre d'ordonnances remises à juger au passage (une seule alerte par passage ; aucun nom ni identifiant).</param>
    Task RefusQaribInterrompuAsync(int nombre, CancellationToken ct = default) =>
        SecuriteAsync($"Refus Tracodex Qarib interrompu : {nombre} ordonnance{(nombre > 1 ? "s remises" : " remise")} à juger", false, ct);
    /// <summary>Ancien lot délaissé au profit d'un lot plus récent (le message nomme le vendeur) : inventaire du produit à faire.</summary>
    Task LotDelaisseAsync(string message, bool urgent, CancellationToken ct = default);
    /// <summary>Point du contrôle interne (caisse, stock, réception, retours) : texte court, employé et chiffres, aucune donnée de patient.</summary>
    Task SurveillanceAsync(string message, bool urgent, CancellationToken ct = default);
    /// <summary>Fond de caisse corrigé à l'ouverture au-delà du seuil (script 260) : e-mail seul, jamais de SMS (décision du 2026-12-16).</summary>
    Task FondCaisseCorrigeAsync(string message, CancellationToken ct = default) => SurveillanceAsync(message, false, ct);
    /// <summary>
    /// Alerte de sécurité (journal rompu, numérotation des tickets, poste révoqué qui se présente, clé d'un poste, codes faux répétés) :
    /// même envoi qu'un point du contrôle interne, mais toujours faite, quels que soient les packs de l'offre (constat de revue du
    /// 2026-11-28 : sans le pack A, ces alertes n'étaient plus envoyées).
    /// </summary>
    Task SecuriteAsync(string message, bool urgent, CancellationToken ct = default) => SurveillanceAsync(message, urgent, ct);
    /// <summary>
    /// Synchronisation avec le serveur central (retard, erreur persistante, certificat, quota) : texte sans donnée de patient ;
    /// <paramref name="sms"/> court, sans accents. Le SMS suit le réglage « SMS sauvegarde » (alertes techniques).
    /// </summary>
    Task SynchronisationAsync(string objet, string detail, string sms, CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>
    /// Tables de réglages devenues imposées par le serveur central (sujet « reglages_centraux », mutualisation, docs/conception-synchronisation.md § 16 bis.6) :
    /// un seul message par passage ; précise si la valeur de l'officine a été remplacée (l'ancienne est au journal). Aucune donnée de patient.
    /// </summary>
    Task ReglagesImposesAsync(IReadOnlyList<Reglages.ReglageImpose> tables, CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>
    /// Bascule du 2e serveur (serveur remplacé, ancien principal qui écrit encore, deux bases sans serveur désignable) : texte sans donnée
    /// de patient ; <paramref name="sms"/> court, sans accents. Sujet « second_serveur » (script 188, décision du 2026-11-29) : destinataires abonnés à ce sujet, SMS selon « SMS sauvegarde ».
    /// </summary>
    Task SecondServeurAsync(string objet, string detail, string sms, CancellationToken ct = default) => Task.CompletedTask;
    /// <summary>
    /// Comme <see cref="SecondServeurAsync"/>, en rendant le nombre de messages mis en file (revue n° 8 : la route inter-serveurs
    /// « alerte » répond un code non 2xx quand rien n'est parti). Par défaut : l'alerte est passée, comptée 1.
    /// </summary>
    /// <returns>Nombre de messages mis en file (0 : aucun destinataire, ou mise en file impossible).</returns>
    async Task<int> SecondServeurMisEnFileAsync(string objet, string detail, string sms, CancellationToken ct = default)
    {
        await SecondServeurAsync(objet, detail, sms, ct);
        return 1;
    }
    /// <summary>
    /// Offre de l'éditeur bientôt échue ou en délai de grâce (rappels à 30 jours, 7 jours, début de la grâce ; décision Q5 du 2026-11-26) :
    /// texte sans donnée de patient ; <paramref name="sms"/> court, sans accents ; mêmes destinataires que les alertes techniques.
    /// </summary>
    /// <returns>Nombre de messages mis en file (0 : aucun destinataire, ou mise en file impossible) : le rappel n'est noté que s'il est au moins 1.</returns>
    Task<int> OffreAsync(string objet, string detail, string sms, CancellationToken ct = default) => Task.FromResult(0);
    /// <summary>
    /// Rappel de la veille d'une garde de l'officine (lot RSG, décision Q13 du 2026-11-29) : e-mail seulement, jamais de SMS (aucun fournisseur) ;
    /// texte sans donnée de patient. Sujet « commandes_gardes » (« Commandes et gardes », script 193, décision du 2026-11-29).
    /// </summary>
    /// <returns>Nombre de messages mis en file (0 : aucun destinataire, ou mise en file impossible) : le rappel n'est noté que s'il est au moins 1.</returns>
    Task<int> GardeAsync(string objet, string detail, CancellationToken ct = default) => Task.FromResult(0);
    /// <summary>
    /// Alerte avant une saison (script 191, « go stock saisonnier » du 2026-11-29) : produits à renforcer avant Ramadan, l'été, l'hiver… ;
    /// e-mail seulement, jamais de SMS ; noms de produits seulement, aucune donnée de patient. Même sujet que le rappel de garde :
    /// « commandes_gardes » (« Commandes et gardes », script 193, décision du 2026-11-29).
    /// </summary>
    /// <returns>Nombre de messages mis en file (0 : aucun destinataire, ou mise en file impossible) : l'alerte n'est notée que s'il est au moins 1.</returns>
    Task<int> SaisonAsync(string objet, string detail, CancellationToken ct = default) => Task.FromResult(0);
    /// <summary>
    /// Départ d'un réseau d'officines depuis le poste par un employé autre que le titulaire (décision du 2026-11-29) : e-mail seulement ; texte sans donnée
    /// de patient (nom de l'employé et réseau quitté). Mêmes destinataires que les alertes techniques (aucun nouveau sujet).
    /// </summary>
    /// <returns>Nombre de messages mis en file (0 : aucun destinataire, ou mise en file impossible).</returns>
    Task<int> ReseauQuitteAsync(string objet, string detail, CancellationToken ct = default) => Task.FromResult(0);
    /// <summary>
    /// Connexion à la base qui ne vient pas de l'API (lot « export », 2026-12-13) : alerte de sécurité URGENTE, toujours faite quels que soient les packs,
    /// par e-mail et par SMS (si un modem est réglé) ; sujet « contrôle interne » (aucun nouveau sujet). Comptes et applications seulement, aucune donnée de patient.
    /// </summary>
    /// <returns>Nombre de messages mis en file (0 : aucun destinataire, ou mise en file impossible).</returns>
    Task<int> ConnexionBaseExterneAsync(string detail, string sms, CancellationToken ct = default) => Task.FromResult(0);
}

/// <summary>
/// Jamais bloquant : l'opération (clôture, rappel, inventaire, sauvegarde…) est déjà enregistrée. Une alerte qui ne peut pas être
/// mise en file (erreur, base indisponible) est inscrite au journal du serveur et toujours mémorisée pour le bandeau de l'accueil du
/// titulaire (alerte_non_envoyee) ; une alerte qu'aucun destinataire vérifié ne reçoit l'est si le titulaire l'a demandé (réglage
/// « signaler les alertes sans destinataire », actif par défaut).
/// </summary>
/// <param name="sansVerrou">Revue n° 8 : dépôt et signalement sans le verrou de lecture seule, pour le sujet « second_serveur » (serveur écarté).</param>
public sealed class AlertesTitulaire(INotificationsDepot depot, INotificationService notifications,
    IAlertesNonEnvoyees? nonEnvoyees = null, ITraceErreurs? trace = null, NotificationsSansVerrou? sansVerrou = null,
    Administration.IPharmacie? pharmacie = null) : IAlertesTitulaire
{
    private static readonly System.Globalization.CultureInfo Fr = System.Globalization.CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Raison mémorisée quand la file ne reçoit aucun message pour l'alerte.</summary>
    public const string AucunDestinataire = "Aucun destinataire vérifié et actif ne reçoit ce type d’alerte (Administration › Notifications).";

    /// <summary>
    /// Écart de caisse : tout écart non nul est notifié (e-mail, et dans le logiciel par le journal des actions) ;
    /// le SMS seulement au-delà du seuil SMS réglé, à défaut du seuil d'écart de la caisse. Nomme celui qui a compté la caisse
    /// (clôture ou relève).
    /// </summary>
    public Task EcartCaisseAsync(string employe, string poste, decimal ecart, decimal seuilCaisse, CancellationToken ct = default, bool releve = false)
    {
        var montant = (ecart > 0 ? "+" : "") + ecart.ToString("N2", Fr) + " DA";
        // Manque (moins d'argent que l'attendu) ou excédent (plus d'argent) : dit en clair, l'un et l'autre surveillés
        var nature = Pharma.Domain.Caisse.NatureEcart.Libelle(ecart);
        var objet = $"{nature} de caisse {montant} ({poste})";
        return ProtegerAsync(TypeNotification.EcartCaisse, objet, async () =>
        {
            if (ecart == 0) return -1;   // rien à signaler
            var r = await depot.ReglagesAsync(ct);
            var seuil = r.SmsSeuilEcart ?? seuilCaisse;
            var natureSms = Pharma.Domain.Caisse.NatureEcart.EstManque(ecart) ? "Manque" : "Excedent";
            var texte = $"{natureSms} de caisse {montant} a la {(releve ? "releve" : "cloture")} de {employe} ({poste}), seuil {seuil.ToString("N0", Fr)} DA.";
            // E-mail : une information par ligne (les retours à la ligne deviennent des lignes dans l'e-mail, HtmlAlerte)
            return await notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.EcartCaisse,
                $"{nature} de caisse {montant}",
                $"{nature} de caisse à la {(releve ? "relève" : "clôture")}.\n\nCaisse : {poste}\n{(releve ? "Relève faite par" : "Clôturée par")} : {employe}\nÉcart : {montant} ({nature.ToLowerInvariant()})\nSeuil d’alerte SMS : {seuil.ToString("N2", Fr)} DA",
                null, Math.Abs(ecart) > seuil ? texte : null), ct);
        });
    }

    /// <summary>
    /// Ni motif (saisi librement, il pourrait citer un patient) ni liste des patients : produit, lot et nombres seulement.
    /// Patients à contacter : mentionnés seulement si des boîtes du lot ont été vendues.
    /// </summary>
    public Task LotBloqueAsync(string produit, string numeroLot, int boitesEnStock, int boitesVendues, CancellationToken ct = default) =>
        ProtegerAsync(TypeNotification.LotBloque, $"Lot {numeroLot} bloqué : {produit}", async () =>
        {
            var r = await depot.ReglagesAsync(ct);
            var texte = $"Lot {numeroLot} de {produit} bloque (rappel) : {boitesEnStock} boite(s) en stock, {boitesVendues} vendue(s).";
            var suite = boitesVendues > 0
                ? "Patients à contacter : liste dans le logiciel (Stock, Traçabilité)."
                : "Aucune boîte vendue : aucun patient à contacter.";
            return await notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.LotBloque,
                $"Lot {numeroLot} bloqué : {produit}",
                $"Le lot {numeroLot} de {produit} a été bloqué (rappel).\n\nBoîtes en stock : {boitesEnStock}\nBoîtes déjà vendues : {boitesVendues}\n\n{suite}",
                null, r.SmsLotBloque ? texte : null), ct);
        });

    /// <summary>
    /// Ancien lot délaissé : message calculé en base (produit, lots, vendeurs et nombres de boîtes, aucune donnée de patient).
    /// SMS avec le réglage des SMS de lot (court, sans accents : TexteSms le prépare).
    /// </summary>
    public Task SurveillanceAsync(string message, bool urgent, CancellationToken ct = default)
    {
        var objet = urgent ? "URGENT : contrôle interne, point à examiner" : "Contrôle interne : point à examiner";
        return ProtegerAsync(TypeNotification.Surveillance, objet, async () =>
        {
            var r = await depot.ReglagesAsync(ct);
            return await notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.Surveillance, objet,
                $"{message}\n\nDétail dans le logiciel : Contrôle interne (titulaire).", null, r.SmsLotBloque ? $"{objet}. {message}" : null), ct);
        });
    }

    public Task FondCaisseCorrigeAsync(string message, CancellationToken ct = default)
    {
        const string objet = "Contrôle interne : fond de caisse corrigé à l’ouverture";
        return ProtegerAsync(TypeNotification.Surveillance, objet, () =>
            notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.Surveillance, objet,
                $"{message}\n\nDétail dans le logiciel : Administration › Caisse, journal des actions sensibles.", null, null), ct));
    }

    public Task LotDelaisseAsync(string message, bool urgent, CancellationToken ct = default)
    {
        var objet = urgent ? "URGENT : ancien lot délaissé, inventaire à faire" : "Ancien lot délaissé, inventaire à faire";
        return ProtegerAsync(TypeNotification.LotDelaisse, objet, async () =>
        {
            var r = await depot.ReglagesAsync(ct);
            return await notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.LotDelaisse, objet,
                $"{message}\n\nDans le logiciel : Alertes, « Lancer l’inventaire de ce produit ».",
                null, r.SmsLotBloque ? $"{objet}. {message}" : null), ct);
        });
    }

    public Task SynchronisationAsync(string objet, string detail, string sms, CancellationToken ct = default) =>
        ProtegerAsync(TypeNotification.Synchronisation, objet, async () =>
        {
            var r = await depot.ReglagesAsync(ct);
            return await notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.Synchronisation, objet,
                detail, null, r.SmsSauvegarde ? sms : null), ct);
        });

    // Sujet dédié « second_serveur » (script 188) : réglable comme les autres sujets (destinataires, canaux)
    public Task SecondServeurAsync(string objet, string detail, string sms, CancellationToken ct = default) =>
        SecondServeurMisEnFileAsync(objet, detail, sms, ct);

    // Revue n° 8 : mis en file (et signalé faute de mieux) par la source sans verrou de lecture seule : un serveur écarté prévient encore
    // le titulaire ; le nombre de messages mis en file est rendu (route inter-serveurs « alerte » : non 2xx si rien n'est parti)
    public Task<int> SecondServeurMisEnFileAsync(string objet, string detail, string sms, CancellationToken ct = default)
    {
        var (d, n) = sansVerrou is { } sv ? (sv.Depot, (INotificationService)new NotificationService(sv.Depot, pharmacie)) : (depot, notifications);
        return ProtegerAsync(TypeNotification.SecondServeur, objet, async () =>
        {
            var r = await d.ReglagesAsync(ct);
            return await n.MettreEnFileAsync(new ContenuNotification(TypeNotification.SecondServeur, objet, detail, null,
                r.SmsSauvegarde ? sms : null), ct);
        }, sansVerrou?.NonEnvoyees);
    }

    // Même sujet existant que les alertes techniques (aucun nouveau sujet : il exigerait de modifier les contraintes de la base)
    public Task<int> OffreAsync(string objet, string detail, string sms, CancellationToken ct = default) =>
        ProtegerAsync(TypeNotification.Synchronisation, objet, async () =>
        {
            var r = await depot.ReglagesAsync(ct);
            return await notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.Synchronisation, objet, detail, null,
                r.SmsSauvegarde ? sms : null), ct);
        });

    // Départ d'un réseau depuis le poste : sujet des alertes techniques (ni commande ni garde) ; e-mail seulement
    public Task<int> ReseauQuitteAsync(string objet, string detail, CancellationToken ct = default) =>
        ProtegerAsync(TypeNotification.Synchronisation, objet, () =>
            notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.Synchronisation, objet, detail, null, null), ct));

    // Connexion hors API à la base : alerte de sécurité urgente (e-mail et SMS), sujet du contrôle interne, jamais conditionnée par l'offre
    public Task<int> ConnexionBaseExterneAsync(string detail, string sms, CancellationToken ct = default)
    {
        const string objet = "URGENT : connexion à la base de données hors du logiciel";
        return ProtegerAsync(TypeNotification.Surveillance, objet, () =>
            notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.Surveillance, objet, detail, null, sms), ct));
    }

    // Sujet dédié « commandes_gardes » (script 193, décision du titulaire du 2026-11-29) ; e-mail seulement, pas de SMS
    public Task<int> GardeAsync(string objet, string detail, CancellationToken ct = default) =>
        ProtegerAsync(TypeNotification.CommandesGardes, objet, () =>
            notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.CommandesGardes, objet, detail, null, null), ct));

    // Même sujet que le rappel de garde ; e-mail seulement
    public Task<int> SaisonAsync(string objet, string detail, CancellationToken ct = default) =>
        ProtegerAsync(TypeNotification.CommandesGardes, objet, () =>
            notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.CommandesGardes, objet, detail, null, null), ct));

    public Task ReglagesImposesAsync(IReadOnlyList<Reglages.ReglageImpose> tables, CancellationToken ct = default)
    {
        if (tables.Count == 0) return Task.CompletedTask;
        const string objet = "Réglages fixés par le serveur central";
        return ProtegerAsync(TypeNotification.ReglagesCentraux, objet, async () =>
        {
            var r = await depot.ReglagesAsync(ct);
            var lignes = tables.Select(t => $"- {t.Libelle} : fixé par le serveur central" +
                (t.ValeurRemplacee ? " ; votre valeur a été remplacée, l’ancienne est au journal" : "") +
                (t.RemisesLocalesArretees > 0 ? $" ; {t.RemisesLocalesArretees} remise(s) locale(s) arrêtée(s) (conservées dans la liste, jamais supprimées)" : "") + ".");
            var detail = "Le serveur central impose désormais ces réglages à l’officine :" + Environment.NewLine + string.Join(Environment.NewLine, lignes)
                + Environment.NewLine + Environment.NewLine + "Le détail (valeur avant et après) est dans le journal du logiciel.";
            return await notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.ReglagesCentraux, objet, detail, null,
                r.SmsSauvegarde ? $"{objet}: {tables.Count} reglage(s), voir le journal du logiciel." : null), ct);
        });
    }

    public Task SauvegardeEnEchecAsync(bool disqueAbsent, string detail, CancellationToken ct = default)
    {
        var objet = disqueAbsent ? "Sauvegarde impossible : disque externe absent" : "Sauvegarde échouée";
        return ProtegerAsync(TypeNotification.Sauvegarde, objet, async () =>
        {
            var r = await depot.ReglagesAsync(ct);
            return await notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.Sauvegarde, objet,
                $"{objet}.\n\n{detail}", null, r.SmsSauvegarde ? $"{objet}. {detail}" : null), ct);
        });
    }

    public Task SansSauvegardeDisqueAsync(int jours, string detail, CancellationToken ct = default)
    {
        var objet = $"Aucune sauvegarde sur disque externe depuis {jours} jour(s)";
        return ProtegerAsync(TypeNotification.Sauvegarde, objet, async () =>
        {
            var r = await depot.ReglagesAsync(ct);
            return await notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.Sauvegarde, objet,
                $"{objet}.\n\n{detail}", null, r.SmsSauvegarde ? $"{objet}. Branchez le disque de sauvegarde." : null), ct);
        });
    }

    /// <summary>Ordonnances Qarib déclinées à la réception au-delà du seuil, par employé (envoyé avec les alertes de la caisse, comme les annulations).</summary>
    public Task RefusQaribAsync(string employe, int refus, int seuil, string periode, CancellationToken ct = default) =>
        ProtegerAsync(TypeNotification.EcartCaisse, $"{refus} ordonnances Qarib déclinées par {employe} ({periode})", () =>
            notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.EcartCaisse,
                $"{refus} ordonnances Qarib déclinées par {employe} ({periode})",
                $"Ordonnances Tracodex Qarib déclinées à la réception sans être ouvertes.\n\nEmployé : {employe}\nRefus : {refus} ({periode})\nSeuil d’alerte : {seuil}\n\nDétail : journal des actions.",
                null, $"{refus} ordonnances Qarib declinees par {employe} ({periode}, seuil {seuil})."), ct));

    /// <summary>
    /// Refus Tracodex Qarib interrompu : même envoi qu'une alerte de sécurité (toujours faite, quels que soient les packs), mais avec son propre
    /// texte : le renvoi vers « Contrôle interne » n'y montrait rien. Aucune donnée de patient.
    /// </summary>
    public Task RefusQaribInterrompuAsync(int nombre, CancellationToken ct = default)
    {
        var objet = $"Refus Tracodex Qarib interrompu : {nombre} ordonnance{(nombre > 1 ? "s remises" : " remise")} à juger";
        return ProtegerAsync(TypeNotification.Surveillance, objet, async () =>
        {
            var r = await depot.ReglagesAsync(ct);
            return await notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.Surveillance, objet,
                "Un refus à la réception a été interrompu avant la réponse du serveur central (poste ou serveur arrêté) : "
                + "l’ordonnance retenue a été remise à juger.\n\n"
                + $"Ordonnances remises à juger : {nombre}\n\n"
                + "À faire : la juger ou la décliner de nouveau dans Patients › Ordonnances Qarib.\n"
                + "Détail : journal des actions (« patient_refus_interrompu_libere », avec l’employé).",
                null, r.SmsLotBloque ? $"{objet}." : null), ct);
        });
    }

    /// <summary>Annulations de vente au-delà du seuil sur une même session de caisse (envoyé avec les alertes d'écart de caisse).</summary>
    public Task AnnulationsAsync(string poste, int annulations, int seuil, CancellationToken ct = default) =>
        ProtegerAsync(TypeNotification.EcartCaisse, $"{annulations} ventes annulées sur la caisse {poste}", () =>
            notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.EcartCaisse,
                $"{annulations} ventes annulées sur la caisse {poste}",
                $"Ventes annulées depuis l’ouverture de la caisse.\n\nCaisse : {poste}\nAnnulations : {annulations}\nSeuil d’alerte : {seuil}\n\nDétail : journal des actions.",
                null, $"{annulations} ventes annulees sur la caisse {poste} (seuil {seuil})."), ct));

    /// <summary>Écarts d'inventaire au-delà des seuils : le titulaire doit les valider (Stock, Inventaire).</summary>
    public Task EcartsInventaireAsync(string rayon, int lignes, int boites, decimal valeur, CancellationToken ct = default)
    {
        var montant = (valeur > 0 ? "+" : "") + valeur.ToString("N2", Fr) + " DA";
        var signe = (boites > 0 ? "+" : "") + boites;
        return ProtegerAsync(TypeNotification.EcartInventaire, $"Inventaire rayon {rayon} : {lignes} écart(s) à valider", () =>
            notifications.MettreEnFileAsync(new ContenuNotification(TypeNotification.EcartInventaire,
                $"Inventaire rayon {rayon} : {lignes} écart(s) à valider",
                $"Écarts d’inventaire au-delà des seuils, à valider.\n\nRayon : {rayon}\nÉcarts : {lignes}\nBoîtes : {signe}\nValeur au prix d’achat : {montant}\n\nÀ faire : validez-les ou faites recompter (Stock, Inventaire).",
                null, $"Inventaire rayon {rayon} : {lignes} ecart(s) a valider ({signe} boite(s), {montant})."), ct));
    }

    /// <param name="mise">Nombre de messages mis en file (négatif : rien à envoyer, pas un échec).</param>
    /// <returns>Nombre de messages mis en file (0 en cas de panne ou sans destinataire).</returns>
    /// <param name="signalement">Alertes non envoyées à utiliser à la place de celles de la portée (source sans verrou, revue n° 8).</param>
    private async Task<int> ProtegerAsync(TypeNotification type, string objet, Func<Task<int>> mise, IAlertesNonEnvoyees? signalement = null)
    {
        var signale = signalement ?? nonEnvoyees;
        int misEnFile;
        try
        {
            misEnFile = await mise();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Panne : toujours signalée
            // Au journal : le type seulement (l'objet peut citer un employé ou un patient)
            trace?.Erreur($"Alerte au titulaire non mise en file : {type}", e);
            await AlerteNonEnvoyeeSignalee.NoterAsync(signale, trace, type, objet, $"Mise en file impossible : {e.Message}");
            return 0;
        }
        if (misEnFile != 0) return misEnFile;
        // Faute de destinataire : signalée seulement si le titulaire l'a demandé (réglage, actif par défaut ; illisible : signalée)
        if (!await AlerteNonEnvoyeeSignalee.SansDestinataireASignalerAsync(depot, trace)) return 0;
        await AlerteNonEnvoyeeSignalee.NoterAsync(signale, trace, type, objet, AucunDestinataire);
        return 0;
    }
}

/// <summary>
/// Revue n° 8 : dépôt des notifications (file limitée au sujet « second_serveur ») et alertes non envoyées sur une source sans le verrou
/// de lecture seule : un serveur écarté met encore en file, envoie et signale les alertes de la bascule.
/// </summary>
public sealed record NotificationsSansVerrou(INotificationsDepot Depot, IAlertesNonEnvoyees NonEnvoyees);

// ---- Alertes qui n'ont pas pu partir (bandeau du titulaire) ----------------------

/// <summary>Alerte au titulaire qui n'a pas pu partir : mise en file impossible, aucun destinataire, ou envoi abandonné.</summary>
public sealed record AlerteNonEnvoyee(long Id, string Type, string Objet, string Raison, DateTime CreeLe);

/// <summary>Alertes non encore vues par le titulaire : nombre total et les plus récentes.</summary>
public sealed record AlertesNonEnvoyeesNonVues(int Nombre, IReadOnlyList<AlerteNonEnvoyee> Dernieres);

public interface IAlertesNonEnvoyees
{
    Task NoterAsync(TypeNotification type, string objet, string raison, CancellationToken ct = default);
    /// <summary>Alertes non vues, la plus récente d'abord, par page ; texte : objet ou raison (contient) ; null : toutes.</summary>
    Task<AlertesNonEnvoyeesNonVues> NonVuesAsync(string? texte, Commun.DemandePage page, CancellationToken ct = default);
    /// <summary>Marque vues les alertes non vues jusqu'à l'identifiant affiché (celles arrivées depuis restent signalées).</summary>
    Task<int> MarquerVuesAsync(long jusquA, long utilisateurId, CancellationToken ct = default);
}

public static class AlerteNonEnvoyeeSignalee
{
    /// <summary>Mémorise l'échec pour le bandeau ; si la base est elle-même indisponible, seul le journal du serveur le garde.</summary>
    public static async Task NoterAsync(IAlertesNonEnvoyees? nonEnvoyees, ITraceErreurs? trace, TypeNotification type, string objet, string raison)
    {
        if (nonEnvoyees is null) return;
        try { await nonEnvoyees.NoterAsync(type, objet, raison, CancellationToken.None); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            trace?.Erreur($"Alerte non envoyée non mémorisée pour le titulaire : {type}", e);
        }
    }

    /// <summary>
    /// Réglage du titulaire : signaler une alerte partie vers aucun destinataire vérifié (actif par défaut). Réglages illisibles : oui
    /// (mieux vaut un signalement de trop qu'une alerte perdue en silence).
    /// </summary>
    public static async Task<bool> SansDestinataireASignalerAsync(INotificationsDepot depot, ITraceErreurs? trace)
    {
        try { return (await depot.ReglagesAsync(CancellationToken.None)).SignalerSansDestinataire; }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            trace?.Erreur("Réglages des notifications illisibles : alerte sans destinataire signalée par prudence", e);
            return true;
        }
    }

    /// <summary>
    /// Après l'opération déjà enregistrée : une erreur avant ou pendant l'alerte (lecture du détail…) ne la fait jamais échouer ;
    /// elle est inscrite au journal du serveur.
    /// </summary>
    public static async Task SansBlocageAsync(Func<Task> alerte, string quoi, ITraceErreurs? trace)
    {
        try { await alerte(); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            trace?.Erreur($"Alerte au titulaire non envoyée : {quoi}", e);
        }
    }
}

/// <summary>Bandeau de l'accueil : réservé au titulaire.</summary>
public sealed class ConsulterAlertesNonEnvoyees(IAlertesNonEnvoyees nonEnvoyees, IPermissionService droits)
{
    public async Task<AlertesNonEnvoyeesNonVues> ExecuterAsync(long utilisateurId, string? texte = null, Commun.DemandePage? page = null, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter les alertes non envoyées", ct);
        return await nonEnvoyees.NonVuesAsync(string.IsNullOrWhiteSpace(texte) ? null : texte.Trim(), page ?? new Commun.DemandePage(), ct);
    }
}

public sealed class MarquerAlertesNonEnvoyeesVues(IAlertesNonEnvoyees nonEnvoyees, IPermissionService droits)
{
    public async Task<int> ExecuterAsync(long jusquA, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "marquer les alertes non envoyées comme vues", ct);
        if (jusquA <= 0) throw new RegleMetierException("Aucune alerte à marquer comme vue.");
        return await nonEnvoyees.MarquerVuesAsync(jusquA, utilisateurId, ct);
    }
}

// ---- Administration : réglages, destinataires, test, file ---------------------

public sealed class ObtenirReglagesNotification(INotificationsDepot depot, IPermissionService droits)
{
    public async Task<ReglagesNotification> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter les réglages des notifications", ct);
        return await depot.ReglagesAsync(ct);
    }
}

public sealed partial class ModifierReglagesNotification(INotificationsDepot depot, IProtectionSecret secrets, IJournal journal, IPermissionService droits,
    Securite.VerificationMotDePasseActuel verification, SuperAdmin.EnvoiCodeSuperAdmin? copieSuperAdmin = null)
{
    public const string ChampMotDePasseTitulaire = "mot_de_passe_titulaire";

    [System.Text.RegularExpressions.GeneratedRegex(@"^COM\d{1,3}$", System.Text.RegularExpressions.RegexOptions.IgnoreCase)]
    private static partial System.Text.RegularExpressions.Regex FormatPort();

    /// <param name="motDePasseTitulaire">Mot de passe du titulaire, ressaisi (les réglages portent le serveur e-mail et son mot de passe).</param>
    public async Task ExecuterAsync(ModificationReglagesNotification m, long utilisateurId, CancellationToken ct = default, string? motDePasseTitulaire = null)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "modifier les réglages des notifications", ct);
        await verification.VerifierAsync(utilisateurId, motDePasseTitulaire, "reglages_notification", ChampMotDePasseTitulaire, ct);
        static string? Net(string? s) => string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        var r = m with
        {
            SmtpServeur = Net(m.SmtpServeur), SmtpExpediteur = Net(m.SmtpExpediteur), SmtpIdentifiant = Net(m.SmtpIdentifiant),
            ModemPort = Net(m.ModemPort)?.ToUpperInvariant()
        };
        if (r.SmtpPort is < 1 or > 65535) throw new RegleMetierException("Port SMTP entre 1 et 65535.", "smtp_port");
        if (r.SmtpExpediteur is not null && !r.SmtpExpediteur.Contains('@')) throw new RegleMetierException("Adresse de l’expéditeur invalide.", "smtp_expediteur");
        if ((r.SmtpServeur is null) != (r.SmtpExpediteur is null))
            throw new RegleMetierException("Renseignez à la fois le serveur SMTP et l’adresse de l’expéditeur, ou aucun des deux.");
        if (r.ModemPort is not null && !FormatPort().IsMatch(r.ModemPort)) throw new RegleMetierException("Port du modem invalide (ex. COM3).");
        if (r.SmsSeuilEcart is < 0) throw new RegleMetierException("Le seuil d’écart ne peut pas être négatif.", "sms_seuil");

        var changer = m.NouveauMotDePasse is not null;
        var chiffre = string.IsNullOrEmpty(m.NouveauMotDePasse) ? null : secrets.Chiffrer(m.NouveauMotDePasse);
        await depot.EnregistrerReglagesAsync(r, changer, chiffre, ct);
        // Copie pour le code du super admin (envoyé même si la base est détruite) ; un échec n'empêche pas l'enregistrement
        try { copieSuperAdmin?.Recopier(r with { NouveauMotDePasse = m.NouveauMotDePasse }); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException) { }
        await journal.EcrireAsync(utilisateurId, "reglages_notification", "parametre_notification", 1,
            new Dictionary<string, object?>
            {
                ["smtp"] = r.SmtpServeur, ["modem"] = r.ModemPort, ["mot_de_passe_modifie"] = changer,
                ["signaler_sans_destinataire"] = r.SignalerSansDestinataire
            },
            Domain.Securite.Permissions.AdminParametres, ct);
    }
}

public sealed class ListerDestinataires(INotificationsDepot depot, IPermissionService droits)
{
    public async Task<IReadOnlyList<Destinataire>> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter les destinataires", ct);
        return await depot.DestinatairesAsync(ct);
    }
}

/// <summary>Création ou modification ; un changement d'adresse retire la vérification.</summary>
public sealed class EnregistrerDestinataire(INotificationsDepot depot, IPermissionService droits, IJournal journal)
{
    public async Task<long> ExecuterAsync(long? id, SaisieDestinataire s, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "renseigner les destinataires des alertes", ct);
        RegleDestinataire.Verifier(s.Nom, s.Email, s.Telephone, s.CanalEmail, s.CanalSms, s.Types);
        var propre = s with
        {
            Nom = s.Nom!.Trim(),
            Email = string.IsNullOrWhiteSpace(s.Email) ? null : s.Email.Trim(),
            Telephone = string.IsNullOrWhiteSpace(s.Telephone) ? null : RegleDestinataire.NormaliserTelephone(s.Telephone)
        };
        if (id is null)
        {
            var nouveau = await depot.CreerDestinataireAsync(propre, ct);
            await Journaliser(nouveau, propre, utilisateurId, ct);
            return nouveau;
        }

        var avant = (await depot.DestinatairesAsync(ct)).FirstOrDefault(d => d.Id == id) ?? throw new RegleMetierException("Destinataire introuvable.");
        await depot.ModifierDestinataireAsync(id.Value, propre, ct);
        if (avant.Email != propre.Email || avant.Telephone != propre.Telephone)
            await depot.MarquerValideAsync(id.Value, false, ct);
        await Journaliser(id.Value, propre, utilisateurId, ct);
        return id.Value;
    }

    private Task Journaliser(long id, SaisieDestinataire d, long utilisateurId, CancellationToken ct) =>
        journal.EcrireAsync(utilisateurId, "destinataire_notification", "destinataire_notification", id,
            new Dictionary<string, object?> { ["nom"] = d.Nom, ["email"] = d.Email, ["telephone"] = d.Telephone, ["actif"] = d.Actif },
            Domain.Securite.Permissions.AdminParametres, ct);
}

/// <summary>Message de test vers un destinataire enregistré (même non vérifié : c'est ce qui permet de le vérifier).</summary>
public sealed class EnvoyerMessageTest(INotificationsDepot depot, IPermissionService droits, Administration.IPharmacie? pharmacie = null)
{
    public async Task<int> ExecuterAsync(long destinataireId, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "envoyer un message de test", ct);
        var d = (await depot.DestinatairesAsync(ct)).FirstOrDefault(x => x.Id == destinataireId)
                ?? throw new RegleMetierException("Destinataire introuvable : seules les adresses enregistrées reçoivent des messages.");
        if (!d.Actif) throw new RegleMetierException("Destinataire désactivé.");
        var reglages = await depot.ReglagesAsync(ct);
        var contenu = new ContenuNotification(TypeNotification.Test, "Tracodex Officine : message de test",
            $"Bonjour {d.Nom}, ce message de test confirme que vous recevrez les alertes de la pharmacie. Signalez sa réception au titulaire pour valider votre adresse.",
            null, "Tracodex Officine : message de test. Signalez sa reception au titulaire pour valider votre numero.");
        var messages = NotificationService.Construire(contenu, [d], reglages.SmsActifs, await NotificationService.SignatureAsync(pharmacie, ct));
        if (messages.Count == 0)
            throw new RegleMetierException(d.CanalSms && !reglages.SmsActifs ? "Modem GSM non configuré : aucun SMS possible." : "Aucun canal utilisable pour ce destinataire.");
        await depot.AjouterMessagesAsync(messages, ct);
        return messages.Count;
    }
}

public sealed class ValiderDestinataire(INotificationsDepot depot, IPermissionService droits)
{
    public async Task ExecuterAsync(long id, bool valide, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "valider un destinataire", ct);
        // Vérifier une adresse se fait par le code reçu (VerifierCodeDestinataire) ; ici, seulement retirer la vérification
        if (valide) throw new RegleMetierException("Pour vérifier une adresse, cliquez sur « Vérifier » et saisissez le code reçu par le destinataire.");
        if (!await depot.MarquerValideAsync(id, valide, ct)) throw new RegleMetierException("Destinataire introuvable.");
    }
}

/// <summary>Filtres de la file des messages : type (objet), statut, période de création (jours inclus).</summary>
public sealed record FiltreFile(string? Type = null, string? Statut = null, DateOnly? Du = null, DateOnly? Au = null);

public interface IFileMessagesLecture
{
    Task<Page<MessageEnFile>> PageAsync(DemandePage page, FiltreFile filtre, CancellationToken ct = default);
}

public sealed class ConsulterFileMessages(INotificationsDepot depot, IPermissionService droits, IFileMessagesLecture? pages = null)
{
    public static readonly IReadOnlyList<string> Statuts = ["en_attente", "envoye", "echec"];

    /// <summary>File paginée et filtrée (écran Administration, Notifications), comme les autres listes.</summary>
    public async Task<Page<MessageEnFile>> PageAsync(DemandePage page, FiltreFile filtre, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter la file des messages", ct);
        if (filtre.Du is { } du && filtre.Au is { } au && au < du) throw new RegleMetierException("La date de fin précède la date de début.", "au");
        if (filtre.Statut is { } s && !Statuts.Contains(s)) throw new RegleMetierException("Statut inconnu.", "statut");
        if (filtre.Type is { } t && !Enum.GetValues<TypeNotification>().Any(x => x.Code() == t)) throw new RegleMetierException("Type de message inconnu.", "type");
        return await (pages ?? throw new InvalidOperationException("Lecture paginée de la file non branchée.")).PageAsync(page, filtre, ct);
    }

    public async Task<IReadOnlyList<MessageEnFile>> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter la file des messages", ct);
        return await depot.FileAsync(100, ct);
    }
}
