using System.Collections.Concurrent;
using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.SecondServeur;
using Pharma.Application.Securite;

namespace Pharma.Application.SecuriteBase;

// Lot « export » (décisions du titulaire du 2026-12-13, docs/securite-et-droits.md) : connexions à la base qui ne viennent pas de l'API,
// interventions d'un tiers sur le PC serveur, contrôle de la séparation des rôles (111b). Tables du script 241.

/// <summary>Session PostgreSQL ouverte sur la base (une ligne de pg_stat_activity, type « client backend »).</summary>
/// <param name="Adresse">Adresse du client : PostgreSQL ne la montre au compte de l'API que pour ses propres sessions (donc null pour les autres).</param>
public sealed record SessionBase(int Pid, string? Compte, string? Application, DateTime DebutSession, string? Adresse);

/// <summary>Noms d'application reconnus (pg_stat_activity.application_name). Le nom seul ne prouve rien : il se falsifie.</summary>
public static class NomsApplicationBase
{
    /// <summary>Connexions du pool de l'API.</summary>
    public const string Api = "PharmaOfficine.Api";
    /// <summary>Source propre de l'API (écart gardé en base, journal du serveur) : nom distinct pour ne pas compter ses transactions dans l'attente du retrait.</summary>
    public const string ApiEcart = "PharmaOfficine.Api.Ecart";
    /// <summary>Outils Tracodex (Pharma.Outils) : « Tracodex.Outil… ». Sans alerte urgente, mais journalisés.</summary>
    public const string PrefixeOutil = "Tracodex.Outil";
    /// <summary>pg_dump et pg_restore lancés par l'API (sauvegarde, restauration).</summary>
    public const string Sauvegarde = "Tracodex.Sauvegarde";
    /// <summary>Connexions ponctuelles de l'API ou de l'API de l'autre serveur (relevé du 2e serveur, marqueur de démonstration).</summary>
    public const string ApiPonctuelle = "Tracodex.Api";

    /// <summary>Outil en ligne de commande (Pharma.Outils) : nom déclaré, jamais prouvé (2026-12-16 : alerte normale, plus d'exemption).</summary>
    public static bool EstOutilTracodex(string? application) =>
        application is { Length: > 0 } a && a.StartsWith(PrefixeOutil, StringComparison.Ordinal);

    /// <summary>Connexion ponctuelle de l'API (« Tracodex.Api… ») ou sauvegarde lancée par elle (« Tracodex.Sauvegarde… ») : nom déclaré, à prouver.</summary>
    public static bool EstConnexionApi(string? application) =>
        application is { Length: > 0 } a && (a.StartsWith(ApiPonctuelle, StringComparison.Ordinal) || a.StartsWith(Sauvegarde, StringComparison.Ordinal));

    /// <summary>
    /// Session reconnue comme outil Tracodex (journalisée sans alerte) : nom d'outil ET même compte PostgreSQL que l'API (revue du
    /// 2026-12-14 : le nom seul se falsifie, « psql … application_name=Tracodex.Outil » sous un autre compte coupait l'alerte). Un outil
    /// lancé sous le superutilisateur (bascule, restauration) est donc signalé comme toute connexion hors API. Compte de l'API inconnu : aucune exemption.
    /// </summary>
    public static bool EstOutilTracodex(string? application, string? compte, string? compteApi) =>
        EstOutilTracodex(application) && compteApi is { Length: > 0 } && string.Equals(compte, compteApi, StringComparison.Ordinal);
}

