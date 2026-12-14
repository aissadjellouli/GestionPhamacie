using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Notifications;
using Pharma.Domain.Commun;

namespace Pharma.Application.Sauvegardes;

/// <summary>
/// RetentionGedJours : jours de conservation de la copie des sauvegardes dans la GED (null : réglage du serveur, 7 jours).
/// NettoyageGedAnnees : documents de la GED supprimés au-delà de ce nombre d'années (null : jamais, la GED est gardée).
/// AlerteSansDisqueJours : titulaire prévenu si aucune sauvegarde réussie sur le disque externe depuis ce nombre de jours (script 148).
/// SuiviDisqueDepuisUtc : point de départ de ce délai tant qu'aucune sauvegarde n'a réussi. DerniereAlerteSansDisqueUtc : dernière alerte envoyée.
/// </summary>
public sealed record ReglagesSauvegarde(bool Actif, string? Dossier, TimeOnly Heure, int Conservation, DateOnly? DerniereExecution,
    int? RetentionGedJours = null, int? NettoyageGedAnnees = null, int AlerteSansDisqueJours = ReglagesSauvegarde.AlerteSansDisqueParDefaut,
    DateTime? SuiviDisqueDepuisUtc = null, DateTime? DerniereAlerteSansDisqueUtc = null)
{
    public const int AlerteSansDisqueParDefaut = 7;
}

/// <summary>Statut : reussie, echouee ou disque_absent. Déclenchement : automatique ou manuel.</summary>
public sealed record EntreeSauvegarde(
    long Id, DateTime Debut, DateTime? Fin, string Statut, string Declenchement, string? Fichier, long? TailleOctets, string? Message, string? Utilisateur);

public sealed record NouvelleEntreeSauvegarde(
    DateTime Debut, DateTime Fin, string Statut, string Declenchement, string? Fichier, long? TailleOctets, string? Message, long? UtilisateurId);

public interface ISauvegardesDepot
{
    Task<ReglagesSauvegarde> ReglagesAsync(CancellationToken ct = default);
    Task EnregistrerReglagesAsync(bool actif, string? dossier, TimeOnly heure, int conservation, int? retentionGedJours, int? nettoyageGedAnnees,
        int alerteSansDisqueJours, CancellationToken ct = default);
    Task NoterExecutionAsync(DateOnly jour, CancellationToken ct = default);
    /// <summary>Fin de la dernière sauvegarde réussie sur le disque externe (statut « reussie »), ou null.</summary>
    Task<DateTime?> DerniereReussieAsync(CancellationToken ct = default);
    /// <summary>Note l'envoi de l'alerte « aucune sauvegarde sur disque externe » (une par période).</summary>
    Task NoterAlerteSansDisqueAsync(DateTime utc, CancellationToken ct = default);
    Task<long> JournaliserAsync(NouvelleEntreeSauvegarde entree, CancellationToken ct = default);
    Task<IReadOnlyList<EntreeSauvegarde>> JournalAsync(int limite, CancellationToken ct = default);
    /// <summary>Journal des sauvegardes par page, les plus récentes d'abord ; filtre sur le résultat et la période (date de début).</summary>
    Task<Pharma.Application.Commun.Page<EntreeSauvegarde>> JournalPageAsync(FiltreJournalSauvegarde filtre, Pharma.Application.Commun.DemandePage page,
        CancellationToken ct = default);
}

/// <summary>Filtre du journal des sauvegardes : résultat (reussie, echouee, disque_absent), période sur la date de début.</summary>
public sealed record FiltreJournalSauvegarde(string? Statut = null, DateOnly? Du = null, DateOnly? Au = null)
{
    public static readonly string[] Statuts = ["reussie", "echouee", "disque_absent"];
    public static FiltreJournalSauvegarde Lire(string? statut, DateOnly? du, DateOnly? au) => new(Statuts.Contains(statut) ? statut : null, du, au);
}

