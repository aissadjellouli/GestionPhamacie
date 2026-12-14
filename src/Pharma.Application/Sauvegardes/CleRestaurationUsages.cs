using Pharma.Application.Commun;
using Pharma.Application.Notifications;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;

namespace Pharma.Application.Sauvegardes;

// ---- Clé de restauration des sauvegardes : création, copies, essais trimestriels (script 251) ------------------------------------

/// <summary>Clé publique en service (la clé privée n'est jamais sur le serveur).</summary>
public sealed record CleSauvegardeActive(long Id, string Empreinte, byte[] ClePublique, DateTime CreeeLe, string? CreeePar,
    DateTime? CopieCentraleLe, DateTime? CopiesConfirmeesLe);

/// <summary>Essai de restauration noté (emplacement : disque ou secours ; secret : mot_de_passe, code_secours ou null si en clair).</summary>
public sealed record EssaiRestauration(long Id, DateTime FaitLe, string? FaitPar, string Emplacement, string Fichier, bool Chiffree,
    string? SecretUtilise, bool Reussi, string Message);

public sealed record NouvelEssaiRestauration(long FaitPar, string Emplacement, string Fichier, bool Chiffree, string? EmpreinteCle,
    string? SecretUtilise, bool Reussi, string Message);

public interface ICleSauvegardeDepot
{
    Task<CleSauvegardeActive?> ActiveAsync(CancellationToken ct = default);
    /// <summary>
    /// Enregistre la nouvelle clé publique ; l'ancienne clé en service est retirée et l'action est journalisée dans la MÊME transaction
    /// (jamais de clé en service sans trace, ni de trace sans clé).
    /// </summary>
    Task<long> EnregistrerAsync(byte[] clePublique, string empreinte, long titulaireId, JournalDansTransaction journal, CancellationToken ct = default);
    Task NoterCopieCentraleAsync(long id, DateTime utc, CancellationToken ct = default);
    Task NoterCopiesConfirmeesAsync(long id, DateTime utc, CancellationToken ct = default);
    Task<long> NoterEssaiAsync(NouvelEssaiRestauration essai, CancellationToken ct = default);
    /// <summary>Dernier essai (tous résultats) et date du dernier essai réussi.</summary>
    Task<(EssaiRestauration? Dernier, DateTime? DernierReussi)> EssaisAsync(CancellationToken ct = default);
    /// <summary>Fin de la première sauvegarde réussie (point de départ du rappel trimestriel tant qu'aucun essai n'a réussi).</summary>
    Task<DateTime?> PremiereSauvegardeReussieAsync(CancellationToken ct = default);
    Task<(DateTime? NonChiffree, DateTime? Essai)> DernieresAlertesAsync(CancellationToken ct = default);
    Task NoterAlerteNonChiffreeAsync(DateTime utc, CancellationToken ct = default);
    Task NoterAlerteEssaiAsync(DateTime utc, CancellationToken ct = default);
}

/// <summary>Copie du fichier de clé gardée au serveur central (chiffrée par le mot de passe et le code de secours, illisible là-bas).</summary>
public sealed record CopieCleCentrale(string Empreinte, byte[] FichierCle, DateTime DeposeeLeUtc);

/// <summary>Dépôt et lecture de la copie au serveur central (officine du certificat, jamais choisie).</summary>
public interface ICopieCleCentral
{
    /// <summary>Raison pour laquelle la copie ne peut pas être faite (synchronisation non activée…), ou null si elle peut l'être.</summary>
    Task<string?> IndisponibleAsync(CancellationToken ct = default);
    Task DeposerAsync(string empreinte, byte[] fichierCle, CancellationToken ct = default);
    Task<IReadOnlyList<CopieCleCentrale>> LireAsync(CancellationToken ct = default);
}

/// <summary>Règles communes de la clé de restauration et du rappel des essais.</summary>
public static class ReglesCleRestauration
{
    public const int RappelEssaiJours = 90;
    public const int RepetitionAlerteJours = 7;