/// <summary>
/// Point 5 de la revue du 2026-12-16 (choix b du titulaire) : jeton à usage unique des connexions que l'API lance hors de ses pools par un
/// programme (pg_dump, pg_restore, psql) dont elle ne connaît pas la session. Nom d'application « préfixe.jeton » ; le jeton n'existe que dans la
/// mémoire de l'API, il est lié à la PREMIÈRE session qui le présente (pid et début) : une autre session qui le réutilise, ou un jeton inventé,
/// n'est pas reconnue. Un jeton jamais présenté expire au bout de 10 minutes.
/// </summary>
public sealed class JetonsConnexion(TimeProvider? temps = null)
{
    /// <summary>Registre unique du processus de l'API (les connexions sont ouvertes hors du conteneur de services).</summary>
    public static readonly JetonsConnexion Commun = new();
    public static readonly TimeSpan DelaiPremiereVue = TimeSpan.FromMinutes(10);
    private static readonly TimeSpan Conservation = TimeSpan.FromDays(1);
    private readonly TimeProvider _temps = temps ?? TimeProvider.System;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, (DateTime Cree, int? Pid, DateTime? Debut)> _jetons = new();

    /// <summary>Nom d'application à donner à la connexion (63 caractères au plus) : « Tracodex.Sauvegarde.3f9c… ».</summary>
    public string Nom(string prefixe)
    {
        var maintenant = _temps.GetUtcNow().UtcDateTime;
        foreach (var (j, e) in _jetons)
            if (maintenant - e.Cree > Conservation) _jetons.TryRemove(j, out _);
        var jeton = Convert.ToHexString(System.Security.Cryptography.RandomNumberGenerator.GetBytes(8)).ToLowerInvariant();
        _jetons[jeton] = (maintenant, null, null);
        return $"{prefixe}.{jeton}";
    }

    /// <summary>Vrai si la session présente un jeton émis par l'API, pas encore lié à une autre session.</summary>
    public bool Reconnaitre(string? application, int pid, DateTime debutSession)
    {
        if (!NomsApplicationBase.EstConnexionApi(application) || application!.LastIndexOf('.') is var i && i < 0) return false;
        var jeton = application[(i + 1)..];
        if (jeton.Length != 16 || !_jetons.TryGetValue(jeton, out var e)) return false;
        if (e.Pid is { } p) return p == pid && e.Debut == debutSession;
        // Session ouverte avant l'émission du jeton (marge de 5 s) ou jeton jamais présenté à temps : refus
        if (debutSession < e.Cree.AddSeconds(-5) || _temps.GetUtcNow().UtcDateTime - e.Cree > DelaiPremiereVue) return false;
        return _jetons.TryUpdate(jeton, (e.Cree, pid, debutSession), e);
    }
}

/// <summary>Sessions physiques ouvertes par l'API elle-même (pools). Couple (pid, début de session) : un pid réutilisé par une autre session n'est pas reconnu.</summary>
public interface ISessionsApi
{
    bool Connue(int pid, DateTime debutSession);
    /// <summary>
    /// Oublie les sessions qui ne sont plus ouvertes (pids absents de la liste) et ouvertes avant <paramref name="ouvertesAvantUtc"/> : une session
    /// ouverte par le pool entre le relevé et cet appel est absente du relevé mais bien ouverte ; l'oublier la ferait relever « hors API » au passage suivant.
    /// </summary>
    void Oublier(IReadOnlySet<int> pidsOuverts, DateTime ouvertesAvantUtc);
}

/// <summary>Une connexion hors API journalisée.</summary>
public sealed record ConnexionExterne(long Id, DateTime DetecteeLe, int Pid, DateTime DebutSession, string? Compte, string? Application, string? Adresse,
    bool OutilTracodex, long? InterventionId, bool AlerteEnvoyee, DateTime? VueLe, string? VuePar);

public sealed record FiltreConnexions(DateOnly? Du, DateOnly? Au, bool? Vues, bool? OutilTracodex);

/// <summary>Intervention d'un tiers sur le PC serveur (compte Windows temporaire). Le rapport n'est rempli que dans le détail.</summary>
public sealed record InterventionTechnique(long Id, DateTime OuverteLe, DateTime FinPrevueLe, DateTime? FermeeLe, string CompteWindows, string Intervenant,
    string? Societe, string Motif, string OuvertePar, string? Rapport, bool ARapport, DateTime? RapportEnvoyeLe);