/// <summary>Disque de destination et export de la base (pg_dump).</summary>
public interface IStockageSauvegarde
{
    /// <summary>Faux si le lecteur du dossier (disque externe) n'est pas branché ou pas accessible.</summary>
    bool DisqueDisponible(string dossier);
    /// <summary>Exporte la base dans le fichier ; renvoie sa taille en octets.</summary>
    Task<long> ExporterBaseAsync(string fichier, CancellationToken ct = default);
    /// <summary>Fichiers de sauvegarde du dossier, du plus récent au plus ancien.</summary>
    IReadOnlyList<string> Sauvegardes(string dossier);
    void Supprimer(string fichier);
    /// <summary>Copie un fichier de sauvegarde (le dossier de destination est créé).</summary>
    void Copier(string source, string destination);
    /// <summary>Supprime les sauvegardes du dossier plus anciennes que la date ; renvoie leur nombre.</summary>
    int SupprimerAvant(string dossier, DateTime limite);
    /// <summary>
    /// Copie les documents du dossier (sous-dossiers compris, sauf « exclure ») vers la destination : seulement les fichiers
    /// nouveaux ou modifiés ; rien n'est supprimé à la destination. Renvoie le nombre de fichiers copiés.
    /// </summary>
    int CopierDocuments(string source, string destination, string exclure);
    /// <summary>Supprime les documents du dossier (sauf « exclure ») modifiés avant la date ; renvoie leur nombre.</summary>
    int SupprimerDocumentsAvant(string dossier, DateTime limite, string exclure);
    /// <summary>
    /// Restauration de la GED : recopie les documents de la source (disque externe) qui manquent à la destination ou y sont plus anciens ;
    /// rien n'est supprimé, un document plus récent à la destination est gardé. Renvoie le nombre de documents recopiés.
    /// </summary>
    int RestaurerDocuments(string source, string destination);
    /// <summary>
    /// Chiffrement des sauvegardes (script 251) : pg_dump dans un fichier temporaire du SERVEUR (jamais sur le disque externe), chiffré
    /// pour la clé publique vers « fichier », puis le temporaire est supprimé. Renvoie la taille du fichier chiffré.
    /// </summary>
    Task<long> ExporterBaseChiffreeAsync(string fichier, byte[] clePublique, CancellationToken ct = default) => throw new NotSupportedException();
    /// <summary>Comme CopierDocuments, chaque document étant chiffré (« nom.pochif ») ; nouveaux et modifiés seulement.</summary>
    int CopierDocumentsChiffres(string source, string destination, string exclure, byte[] clePublique) => throw new NotSupportedException();
    /// <summary>Restauration de la GED avec la clé de restauration ouverte : les documents chiffrés sont déchiffrés et contrôlés.
    /// Sans clé : copie chiffrée présente → RegleMetierException.</summary>
    int RestaurerDocuments(string source, string destination, System.Security.Cryptography.RSA? cle) =>
        cle is null ? RestaurerDocuments(source, destination) : throw new NotSupportedException();
}

public sealed record ResultatSauvegarde(string Statut, string? Fichier, long? TailleOctets, string Message);