    public const string AvertissementPerte =
        "Mot de passe ET code de secours oubliés tous les deux = sauvegardes chiffrées DÉFINITIVEMENT illisibles : ni l’éditeur, ni le serveur central, "
        + "ni personne ne pourra les ouvrir. Gardez la clé USB au coffre, la feuille imprimée (code de secours) ailleurs, et le mot de passe en mémoire.";

    public const string RefusCompris =
        "Cochez « J’ai compris » : sans le mot de passe ni le code de secours, les sauvegardes chiffrées sont définitivement illisibles.";

    public const string RefusRemplacer =
        "Une clé de restauration est déjà en service : cochez « Remplacer la clé en service » pour en créer une nouvelle "
        + "(les sauvegardes déjà faites restent lisibles avec l’ancien fichier de clé, à garder).";

    public static bool EssaiEnRetard(DateTime? reference, DateTime maintenantUtc) =>
        reference is { } r && maintenantUtc - r >= TimeSpan.FromDays(RappelEssaiJours);
}

/// <summary>État de l'écran « Chiffrement et essais ».</summary>
public sealed record EtatChiffrementSauvegardes(CleSauvegardeActive? Cle, EssaiRestauration? DernierEssai, DateTime? DernierEssaiReussi,
    bool EssaiEnRetard, string? CopieCentraleIndisponible);

public sealed class ObtenirChiffrementSauvegardes(ICleSauvegardeDepot cles, IHorloge horloge, ICopieCleCentral? central = null)
{
    public async Task<EtatChiffrementSauvegardes> ExecuterAsync(CancellationToken ct = default)
    {
        var cle = await cles.ActiveAsync(ct);
        var (dernier, reussi) = await cles.EssaisAsync(ct);
        var reference = reussi ?? await cles.PremiereSauvegardeReussieAsync(ct);
        string? indisponible;
        try { indisponible = central is null ? "Serveur central non configuré." : await central.IndisponibleAsync(ct); }
        catch (Exception e) when (e is not OperationCanceledException) { indisponible = "Serveur central : état inconnu."; }
        return new EtatChiffrementSauvegardes(cle, dernier, reussi, ReglesCleRestauration.EssaiEnRetard(reference, horloge.MaintenantUtc), indisponible);
    }
}

public sealed record ResultatCreationCle(string NomFichier, byte[] FichierCle, string CodeSecours, string Empreinte, bool CopieCentrale, string MessageCentral);