/// <summary>Journal inaltérable dont la séparation des rôles (111b) n'est pas faite.</summary>
public sealed record JournalNonProtege(string Table, string Proprietaire, bool ProprietaireEstApi, bool DeclencheurDesactive);

public sealed record ControleRoles(IReadOnlyList<JournalNonProtege> Journaux)
{
    /// <summary>Vrai si aucun journal n'appartient au compte de l'API (ou à un rôle dont il est membre) et si aucun déclencheur n'est désactivé.</summary>
    public bool Conforme => Journaux.Count == 0;
    public IReadOnlyList<string> TablesProprietaireApi => Journaux.Where(j => j.ProprietaireEstApi).Select(j => j.Table).ToList();
    public IReadOnlyList<string> TablesDeclencheurDesactive => Journaux.Where(j => j.DeclencheurDesactive).Select(j => j.Table).ToList();
}

public interface ISecuriteBaseDepot
{
    /// <summary>Sessions « client backend » de la base courante, hors celle qui lit.</summary>
    Task<IReadOnlyList<SessionBase>> SessionsAsync(CancellationToken ct = default);
    /// <summary>Vrai si la fonction d'administrateur du script 245b est en place : la sonde voit alors les sessions de tous les comptes.</summary>
    Task<bool> VisibiliteCompleteAsync(CancellationToken ct = default);
    /// <summary>Intervention ouverte à cet instant (non fermée, entre son ouverture et sa fin prévue), la plus récente ; null sinon.</summary>
    Task<long?> InterventionOuverteAsync(CancellationToken ct = default);
    /// <summary>Inscrit la session ; faux si elle l'était déjà (une session = un pid et un début).</summary>
    Task<bool> EnregistrerAsync(SessionBase session, bool outilTracodex, long? interventionId, CancellationToken ct = default);
    /// <summary>Connexions dont l'alerte n'est pas encore partie (outils en ligne de commande compris : alerte normale, revue du 2026-12-16).</summary>
    Task<IReadOnlyList<ConnexionExterne>> NonAlerteesAsync(CancellationToken ct = default);
    Task MarquerAlerteesAsync(IReadOnlyList<long> ids, CancellationToken ct = default);
    Task<Page<ConnexionExterne>> ConnexionsAsync(FiltreConnexions filtre, DemandePage page, CancellationToken ct = default);
    /// <summary>Faux si la connexion n'existe pas ; déjà vue : reste vue (une seule fois).</summary>
    Task<bool> MarquerVueAsync(long id, long utilisateurId, CancellationToken ct = default);
    /// <summary>Connexions hors outil Tracodex que le titulaire n'a pas encore vues.</summary>
    Task<int> NonVuesAsync(CancellationToken ct = default);
    Task<Page<InterventionTechnique>> InterventionsAsync(DemandePage page, CancellationToken ct = default);
    Task<InterventionTechnique?> InterventionAsync(long id, CancellationToken ct = default);
    /// <summary>Journaux inaltérables dont la protection manque (propriétaire = compte de l'API ou déclencheur désactivé).</summary>
    Task<ControleRoles> ControlerRolesAsync(CancellationToken ct = default);
}

/// <summary>État de la sonde, gardé en mémoire (affiché dans la rubrique « Contrôles »).</summary>
public sealed class EtatSondeBase
{
    /// <summary>Intervalle de sondage de pg_stat_activity.</summary>
    public static readonly TimeSpan Intervalle = TimeSpan.FromSeconds(5);

    private long _derniereLecture;
    private long _derniereErreur;
    private int _echecsConsecutifs;
    private int _sessionsApi;
    private int _sessionsHorsApi;