/// <summary>
/// Sauvegarde quotidienne de la base et de la GED sur le disque externe : la base (pg_dump), puis suppression des plus anciennes
/// au-delà de la conservation ; les documents de la GED (ordonnances, factures…) copiés dans le sous-dossier GED du disque
/// (nouveaux et modifiés seulement). Une copie de la base est gardée dans la GED du serveur (GED\Sauvegardes) le nombre de jours
/// réglé ; disque externe absent, elle est faite quand même. Nettoyage de la GED : seulement si le titulaire a réglé une durée
/// en années. Disque absent ou échec : inscrit au journal et signalé au titulaire (SMS et e-mail).
/// </summary>
public sealed class LancerSauvegarde(ISauvegardesDepot depot, IStockageSauvegarde stockage, IAlertesTitulaire alertes, IHorloge horloge,
    Ged.ReglagesGed? ged = null, ITraceErreurs? trace = null, CopierSauvegardeSecours? secours = null, ICleSauvegardeDepot? cles = null)
{
    public const string MentionNonChiffree =
        " Sauvegarde NON chiffrée : la clé de restauration n’est pas encore créée (Administration › Sauvegardes › Chiffrement et essais).";

    /// <summary>Base exportée chiffrée si une clé de restauration est en service, sinon en clair (jamais d'arrêt des sauvegardes).</summary>
    private Task<long> ExporterAsync(string fichier, CleSauvegardeActive? cle, CancellationToken ct) =>
        cle is null ? stockage.ExporterBaseAsync(fichier, ct) : stockage.ExporterBaseChiffreeAsync(fichier, cle.ClePublique, ct);

    public async Task<ResultatSauvegarde> ExecuterAsync(bool automatique, long? utilisateurId, DateTime maintenantLocal, CancellationToken ct = default)
    {
        var r = await depot.ReglagesAsync(ct);
        if (string.IsNullOrWhiteSpace(r.Dossier))
            throw new RegleMetierException("Choisissez d’abord le dossier de sauvegarde (disque externe).", "dossier");
        var declenchement = automatique ? "automatique" : "manuel";
        var debut = horloge.MaintenantUtc;

        // Clé de restauration en service (script 251) : sauvegardes chiffrées ; sinon en clair avec mention (alerte à part, chaque semaine)
        var cle = cles is null ? null : await cles.ActiveAsync(ct);
        var nom = $"pharmacie_{maintenantLocal:yyyyMMdd_HHmmss}.dump" + (cle is null ? "" : ChiffrementSauvegarde.Extension);
        var mention = cle is null ? (cles is null ? "" : MentionNonChiffree) : $" Sauvegarde chiffrée (clé {CleRestauration.EmpreinteCourte(cle.Empreinte)}).";
        if (!stockage.DisqueDisponible(r.Dossier))
        {
            var message = $"Le disque de sauvegarde ({Path.GetPathRoot(r.Dossier)}) est absent ou inaccessible.";
            // Copie de secours dans la GED du serveur, en attendant le disque externe
            if (ged is not null)
                try
                {
                    var secours = Path.Combine(ged.Dossier(Ged.TypesGed.Sauvegardes), nom);
                    await ExporterAsync(secours, cle, ct);
                    PurgerGed(r, maintenantLocal);
                    message += $" Copie de secours gardée dans la GED : {secours}.";
                }
                catch (Exception ex) when (ex is not OperationCanceledException) { message += $" Copie dans la GED impossible : {ex.Message}"; }
            message += mention;
            await Terminer(new ResultatSauvegarde("disque_absent", null, null, message), debut, declenchement, utilisateurId, ct);
            await Signaler(true, message, ct);
            return new ResultatSauvegarde("disque_absent", null, null, message);
        }

        var fichier = Path.Combine(r.Dossier, nom);
        ResultatSauvegarde resultat;
        try
        {
            var taille = await ExporterAsync(fichier, cle, ct);
            var supprimes = 0;
            // Jamais le fichier qui vient d'être écrit (revue : horloge du PC en arrière, son nom le classait parmi les plus anciens)
            foreach (var ancien in stockage.Sauvegardes(r.Dossier).Where(f => !string.Equals(Path.GetFullPath(f), Path.GetFullPath(fichier),
                         StringComparison.OrdinalIgnoreCase)).Skip(Math.Max(r.Conservation - 1, 0)))
            {
                stockage.Supprimer(ancien);
                supprimes++;
            }
            var copie = "";
            if (ged is not null)
            {
                try
                {
                    stockage.Copier(fichier, Path.Combine(ged.Dossier(Ged.TypesGed.Sauvegardes), nom));
                    copie = $" Copie dans la GED, gardée {RetentionGed(r)} jour(s).";
                    PurgerGed(r, maintenantLocal);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { copie = $" Copie dans la GED impossible : {ex.Message}"; }
                // Documents de la GED sur le disque externe, avec la base
                try
                {
                    var documents = cle is null
                        ? stockage.CopierDocuments(ged.Racine, Path.Combine(r.Dossier, "GED"), Ged.TypesGed.Sauvegardes)
                        : stockage.CopierDocumentsChiffres(ged.Racine, Path.Combine(r.Dossier, "GED"), Ged.TypesGed.Sauvegardes, cle.ClePublique);
                    copie += $" GED : {documents} document(s) nouveau(x) ou modifié(s) copié(s){(cle is null ? "" : " chiffré(s)")} sur le disque.";
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { copie += $" Copie des documents de la GED impossible : {ex.Message}"; }
                copie += Nettoyer(r, maintenantLocal);
            }
            // Seconde copie (PC de secours, clé USB…) : vérifiée ; son échec est signalé sans rendre la sauvegarde échouée
            if (secours is not null)
                try { copie += await secours.ExecuterAsync(fichier, r.Conservation, ct) ?? ""; }
                catch (Exception ex) when (ex is not OperationCanceledException) { copie += $" Copie de secours impossible : {ex.Message}"; }
            resultat = new ResultatSauvegarde("reussie", fichier, taille,
                $"Sauvegarde de {taille / 1024.0 / 1024.0:0.0} Mo" + (supprimes > 0 ? $", {supprimes} ancienne(s) supprimée(s)." : ".") + copie + mention);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            resultat = new ResultatSauvegarde("echouee", null, null, ex.Message);
        }

        await Terminer(resultat, debut, declenchement, utilisateurId, ct);
        if (resultat.Statut == "echouee") await Signaler(false, resultat.Message, ct);
        return resultat;
    }

    /// <summary>Jours de conservation de la copie dans la GED : réglage du titulaire, sinon celui du serveur.</summary>
    private int RetentionGed(ReglagesSauvegarde r) => r.RetentionGedJours ?? ged?.RetentionSauvegardesJours ?? 7;

    /// <summary>Documents de la GED plus anciens que la durée réglée (en années) : supprimés ; sans réglage, rien n'est supprimé.</summary>
    private string Nettoyer(ReglagesSauvegarde r, DateTime maintenantLocal)
    {
        if (r.NettoyageGedAnnees is not { } annees) return "";
        try
        {
            var n = stockage.SupprimerDocumentsAvant(ged!.Racine, maintenantLocal.AddYears(-annees), Ged.TypesGed.Sauvegardes);
            return n > 0 ? $" Nettoyage de la GED : {n} document(s) de plus de {annees} an(s) supprimé(s)." : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return $" Nettoyage de la GED impossible : {ex.Message}"; }
    }

    private void PurgerGed(ReglagesSauvegarde r, DateTime maintenantLocal) =>
        stockage.SupprimerAvant(ged!.Dossier(Ged.TypesGed.Sauvegardes), maintenantLocal.AddDays(-RetentionGed(r)));

    private Task Terminer(ResultatSauvegarde r, DateTime debut, string declenchement, long? utilisateurId, CancellationToken ct) =>
        depot.JournaliserAsync(new NouvelleEntreeSauvegarde(debut, horloge.MaintenantUtc, r.Statut, declenchement, r.Fichier, r.TailleOctets, r.Message, utilisateurId), ct);

    // La sauvegarde est faite ou journalisée : un échec de mise en file ne doit pas la masquer (journal du serveur, bandeau du titulaire)
    private Task Signaler(bool disqueAbsent, string detail, CancellationToken ct) =>
        Notifications.AlerteNonEnvoyeeSignalee.SansBlocageAsync(() => alertes.SauvegardeEnEchecAsync(disqueAbsent, detail, ct), "sauvegarde en échec", trace);
}

/// <summary>Sauvegarde automatique quotidienne, une fois l'heure réglée passée.</summary>
public sealed class SauvegardeAutomatique(ISauvegardesDepot depot, LancerSauvegarde lancer)
{
    public async Task<ResultatSauvegarde?> ExecuterAsync(DateTime maintenantLocal, CancellationToken ct = default)
    {
        var r = await depot.ReglagesAsync(ct);
        var jour = DateOnly.FromDateTime(maintenantLocal);
        if (!r.Actif || string.IsNullOrWhiteSpace(r.Dossier) || TimeOnly.FromDateTime(maintenantLocal) < r.Heure || r.DerniereExecution >= jour)
            return null;
        await depot.NoterExecutionAsync(jour, ct);   // avant l'export : pas de boucle si l'export plante l'API
        return await lancer.ExecuterAsync(true, null, maintenantLocal, ct);
    }
}

/// <summary>
/// Vérifiée chaque minute par l'API (décision du titulaire du 2026-11-18, docs/ged-protection-a-decider.md) : si la dernière sauvegarde
/// réussie sur le disque externe (ou, avant la première, le début du suivi) a plus de AlerteSansDisqueJours jours, le titulaire est
/// prévenu, même si la sauvegarde automatique est désactivée ; au plus une alerte par période de AlerteSansDisqueJours jours.
/// </summary>
public sealed class SurveillerSauvegardeDisque(ISauvegardesDepot depot, IAlertesTitulaire alertes, IHorloge horloge, ITraceErreurs? trace = null)
{
    /// <summary>Vrai si une alerte a été envoyée.</summary>
    public async Task<bool> ExecuterAsync(CancellationToken ct = default)
    {
        var r = await depot.ReglagesAsync(ct);
        var derniere = await depot.DerniereReussieAsync(ct);
        if ((derniere ?? r.SuiviDisqueDepuisUtc) is not { } reference) return false;
        var maintenant = horloge.MaintenantUtc;
        var periode = TimeSpan.FromDays(r.AlerteSansDisqueJours);
        if (!EnRetard(reference, r.AlerteSansDisqueJours, maintenant)) return false;
        // Une alerte par période ; une alerte antérieure à la référence (avant la dernière réussite) ne compte pas
        if (r.DerniereAlerteSansDisqueUtc is { } a && a >= reference && maintenant - a < periode) return false;
        await depot.NoterAlerteSansDisqueAsync(maintenant, ct);
        var detail = derniere is { } d
            ? $"La dernière sauvegarde réussie sur le disque externe date du {d.ToLocalTime():dd/MM/yyyy à HH:mm} (plus de {r.AlerteSansDisqueJours} jour(s))."
            : $"Aucune sauvegarde réussie sur le disque externe depuis le {reference.ToLocalTime():dd/MM/yyyy} (plus de {r.AlerteSansDisqueJours} jour(s)).";
        detail += r.Actif ? $" Branchez le disque de sauvegarde ({r.Dossier}) et vérifiez le journal des sauvegardes."
            : " La sauvegarde automatique est désactivée : activez-la dans Administration › Sauvegardes.";
        detail += " Sans 2e serveur, deux disques en rotation, dont un toujours hors de l’officine.";
        await AlerteNonEnvoyeeSignalee.SansBlocageAsync(() => alertes.SansSauvegardeDisqueAsync(r.AlerteSansDisqueJours, detail, ct),
            "aucune sauvegarde sur disque externe", trace);
        return true;
    }

    /// <summary>Vrai si la référence (dernière réussite ou début du suivi) a au moins « jours » jours.</summary>
    public static bool EnRetard(DateTime reference, int jours, DateTime maintenantUtc) => maintenantUtc - reference >= TimeSpan.FromDays(jours);
}

public sealed class ObtenirSauvegardes(ISauvegardesDepot depot)
{
    /// <summary>Dernière sauvegarde réussie sur le disque externe, pour l'écran.</summary>
    public Task<DateTime?> DerniereReussieAsync(CancellationToken ct = default) => depot.DerniereReussieAsync(ct);

    /// <summary>Réglages ; le journal se lit à part, par page (<see cref="JournalAsync"/>).</summary>
    public Task<ReglagesSauvegarde> ExecuterAsync(CancellationToken ct = default) => depot.ReglagesAsync(ct);

    /// <summary>Journal complet, par page et filtré (règle des listes).</summary>
    public Task<Pharma.Application.Commun.Page<EntreeSauvegarde>> JournalAsync(FiltreJournalSauvegarde filtre, Pharma.Application.Commun.DemandePage page,
        CancellationToken ct = default) => depot.JournalPageAsync(filtre, page, ct);
}

/// <summary>Où les sauvegardes peuvent être déposées : un disque de ce poste (fixe ou amovible), jamais le réseau.</summary>
public static class DossierSauvegarde
{
    public const string RefusReseau = "Le dossier des sauvegardes doit être sur un disque de ce poste (disque interne ou disque externe branché) : "
        + "un dossier réseau (partage \\\\serveur\\partage) ou un lecteur réseau n’est pas accepté.";

    /// <summary>Chemin réseau (partage UNC, y compris \\?\UNC\) ou lecteur réseau (Windows) ?</summary>
    public static bool EstReseau(string chemin)
    {
        var c = chemin.Trim();
        if (c.StartsWith(@"\\", StringComparison.Ordinal) || c.StartsWith("//", StringComparison.Ordinal)) return true;
        if (!OperatingSystem.IsWindows()) return false;
        try
        {
            var racine = Path.GetPathRoot(c);
            return !string.IsNullOrEmpty(racine) && new DriveInfo(racine).DriveType == DriveType.Network;
        }
        catch (Exception e) when (e is ArgumentException or IOException or UnauthorizedAccessException) { return false; }
    }
}

public sealed class ModifierReglagesSauvegarde(ISauvegardesDepot depot, IJournal journal, IPermissionService droits,
    SuperAdmin.ICompteSuperAdmin? superAdmin = null)
{
    public async Task ExecuterAsync(bool actif, string? dossier, TimeOnly heure, int conservation, long utilisateurId, CancellationToken ct = default,
        int? retentionGedJours = null, int? nettoyageGedAnnees = null, int alerteSansDisqueJours = ReglagesSauvegarde.AlerteSansDisqueParDefaut)
    {
        var d = string.IsNullOrWhiteSpace(dossier) ? null : dossier.Trim();
        if (d is not null && !Path.IsPathFullyQualified(d))
            throw new RegleMetierException("Indiquez un chemin complet, par exemple E:\\SauvegardesPharmacie.", "dossier");
        if (d is not null && DossierSauvegarde.EstReseau(d)) throw new RegleMetierException(DossierSauvegarde.RefusReseau, "dossier");
        if (actif && d is null) throw new RegleMetierException("Choisissez le dossier avant d’activer les sauvegardes.", "dossier");
        if (conservation is < 1 or > 365) throw new RegleMetierException("Nombre de sauvegardes conservées entre 1 et 365.", "conservation");
        if (retentionGedJours is < 1 or > 365) throw new RegleMetierException("Copie dans la GED : entre 1 et 365 jours (vide : réglage du serveur).", "retention_ged");
        if (nettoyageGedAnnees is < 1 or > 100) throw new RegleMetierException("Nettoyage de la GED : entre 1 et 100 ans (vide : jamais).", "nettoyage_ged");
        if (alerteSansDisqueJours is < 1 or > 90)
            throw new RegleMetierException("Alerte sans sauvegarde sur le disque externe : entre 1 et 90 jours.", "alerte_sans_disque");
        // Changer le dossier des sauvegardes est réservé au titulaire (les autres réglages restent au droit admin.sauvegardes)
        var ancien = (await depot.ReglagesAsync(ct)).Dossier;
        var dossierChange = !string.Equals(ancien, d, StringComparison.OrdinalIgnoreCase);
        if (dossierChange) await droits.ExigerTitulaireAsync(utilisateurId, "changer le dossier des sauvegardes", ct);
        await depot.EnregistrerReglagesAsync(actif, d, heure, conservation, retentionGedJours, nettoyageGedAnnees, alerteSansDisqueJours, ct);
        if (dossierChange)
            await journal.EcrireAsync(utilisateurId, "dossier_sauvegarde_change", "parametre_sauvegarde", 1,
                new Dictionary<string, object?> { ["ancien"] = ancien, ["nouveau"] = d }, Domain.Securite.Permissions.AdminSauvegardes, ct);
        // Copie avec le compte du super admin : la restauration retrouve le disque externe même si la base est détruite
        try
        {
            if (d is not null && superAdmin?.Lire() is { } compte && compte.DossierSauvegardes != d)
                superAdmin.Enregistrer(compte with { DossierSauvegardes = d });
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidOperationException or PlatformNotSupportedException) { }
        await journal.EcrireAsync(utilisateurId, "reglages_sauvegarde", "parametre_sauvegarde", 1,
            new Dictionary<string, object?> { ["actif"] = actif, ["dossier"] = d, ["heure"] = heure.ToString("HH:mm"), ["conservation"] = conservation,
                ["retention_ged_jours"] = retentionGedJours, ["nettoyage_ged_annees"] = nettoyageGedAnnees, ["alerte_sans_disque_jours"] = alerteSansDisqueJours },
            Domain.Securite.Permissions.AdminSauvegardes, ct);
    }
}