/// <summary>
/// Création de la clé de restauration (titulaire seul, mot de passe de connexion ressaisi, avertissement de perte accepté) : paire RSA-3072
/// tirée ici, clé PUBLIQUE gardée en base, fichier de clé (clé privée chiffrée par le mot de passe et par le code de secours) rendu une
/// seule fois au poste avec le code de secours, puis copie au serveur central si la synchronisation le permet. Le journal des actions
/// ne note que l'empreinte et le résultat de la copie : jamais la clé, le mot de passe ni le code.
/// </summary>
public sealed class CreerCleRestauration(ICleSauvegardeDepot cles, IPermissionService droits, VerificationMotDePasseActuel verification,
    IJournal journal, IHorloge horloge, ICopieCleCentral? central = null)
{
    public const string Action = "cle_sauvegarde_creee";
    public const string ChampMotDePasseTitulaire = "mot_de_passe_titulaire";

    public async Task<ResultatCreationCle> ExecuterAsync(string? motDePasse, string? confirmation, bool compris, bool remplacer,
        string? motDePasseTitulaire, long titulaireId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(titulaireId, "créer la clé de restauration des sauvegardes", ct);
        if (!compris) throw new RegleMetierException(ReglesCleRestauration.RefusCompris, "compris");
        SecondServeur.CoffreCle.ControlerMotDePasse(motDePasse, confirmation);
        var active = await cles.ActiveAsync(ct);
        if (active is not null && !remplacer) throw new RegleMetierException(ReglesCleRestauration.RefusRemplacer, "remplacer");
        await verification.VerifierAsync(titulaireId, motDePasseTitulaire, Action, ChampMotDePasseTitulaire, ct);

        var creee = await Task.Run(() => CleRestauration.Creer(motDePasse!, horloge.MaintenantUtc), ct);
        // Clé publique en service et journal dans la même transaction (essai réel du 2026-12-14 : un journal en échec APRÈS l'enregistrement
        // laissait une clé en service dont le titulaire n'avait jamais reçu le fichier ni le code de secours : sauvegardes illisibles)
        var id = await cles.EnregistrerAsync(creee.ClePublique, creee.Empreinte, titulaireId, new JournalDansTransaction(Action, "cle_sauvegarde", null,
            new Dictionary<string, object?> { ["empreinte"] = creee.Empreinte, ["ancienne_empreinte"] = active?.Empreinte, ["avertissement_perte_accepte"] = true },
            null), ct);
        // Après l'enregistrement, plus rien ne doit empêcher de rendre le fichier de clé et le code de secours au titulaire
        var (copie, messageCentral) = await DeposerAsync(id, creee.Empreinte, creee.FichierCle, titulaireId);
        var nom = $"cle-restauration-sauvegardes-{horloge.Aujourdhui:yyyyMMdd}-{creee.Empreinte[..8]}{CleRestauration.ExtensionFichier}";
        return new ResultatCreationCle(nom, creee.FichierCle, creee.CodeSecours, creee.Empreinte, copie, messageCentral);
    }

    private async Task<(bool, string)> DeposerAsync(long id, string empreinte, byte[] fichier, long titulaireId)
    {
        if (central is null) return (false, "Copie au serveur central non faite : serveur central non configuré.");
        var ct = CancellationToken.None;   // la clé est déjà en service : la demande annulée ne doit pas perdre le fichier de clé
        try
        {
            if (await central.IndisponibleAsync(ct) is { } raison) return (false, $"Copie au serveur central non faite : {raison}");
            await central.DeposerAsync(empreinte, fichier, ct);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return (false, "Copie au serveur central non faite (serveur injoignable) : refaites-la plus tard avec « Déposer la copie au serveur central ».");
        }
        try
        {
            await cles.NoterCopieCentraleAsync(id, horloge.MaintenantUtc, ct);
            await journal.EcrireAsync(titulaireId, "cle_sauvegarde_deposee_central", "cle_sauvegarde", id,
                new Dictionary<string, object?> { ["empreinte"] = empreinte }, null, ct);
        }
        catch (Exception e) when (e is not OutOfMemoryException)
        {
            return (true, "Copie chiffrée déposée au serveur central ; sa date n’a pas pu être notée ici (elle le sera au prochain dépôt).");
        }
        return (true, "Copie chiffrée gardée au serveur central (illisible sans votre mot de passe ou votre code de secours).");
    }
}

/// <summary>Le titulaire confirme avoir rangé la clé USB et imprimé la feuille du code de secours (date posée une fois, journal).</summary>
public sealed class ConfirmerCopiesCle(ICleSauvegardeDepot cles, IPermissionService droits, IJournal journal, IHorloge horloge)
{
    public async Task ExecuterAsync(long titulaireId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(titulaireId, "confirmer les copies de la clé de restauration", ct);
        var cle = await cles.ActiveAsync(ct) ?? throw new RegleMetierException("Aucune clé de restauration en service.");
        if (cle.CopiesConfirmeesLe is not null) return;
        await cles.NoterCopiesConfirmeesAsync(cle.Id, horloge.MaintenantUtc, ct);
        await journal.EcrireAsync(titulaireId, "copies_cle_sauvegarde_confirmees", "cle_sauvegarde", cle.Id,
            new Dictionary<string, object?> { ["empreinte"] = cle.Empreinte }, null, ct);
    }
}