    public DateTime? DerniereLectureUtc => _derniereLecture == 0 ? null : new DateTime(Interlocked.Read(ref _derniereLecture), DateTimeKind.Utc);
    public DateTime? DerniereErreurUtc => _derniereErreur == 0 ? null : new DateTime(Interlocked.Read(ref _derniereErreur), DateTimeKind.Utc);
    public int EchecsConsecutifs => _echecsConsecutifs;
    public int SessionsApi => _sessionsApi;
    public int SessionsHorsApi => _sessionsHorsApi;

    public void Lecture(DateTime utc, int api, int horsApi)
    {
        Interlocked.Exchange(ref _derniereLecture, utc.Ticks);
        (_sessionsApi, _sessionsHorsApi, _echecsConsecutifs) = (api, horsApi, 0);
    }

    public void Echec(DateTime utc)
    {
        Interlocked.Exchange(ref _derniereErreur, utc.Ticks);
        Interlocked.Increment(ref _echecsConsecutifs);
    }

    /// <summary>Sonde active : une lecture réussie il y a moins de trois intervalles.</summary>
    public bool Active(DateTime maintenantUtc) => DerniereLectureUtc is { } l && maintenantUtc - l <= Intervalle * 3;
}

/// <summary>
/// Un passage de la sonde : relève les sessions ouvertes sur la base par autre chose que l'API (pool de l'API reconnu par pid et début de
/// session, jamais par le seul nom d'application), les inscrit (une ligne par session, liée à l'intervention ouverte s'il y en a une), écrit
/// au journal et prévient le titulaire par UNE alerte urgente par passage. Un outil Tracodex (nom d'application connu) est journalisé sans alerte.
/// Limite : une connexion plus courte que l'intervalle de sondage peut échapper au relevé.
/// </summary>
/// <remarks>
/// Point 5 de la revue du 2026-12-16 (choix b) : une connexion de l'API hors de ses pools n'est plus reconnue à son nom, mais à une preuve :
/// jeton à usage unique (<see cref="JetonsConnexion"/>, programmes lancés par l'API), pid noté au registre (connexions ponctuelles de l'API), ou
/// adresse du 2e serveur déclaré (son API vient contrôler cette base). Un outil en ligne de commande (« Tracodex.Outil… », API souvent arrêtée) est
/// inscrit avec une alerte NORMALE ; toute autre session, nom imité compris, garde l'alerte urgente.
/// </remarks>
public sealed class SurveillerConnexionsBase(ISecuriteBaseDepot depot, ISessionsApi api, IJournalSysteme journal, IAlertesTitulaire alertes, EtatSondeBase etat,
    IHorloge horloge, JetonsConnexion? jetons = null, SecondServeur.ControleAppelantInterServeurs? autreServeur = null)
{
    /// <summary>Une session au nom de l'API, ouverte depuis moins de ce délai, n'est pas encore jugée (le pool l'enregistre à son ouverture).</summary>
    public static readonly TimeSpan DelaiEnregistrementApi = TimeSpan.FromSeconds(3);

    /// <returns>Nombre de sessions suspectes signalées à cette passe.</returns>
    public async Task<int> ExecuterAsync(CancellationToken ct = default)
    {
        IReadOnlyList<SessionBase> sessions;
        var debutReleve = horloge.MaintenantUtc;
        try { sessions = await depot.SessionsAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            etat.Echec(horloge.MaintenantUtc);
            throw;
        }
        api.Oublier(sessions.Select(s => s.Pid).ToHashSet(), debutReleve - DelaiEnregistrementApi);
        var horsApi = sessions.Where(s => !api.Connue(s.Pid, s.DebutSession)).ToList();
        // Compte de l'API : celui de ses propres sessions (la session qui lit est toujours dans le relevé et connue du registre)
        var compteApi = sessions.Where(s => api.Connue(s.Pid, s.DebutSession)).Select(s => s.Compte).FirstOrDefault(c => c is { Length: > 0 });
        etat.Lecture(horloge.MaintenantUtc, sessions.Count - horsApi.Count, horsApi.Count);

        long? intervention = null;
        var interventionLue = false;
        foreach (var s in horsApi)
        {
            // Connexion de l'API en cours d'ouverture : relevée par la sonde avant d'être notée au registre (quelques millisecondes) ; revue au passage suivant
            if (s.Application is { } nom && (nom.StartsWith(NomsApplicationBase.Api, StringComparison.Ordinal) || nom.StartsWith(NomsApplicationBase.ApiPonctuelle, StringComparison.Ordinal))
                && horloge.MaintenantUtc - s.DebutSession < DelaiEnregistrementApi) continue;
            if (await ConnexionApiProuveeAsync(s, compteApi, ct)) continue;
            var outil = NomsApplicationBase.EstOutilTracodex(s.Application, s.Compte, compteApi);
            if (!interventionLue) (intervention, interventionLue) = (await depot.InterventionOuverteAsync(ct), true);
            await depot.EnregistrerAsync(s, outil, intervention, ct);
        }

        // Alerte (et journal) des lignes pas encore signalées : une alerte qui n'a pas pu partir est retentée au passage suivant
        var enAttente = await depot.NonAlerteesAsync(ct);
        if (enAttente.Count == 0) return 0;
        foreach (var c in enAttente)
            await journal.EcrireAsync("connexion_base_externe", "connexion_base_externe", new Dictionary<string, object?>
            {
                ["connexion"] = c.Id, ["pid"] = c.Pid, ["compte"] = c.Compte, ["application"] = c.Application,
                ["debut_session"] = c.DebutSession, ["intervention"] = c.InterventionId
            }, ct);
        // Connexions hors logiciel : alerte urgente ; outils en ligne de commande : alerte normale (chacune marquée après son envoi)
        var externes = enAttente.Where(c => !c.OutilTracodex).ToList();
        var outils = enAttente.Where(c => c.OutilTracodex).ToList();
        if (externes.Count > 0)
        {
            var (detail, sms) = Message(externes);
            await alertes.ConnexionBaseExterneAsync(detail, sms, ct);
            await depot.MarquerAlerteesAsync(externes.Select(c => c.Id).ToList(), ct);
        }
        if (outils.Count > 0)
        {
            await alertes.SurveillanceAsync(MessageOutils(outils), false, ct);
            await depot.MarquerAlerteesAsync(outils.Select(c => c.Id).ToList(), ct);
        }
        return enAttente.Count;
    }

    /// <summary>
    /// Connexion de l'API prouvée (même compte que l'API) : jeton à usage unique émis par cette API, ou connexion ponctuelle venue de l'adresse
    /// du 2e serveur déclaré (contrôle « deux principaux », relevé). Le nom seul ne suffit jamais.
    /// </summary>
    private async Task<bool> ConnexionApiProuveeAsync(SessionBase s, string? compteApi, CancellationToken ct)
    {
        if (compteApi is not { Length: > 0 } || !string.Equals(s.Compte, compteApi, StringComparison.Ordinal)) return false;
        if (jetons?.Reconnaitre(s.Application, s.Pid, s.DebutSession) == true) return true;
        return autreServeur is not null && NomsApplicationBase.EstConnexionApi(s.Application)
            && s.Adresse?.Split('/')[0] is { } a && System.Net.IPAddress.TryParse(a, out var ip) && await autreServeur.AutoriseAsync(ip, ct);
    }

    /// <summary>Alerte normale (contrôle interne) : outil en ligne de commande lancé sur la base ; aucune donnée de patient.</summary>
    public static string MessageOutils(IReadOnlyList<ConnexionExterne> outils)
    {
        static string Nom(string? s) => string.IsNullOrWhiteSpace(s) ? "(sans nom)" : s.Trim();
        var lignes = outils.Take(5).Select(c => $"{Nom(c.Application)} à {c.DebutSession.ToLocalTime():HH:mm:ss}"
            + (c.InterventionId is { } i ? $" (intervention n° {i})" : " (aucune intervention en cours)"));
        return $"Outil Tracodex lancé sur la base de données : {string.Join(", ", lignes)}{(outils.Count > 5 ? $" et {outils.Count - 5} autre(s)" : "")}. "
            + "Vérifiez qu'une installation ou une intervention était prévue (Administration › Sécurité de la base).";
    }

    /// <summary>Texte de l'alerte : comptes et applications seulement (aucune donnée de patient).</summary>
    public static (string Detail, string Sms) Message(IReadOnlyList<ConnexionExterne> connexions)
    {
        static string Nom(string? s) => string.IsNullOrWhiteSpace(s) ? "(sans nom)" : s.Trim();
        var lignes = connexions.Take(5).Select(c =>
            $"- compte {Nom(c.Compte)}, application {Nom(c.Application)}, ouverte à {c.DebutSession.ToLocalTime():HH:mm:ss}"
            + (c.InterventionId is { } i ? $", pendant l’intervention n° {i}" : ", aucune intervention en cours"));
        var suite = connexions.Count > 5 ? $"\n… et {connexions.Count - 5} autre(s)." : "";
        var detail = connexions.Count == 1
            ? "Une connexion à la base de données de l’officine a été relevée, qui ne vient pas du logiciel Tracodex.\n\n"
            : $"{connexions.Count} connexions à la base de données de l’officine ont été relevées, qui ne viennent pas du logiciel Tracodex.\n\n";
        detail += string.Join("\n", lignes) + suite
            + "\n\nÀ faire : vérifiez qui est intervenu sur le PC serveur. Détail et « Marquer comme vue » : Administration › Sécurité de la base.";
        var sms = $"URGENT : {connexions.Count} connexion(s) a la base de donnees hors logiciel Tracodex (compte {Nom(connexions[0].Compte)}). "
            + "Voir Administration, Securite de la base.";
        return (detail, sms);
    }
}

/// <summary>Contrôle de la séparation des rôles PostgreSQL (script 111b) : le compte de l'API ne doit pas posséder les journaux inaltérables.</summary>
public sealed class ControlerSeparationRoles(ISecuriteBaseDepot depot)
{
    public Task<ControleRoles> ExecuterAsync(CancellationToken ct = default) => depot.ControlerRolesAsync(ct);
}

/// <summary>Ce que montre l'écran « Sécurité de la base » et la barre d'état du titulaire.</summary>
public sealed record EtatSecuriteBase(int ConnexionsNonVues, bool SeparationRolesFaite, IReadOnlyList<JournalNonProtege> JournauxNonProteges, bool SondeActive,
    DateTime? DerniereLectureUtc, DateTime? DerniereErreurUtc, int EchecsConsecutifs, int SessionsApi, int SessionsHorsApi, int IntervalleSecondes,
    bool VisibiliteComplete)
{
    /// <summary>Pastille de la barre d'état : connexion non vue, rôles non séparés (111b), ou sonde qui ne voit pas les autres comptes (245b).</summary>
    public bool Alerte => ConnexionsNonVues > 0 || !SeparationRolesFaite || !VisibiliteComplete;
}

/// <summary>Consultation réservée au pharmacien titulaire (rôle système).</summary>
public sealed class ConsulterSecuriteBase(ISecuriteBaseDepot depot, IPermissionService droits, IJournal journal, EtatSondeBase sonde, IHorloge horloge)
{
    public async Task<EtatSecuriteBase> EtatAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter la sécurité de la base", ct);
        var roles = await depot.ControlerRolesAsync(ct);
        return new EtatSecuriteBase(await depot.NonVuesAsync(ct), roles.Conforme, roles.Journaux, sonde.Active(horloge.MaintenantUtc),
            sonde.DerniereLectureUtc, sonde.DerniereErreurUtc, sonde.EchecsConsecutifs, sonde.SessionsApi, sonde.SessionsHorsApi,
            (int)EtatSondeBase.Intervalle.TotalSeconds, await depot.VisibiliteCompleteAsync(ct));
    }

    public async Task<Page<ConnexionExterne>> ConnexionsAsync(long utilisateurId, FiltreConnexions filtre, DemandePage page, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter les connexions à la base", ct);
        return await depot.ConnexionsAsync(filtre, page, ct);
    }

    public async Task MarquerVueAsync(long utilisateurId, long id, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "marquer une connexion à la base comme vue", ct);
        if (!await depot.MarquerVueAsync(id, utilisateurId, ct)) throw new Domain.Commun.RegleMetierException("Connexion introuvable.");
        await journal.EcrireAsync(utilisateurId, "connexion_base_externe_vue", "connexion_base_externe", id, new Dictionary<string, object?>(), null, ct);
    }

    public async Task<Page<InterventionTechnique>> InterventionsAsync(long utilisateurId, DemandePage page, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter les interventions techniques", ct);
        return await depot.InterventionsAsync(page, ct);
    }

    public async Task<InterventionTechnique?> InterventionAsync(long utilisateurId, long id, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "consulter une intervention technique", ct);
        return await depot.InterventionAsync(id, ct);
    }
}