/// <summary>
/// Copie au serveur central refaite plus tard (le serveur n'a pas le fichier de clé : le titulaire le redonne depuis sa clé USB).
/// Le fichier doit être celui de la clé en service (empreinte contrôlée) ; il n'est pas ouvert (aucun secret demandé).
/// </summary>
public sealed class DeposerCleAuCentral(ICleSauvegardeDepot cles, IPermissionService droits, IJournal journal, IHorloge horloge, ICopieCleCentral? central = null)
{
    public async Task<string> ExecuterAsync(byte[]? fichierCle, long titulaireId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(titulaireId, "déposer la copie de la clé de restauration au serveur central", ct);
        var cle = await cles.ActiveAsync(ct) ?? throw new RegleMetierException("Aucune clé de restauration en service : créez-la d’abord.");
        if (fichierCle is null || fichierCle.Length == 0) throw new RegleMetierException("Choisissez le fichier de clé (.porest) sur la clé USB.", "fichier_cle");
        var (empreinte, _) = CleRestauration.LirePublique(fichierCle);
        if (empreinte != cle.Empreinte)
            throw new RegleMetierException("Ce fichier n’est pas celui de la clé en service (empreinte différente).", "fichier_cle");
        if (central is null) throw new RegleMetierException("Serveur central non configuré.");
        if (await central.IndisponibleAsync(ct) is { } raison) throw new RegleMetierException(raison);
        try { await central.DeposerAsync(empreinte, fichierCle, ct); }
        catch (Exception e) when (e is ServeurCentralException or HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new RegleMetierException("Serveur central injoignable : la copie n’a pas été déposée. Réessayez plus tard.");
        }
        await cles.NoterCopieCentraleAsync(cle.Id, horloge.MaintenantUtc, ct);
        await journal.EcrireAsync(titulaireId, "cle_sauvegarde_deposee_central", "cle_sauvegarde", cle.Id,
            new Dictionary<string, object?> { ["empreinte"] = empreinte }, null, ct);
        return "Copie chiffrée déposée au serveur central.";
    }
}

/// <summary>Copies gardées au serveur central (récupération quand la clé USB est perdue) ; titulaire seul, journalisé.</summary>
public sealed class RecupererCleDuCentral(IPermissionService droits, IJournal journal, ICopieCleCentral? central = null)
{
    public async Task<IReadOnlyList<CopieCleCentrale>> ExecuterAsync(long titulaireId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(titulaireId, "récupérer la copie de la clé de restauration", ct);
        if (central is null) throw new RegleMetierException("Serveur central non configuré.");
        if (await central.IndisponibleAsync(ct) is { } raison) throw new RegleMetierException(raison);
        IReadOnlyList<CopieCleCentrale> copies;
        try { copies = await central.LireAsync(ct); }
        catch (Exception e) when (e is ServeurCentralException or HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new RegleMetierException("Serveur central injoignable : aucune copie lue. Réessayez plus tard.");
        }
        // Empreinte reçue du central non conforme (64 caractères hexadécimaux) : copie écartée, jamais d'erreur 500 (revue du 2026-12-14)
        copies = copies.Where(c => c.Empreinte is { Length: 64 } x && x.All(char.IsAsciiHexDigitLower)).ToList();
        await journal.EcrireAsync(titulaireId, "cle_sauvegarde_recuperee_central", null, null,
            new Dictionary<string, object?> { ["copies"] = copies.Count, ["empreintes"] = string.Join(",", copies.Select(c => c.Empreinte[..16])) }, null, ct);
        return copies;
    }
}

public sealed record ResultatEssaiRestauration(bool Reussi, string Fichier, bool Chiffree, string Message);