// ---- Export protégé (décision C du titulaire, 2026-12-13) -------------------------------------------------------------------------

/// <summary>Données exportables, une valeur par famille d'export : le jeton n'est valable que pour celle qui l'a demandé.</summary>
public static class ObjetsExport
{
    public const string Contenances = "contenances", PilotageFinancier = "pilotage_financier", Rapport = "rapport", Registre = "registre",
        SuiviClasse = "suivi_classe", JournalFiscal = "journal_fiscal", InventaireEtat = "inventaire_etat", Bordereau = "bordereau",
        RappelLot = "rappel_lot", ClotureCaisse = "cloture_caisse",
        // Script 253 : extrait du carnet des opérations remis à l'ANPDP
        Carnet = "carnet";

    public static readonly IReadOnlyList<string> Tous =
        [Contenances, PilotageFinancier, Rapport, Registre, SuiviClasse, JournalFiscal, InventaireEtat, Bordereau, RappelLot, ClotureCaisse, Carnet];

    public static bool Connu(string? objet) => objet is not null && Tous.Contains(objet);
}

public enum IssueJetonExport { Valable, Absent, Invalide }

/// <summary>
/// Jetons d'export à usage unique (en mémoire, seul le haché est gardé) : liés à l'employé, à sa session (identifiant du jeton de connexion) et
/// à la famille d'export, valables <see cref="Validite"/>. Plafond d'émission par employé et par heure.
/// </summary>
public sealed class JetonsExport(IHorloge horloge)
{
    public static readonly TimeSpan Validite = TimeSpan.FromMinutes(2);
    /// <summary>Jetons délivrés au plus à chaque employé en une heure (à confirmer par le titulaire).</summary>
    public const int ParHeureMax = 30;
    private const int TailleMax = 2_000;

    private sealed record Jeton(long UtilisateurId, string Session, string Objet, DateTime ExpireLe);

    private readonly ConcurrentDictionary<string, Jeton> _jetons = new();
    private readonly ConcurrentDictionary<long, List<DateTime>> _emissions = new();

    private static string Hache(string jeton) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(jeton)));

    public (string Jeton, DateTime ExpireLe) Emettre(long utilisateurId, string session, string objet)
    {
        var maintenant = horloge.MaintenantUtc;
        Purger(maintenant);
        var liste = _emissions.GetOrAdd(utilisateurId, _ => []);
        lock (liste)
        {
            liste.RemoveAll(d => maintenant - d > TimeSpan.FromHours(1));
            if (liste.Count >= ParHeureMax)
                throw new Domain.Commun.RegleMetierException($"Trop d’exports demandés en une heure ({ParHeureMax} au plus) : réessayez plus tard.");
            liste.Add(maintenant);
        }
        if (_jetons.Count >= TailleMax) throw new Domain.Commun.RegleMetierException("Trop d’exports en cours : réessayez dans quelques minutes.");
        var jeton = Convert.ToBase64String(System.Security.Cryptography.RandomNumberGenerator.GetBytes(32)).Replace('+', '-').Replace('/', '_').TrimEnd('=');
        var expire = maintenant + Validite;
        _jetons[Hache(jeton)] = new Jeton(utilisateurId, session, objet, expire);
        return (jeton, expire);
    }

    /// <summary>Consomme le jeton (usage unique, même refusé pour un autre employé : un jeton qui circule est perdu).</summary>
    public IssueJetonExport Consommer(string? jeton, long utilisateurId, string session, string objet)
    {
        if (string.IsNullOrWhiteSpace(jeton)) return IssueJetonExport.Absent;
        if (!_jetons.TryRemove(Hache(jeton.Trim()), out var j)) return IssueJetonExport.Invalide;
        return j.ExpireLe > horloge.MaintenantUtc && j.UtilisateurId == utilisateurId && j.Session == session && j.Objet == objet
            ? IssueJetonExport.Valable : IssueJetonExport.Invalide;
    }

    public int Nombre => _jetons.Count;

    private void Purger(DateTime maintenant)
    {
        foreach (var (cle, j) in _jetons)
            if (j.ExpireLe <= maintenant) _jetons.TryRemove(cle, out _);
    }
}