/// <summary>
/// Essai de restauration (rappel trimestriel ; titulaire seul) : la sauvegarde la plus récente du disque externe ou de la copie de secours ;
/// chiffrée : clé ouverte avec le mot de passe ou le code de secours, fichier ENTIÈREMENT déchiffré et contrôlé (AES-GCM) dans un fichier
/// temporaire du serveur avant toute restauration ; puis restauration dans une base JETABLE, comptée puis supprimée (la base en service
/// n'est jamais touchée). Chaque essai (réussi ou non) est noté : qui, quand, fichier, secret utilisé, résultat ; et au journal des actions.
/// </summary>
public sealed class EssayerRestauration(ICleSauvegardeDepot cles, ISauvegardesDepot sauvegardes, IStockageSauvegarde stockage,
    ICopieSecoursDepot secoursDepot, IFichiersCopieSecours secoursFichiers, ITestRestauration test, IPermissionService droits, IJournal journal)
{
    public const string Disque = "disque", Secours = "secours";

    public async Task<ResultatEssaiRestauration> ExecuterAsync(string? emplacement, byte[]? fichierCle, string? secret, long titulaireId,
        CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(titulaireId, "faire un essai de restauration", ct);
        var lieu = emplacement == Secours ? Secours : Disque;
        var fichier = await DerniereAsync(lieu, ct)
            ?? throw new RegleMetierException(lieu == Disque
                ? "Aucune sauvegarde sur le disque externe : branchez le disque et faites une sauvegarde."
                : "Aucune copie de secours : réglez le second emplacement et faites une sauvegarde.");
        var chiffree = ChiffrementSauvegarde.EstChiffre(fichier);
        string? empreinte = null, secretUtilise = null;
        ResultatEssaiRestauration resultat;
        var temporaire = Path.Combine(Path.GetTempPath(), $"tracodex-essai-{Guid.NewGuid():N}.dump");
        try
        {
            var aTester = fichier;
            if (chiffree)
            {
                if (fichierCle is null || fichierCle.Length == 0)
                    throw new RegleMetierException("Sauvegarde chiffrée : choisissez le fichier de clé (.porest) sur la clé USB.", "fichier_cle");
                using var cle = await Task.Run(() => CleRestauration.Ouvrir(fichierCle, secret), ct);
                (empreinte, secretUtilise) = (cle.Empreinte, cle.SecretUtilise);
                await Task.Run(() => ChiffrementSauvegarde.DechiffrerFichier(fichier, temporaire, cle.ClePrivee), ct);
                aTester = temporaire;
            }
            var resume = await test.TesterAsync(aTester, ct);
            resultat = new ResultatEssaiRestauration(true, fichier, chiffree,
                $"Essai réussi{(chiffree ? $" : sauvegarde déchiffrée avec le {(secretUtilise == CleRestauration.CodeSecours ? "code de secours" : "mot de passe")}, intégrité vérifiée" : " (sauvegarde NON chiffrée)")} ; "
                + $"restaurée dans une base temporaire, supprimée ensuite. {resume}");
        }
        catch (Exception e) when (e is RegleMetierException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            resultat = new ResultatEssaiRestauration(false, fichier, chiffree, $"Essai échoué : {e.Message}");
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            // Toute autre erreur (déchiffrement refusé, base temporaire…) : l'essai échoué est noté quand même (revue du 2026-12-14)
            resultat = new ResultatEssaiRestauration(false, fichier, chiffree, $"Essai échoué : erreur technique ({e.GetType().Name}).");
        }
        finally
        {
            try { File.Delete(temporaire); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        }
        await cles.NoterEssaiAsync(new NouvelEssaiRestauration(titulaireId, lieu, Path.GetFileName(fichier), chiffree, empreinte, secretUtilise,
            resultat.Reussi, resultat.Message.Length > 2000 ? resultat.Message[..2000] : resultat.Message), ct);
        await journal.EcrireAsync(titulaireId, "essai_restauration_sauvegarde", null, null, new Dictionary<string, object?>
        {
            ["emplacement"] = lieu, ["fichier"] = Path.GetFileName(fichier), ["chiffree"] = chiffree, ["secret"] = secretUtilise, ["reussi"] = resultat.Reussi
        }, null, ct);
        return resultat;
    }

    private async Task<string?> DerniereAsync(string lieu, CancellationToken ct)
    {
        if (lieu == Disque)
        {
            var dossier = (await sauvegardes.ReglagesAsync(ct)).Dossier;
            return dossier is not null && stockage.DisqueDisponible(dossier)
                ? stockage.Sauvegardes(dossier).FirstOrDefault(f => !Path.GetFileName(f).StartsWith("pharmacie_avant_restauration_", StringComparison.OrdinalIgnoreCase))
                : null;
        }
        var r = secoursDepot.Reglages();
        return !string.IsNullOrWhiteSpace(r.Dossier) && secoursFichiers.Accessible(r.Dossier) ? secoursFichiers.Copies(r.Dossier).FirstOrDefault() : null;
    }
}

/// <summary>
/// Vérifiée chaque minute par l'API : (1) sauvegarde automatique active SANS clé de restauration : le titulaire est prévenu que ses
/// sauvegardes sont NON chiffrées, une fois par semaine (jamais d'arrêt des sauvegardes) ; (2) aucun essai de restauration réussi depuis
/// 90 jours (ou depuis la première sauvegarde réussie) : rappel de l'essai trimestriel, une fois par semaine tant qu'il n'est pas fait.
/// </summary>
public sealed class SurveillerChiffrementSauvegardes(ISauvegardesDepot sauvegardes, ICleSauvegardeDepot cles, IAlertesTitulaire alertes, IHorloge horloge,
    ITraceErreurs? trace = null)
{
    public async Task<(bool NonChiffree, bool Essai)> ExecuterAsync(CancellationToken ct = default)
    {
        var maintenant = horloge.MaintenantUtc;
        var repetition = TimeSpan.FromDays(ReglesCleRestauration.RepetitionAlerteJours);
        var (alerteNonChiffree, alerteEssai) = await cles.DernieresAlertesAsync(ct);
        var r = await sauvegardes.ReglagesAsync(ct);
        bool nonChiffree = false, essai = false;

        if (r.Actif && await cles.ActiveAsync(ct) is null && (alerteNonChiffree is not { } a || maintenant - a >= repetition))
        {
            await cles.NoterAlerteNonChiffreeAsync(maintenant, ct);
            await AlerteNonEnvoyeeSignalee.SansBlocageAsync(() => alertes.SecuriteAsync(
                "Sauvegardes NON chiffrées : la clé de restauration n’a pas encore été créée. Les sauvegardes continuent sans chiffrement. "
                + "Créez-la dans Administration › Sauvegardes › Chiffrement et essais (titulaire).", false, ct), "sauvegardes non chiffrées", trace);
            nonChiffree = true;
        }

        var (_, reussi) = await cles.EssaisAsync(ct);
        var reference = reussi ?? await cles.PremiereSauvegardeReussieAsync(ct);
        if (ReglesCleRestauration.EssaiEnRetard(reference, maintenant)
            && (alerteEssai is not { } e || e < reference || maintenant - e >= repetition))
        {
            await cles.NoterAlerteEssaiAsync(maintenant, ct);
            var depuis = reussi is { } d ? $"le dernier essai réussi date du {d.ToLocalTime():dd/MM/yyyy}" : "aucun essai réussi n’a encore été fait";
            await AlerteNonEnvoyeeSignalee.SansBlocageAsync(() => alertes.SecuriteAsync(
                $"Essai de restauration trimestriel à faire : {depuis}. Administration › Sauvegardes › Chiffrement et essais, « Faire un essai de restauration » "
                + "(clé USB et mot de passe ou code de secours).", false, ct), "essai de restauration en retard", trace);
            essai = true;
        }
        return (nonChiffree, essai);
    }
}

/// <summary>Copie au serveur central par le client de synchronisation (certificat de l'officine, comme l'accès à distance).</summary>
public sealed class CopieCleCentralSync(IEnvoiSyncDepot depot, ICertificatSync certificat, IClientServeurCentral client, IHorloge horloge) : ICopieCleCentral
{
    public const string NonActivee = "synchronisation avec le serveur central non activée (Administration › Synchronisation).";

    public async Task<string?> IndisponibleAsync(CancellationToken ct = default) => await AdresseAsync(ct) is null ? NonActivee : null;

    public async Task DeposerAsync(string empreinte, byte[] fichierCle, CancellationToken ct = default) =>
        await client.DeposerCleRestaurationAsync(await AdresseAsync(ct) ?? throw new RegleMetierException(NonActivee), empreinte, fichierCle, ct);

    public async Task<IReadOnlyList<CopieCleCentrale>> LireAsync(CancellationToken ct = default) =>
        await client.ClesRestaurationAsync(await AdresseAsync(ct) ?? throw new RegleMetierException(NonActivee), ct);

    private async Task<string?> AdresseAsync(CancellationToken ct)
    {
        var p = await depot.ParametresAsync(ct);
        CertificatSyncInfo? c;
        try { c = certificat.Lire(); }
        catch (Exception e) when (e is InvalidOperationException or PlatformNotSupportedException or System.Security.Cryptography.CryptographicException) { c = null; }
        return GenererCodeAccesDistant.Activee(p, c, horloge.MaintenantUtc) ? p.Adresse : null;
    }
}