/// <summary>
/// Borne de période des exports (valeurs à confirmer par le titulaire). Ne s'applique pas aux exports d'obligation légale
/// (journal fiscal, registre pour l'inspection : voir le détail dans docs/securite-et-droits.md).
/// </summary>
public static class LimitesExport
{
    /// <summary>Rapports d'activité et tableau financier : un an au plus par fichier.</summary>
    public const int JoursMaxRapport = 366;
    /// <summary>Suivi mensuel d'une classe thérapeutique (agrégé par molécule et par mois) : cinq ans au plus.</summary>
    public const int JoursMaxSuiviClasse = 1827;

    public static void ExigerPeriode(DateOnly du, DateOnly au, int joursMax, string quoi)
    {
        if (au < du) throw new Domain.Commun.RegleMetierException("La date de fin précède la date de début.");
        if (au.DayNumber - du.DayNumber >= joursMax)
            throw new Domain.Commun.RegleMetierException($"Export {quoi} : {joursMax} jours au plus par fichier. Réduisez la période (un fichier par période).");
    }
}

/// <summary>
/// Redemande le mot de passe de l'employé connecté (même session ouverte) et délivre un jeton d'export à usage unique. Mot de passe faux :
/// compté comme à la connexion (blocage après 5 refus, voir <see cref="VerificationMotDePasseActuel"/>) et inscrit au journal.
/// </summary>
public sealed class DemanderJetonExport(VerificationMotDePasseActuel verification, JetonsExport jetons, IJournal journal)
{
    public const string Champ = "mot_de_passe_export";

    public async Task<(string Jeton, DateTime ExpireLe)> ExecuterAsync(long utilisateurId, string session, string? motDePasse, string? objet, CancellationToken ct = default)
    {
        if (!ObjetsExport.Connu(objet)) throw new Domain.Commun.RegleMetierException("Export inconnu.", "objet");
        await verification.VerifierAsync(utilisateurId, motDePasse, "export de données : " + objet, Champ, ct);
        var (jeton, expire) = jetons.Emettre(utilisateurId, session, objet!);
        await journal.EcrireAsync(utilisateurId, "export_jeton_delivre", null, null, new Dictionary<string, object?> { ["objet"] = objet }, null, ct);
        return (jeton, expire);
    }
}
