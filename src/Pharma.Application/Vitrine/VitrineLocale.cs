using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Vitrine;

namespace Pharma.Application.Vitrine;

// ---- Tracodex Qarib (vitrine publique), lot V1 : API locale de l'officine (script 207 ; docs/regles-metier.md) ----
// Le poste saisit les horaires publics, les exceptions, la fiche publique et l'accord (charte lue) ; les trois tables partent au serveur
// central par la synchronisation existante (sens montant). Le central seul décide de la publication (interrupteur de l'éditeur, coupé
// par défaut ; lots C1 à C3) ; le poste relit au central l'état de publication et le texte de la charte (routes du lot C2).
// Droit « vitrine.regler » (horaires, exceptions, fiche ; délégable) ; accord et retrait : pharmacien titulaire seul, mot de passe ressaisi.

/// <summary>Fiche publique : nom, adresse, 1 ou 2 téléphones (chiffres seuls).</summary>
public sealed record FichePublique(string? Nom, string? Adresse, string? Telephone1, string? Telephone2);

/// <summary>Exception enregistrée. Note : motif local, jamais envoyé au serveur central.</summary>
public sealed record ExceptionVitrine(long Id, DateOnly Du, DateOnly Au, string Nature, IReadOnlyList<PlageHoraire> Plages, string? Note, DateTime CreeLeUtc);

/// <summary>Accord de publication (le dernier) : version et empreinte de la charte lue, date, auteur ; date du dernier retrait.</summary>
public sealed record AccordVitrine(bool Accord, int? CharteVersion, string? CharteEmpreinte, DateTime? AccordLeUtc, long? AccordPar, string? AccordParNom,
    DateTime? RetraitLeUtc);

/// <summary>Ligne de publication (vide tant que rien n'est enregistré : aucune ligne n'est créée par le script 207).</summary>
public sealed record PublicationVitrine(FichePublique Fiche, string Feries, AccordVitrine Accord, DateTime? ModifieLeUtc)
{
    public static readonly PublicationVitrine Vide = new(new FichePublique(null, null, null, null), FeriesVitrine.Ferme,
        new AccordVitrine(false, null, null, null, null, null, null), null);
}

/// <summary>
/// Valeurs proposées pour préremplir (rien n'est enregistré sans action de l'employé) : identité de la pharmacie (nom, adresse, téléphone)
/// et horaire du contrôle interne (une seule plage, la même tous les jours) ; CommuneRenseignee : commune du référentiel choisie dans
/// Administration › Réseau d'officines (le serveur central place l'officine au centre de sa commune).
/// </summary>
public sealed record SuggestionsVitrine(FichePublique Identite, PlageHoraire? ControleInterne, bool CommuneRenseignee);

/// <summary>Ce que le poste montre : publication, semaine type, exceptions à venir (première page), suggestions et ce qui manque pour publier.</summary>
public sealed record VitrineLocale(PublicationVitrine Publication, IReadOnlyList<JourHoraire> Horaires, Page<ExceptionVitrine> ExceptionsAVenir,
    SuggestionsVitrine Suggestions, IReadOnlyList<string> Manquants);

/// <summary>Codes de « ce qui manque pour publier », calculés sur le poste (le central applique aussi les siens : silence, exclusion…).</summary>
public static class ManquantsVitrine
{
    public const string Fiche = "fiche_incomplete", Horaires = "horaires_vides", Commune = "commune", Accord = "accord";
}

public interface IVitrineDepot
{
    Task<PublicationVitrine> LirePublicationAsync(CancellationToken ct = default);
    Task<IReadOnlyList<JourHoraire>> LireHorairesAsync(CancellationToken ct = default);
    Task<SuggestionsVitrine> SuggestionsAsync(CancellationToken ct = default);
    /// <summary>Semaine type remplacée (lignes inchangées non réécrites : rien de plus ne part au central) et règle des fériés ; journal dans la MÊME transaction.</summary>
    Task EnregistrerHorairesAsync(IReadOnlyList<JourHoraire> horaires, string feries, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    Task EnregistrerFicheAsync(RegleFichePublique.FicheVerifiee fiche, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <param name="aVenir">Vrai : non terminées (fin aujourd'hui ou plus tard) ; faux : terminées ; null : toutes.</param>
    Task<Page<ExceptionVitrine>> ExceptionsAsync(bool? aVenir, DateOnly aujourdhui, DemandePage page, CancellationToken ct = default);
    Task<ExceptionVitrine?> ExceptionAsync(long id, CancellationToken ct = default);
    /// <summary>Numéro de l'exception créée ; null si elle recouvre une exception existante (rien n'est enregistré).</summary>
    Task<long?> AjouterExceptionAsync(RegleExceptionVitrine.ExceptionVerifiee exception, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Faux : exception introuvable (rien n'est journalisé).</summary>
    Task<bool> RetirerExceptionAsync(long id, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    Task EnregistrerAccordAsync(int charteVersion, string charteEmpreinte, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
    /// <summary>Faux : aucun accord en cours (rien n'est modifié ni journalisé).</summary>
    Task<bool> RetirerAccordAsync(long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default);
}

/// <summary>Texte de la charte de publication lu au serveur central : version, texte dans la langue demandée, empreinte SHA-256 (hexadécimal) du texte.</summary>
public sealed record CharteVitrine(int Version, string Langue, string Texte, string Empreinte);

/// <summary>
/// État de publication tenu par le serveur central (route du lot C2) : service ouvert par l'éditeur ; officine publiée, sinon motif
/// (sans_accord, charte_ancienne, fiche_incomplete, sans_commune, exclue, resiliee, silencieuse) ; version de charte exigée ; dates.
/// </summary>
public sealed record EtatVitrineCentral(bool ServiceOuvert, bool Publiee, string? Motif, int? CharteVersionExigee, DateTime? PublieeDepuisUtc,
    DateTime? DernierEnvoiUtc, string? AdresseOfficielle = null, bool QrTicket = false, string? TexteFr = null, string? TexteAr = null, string? IdPublic = null);

/// <summary>Accès au serveur central pour Tracodex Qarib (implémentation : client du central, même certificat que la synchronisation).</summary>
public interface IClientVitrine
{
    Task<CharteVitrine> CharteAsync(string adresse, string langue, CancellationToken ct = default);
    Task<EtatVitrineCentral> EtatAsync(string adresse, CancellationToken ct = default);
}

/// <summary>Accès au serveur central : synchronisation activée exigée, erreurs de transport ramenées à un motif d'indisponibilité.</summary>
public static class CentralVitrine
{
    public const string NonActivee = "non_activee", Injoignable = "injoignable", ServiceAbsent = "service_absent";

    public const string MessageNonActivee = "Tracodex Qarib : synchronisation avec le serveur central non activée.";
    public const string MessageInjoignable = "Tracodex Qarib : serveur central injoignable, réessayez dans un instant.";
    public const string MessageServiceAbsent = "Tracodex Qarib n'est pas encore disponible sur le serveur central.";

    public static string Message(string motif) => motif switch
    {
        NonActivee => MessageNonActivee,
        ServiceAbsent => MessageServiceAbsent,
        _ => MessageInjoignable
    };

    /// <summary>Adresse du central, ou null si la synchronisation n'est pas utilisable (non activée, certificat absent ou échu).</summary>
    public static async Task<string?> AdresseAsync(IEnvoiSyncDepot depot, ICertificatSync certificat, IHorloge horloge, CancellationToken ct)
    {
        var p = await depot.ParametresAsync(ct);
        CertificatSyncInfo? c;
        try { c = certificat.Lire(); }
        catch (Exception e) when (e is InvalidOperationException or PlatformNotSupportedException or CryptographicException) { c = null; }
        return GenererCodeAccesDistant.Activee(p, c, horloge.MaintenantUtc) ? p.Adresse : null;
    }

    /// <summary>Panne de transport ou refus du central : motif ; null pour une autre erreur (qui remonte).</summary>
    public static string? Motif(Exception e, CancellationToken ct) => e switch
    {
        // Central antérieur au lot C2 : route absente
        ServeurCentralException { CodeHttp: 404 } => ServiceAbsent,
        ServeurCentralException or HttpRequestException => Injoignable,
        TaskCanceledException when !ct.IsCancellationRequested => Injoignable,
        _ => null
    };

    /// <summary>Langue de la charte : fr, ar ou en (fr par défaut).</summary>
    public static string Langue(string? langue) => langue?.Trim().ToLowerInvariant() switch
    {
        "ar" => "ar",
        "en" => "en",
        _ => "fr"
    };

    /// <summary>SHA-256 (hexadécimal minuscule) du texte en UTF-8 : même calcul au poste et au central.</summary>
    public static string Empreinte(string texte) => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(texte)));
}

/// <summary>Lecture de Tracodex Qarib sur le poste (droit « vitrine.regler »).</summary>
public sealed class ConsulterVitrine(IVitrineDepot depot, IPermissionService droits, IHorloge horloge)
{
    public const int ExceptionsParPage = 20;

    public async Task<VitrineLocale> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.VitrineRegler, "voir Tracodex Qarib", ct);
        var publication = await depot.LirePublicationAsync(ct);
        var horaires = await depot.LireHorairesAsync(ct);
        var exceptions = await depot.ExceptionsAsync(true, horloge.Aujourdhui, new DemandePage(1, ExceptionsParPage), ct);
        var suggestions = await depot.SuggestionsAsync(ct);
        return new VitrineLocale(publication, horaires, exceptions, suggestions, Manquants(publication, horaires, suggestions));
    }

    public static IReadOnlyList<string> Manquants(PublicationVitrine p, IReadOnlyList<JourHoraire> horaires, SuggestionsVitrine s)
    {
        var res = new List<string>();
        var f = p.Fiche;
        if (f.Nom is null || f.Adresse is null || f.Telephone1 is null) res.Add(ManquantsVitrine.Fiche);
        if (!horaires.Any(j => j.Plages.Count > 0)) res.Add(ManquantsVitrine.Horaires);
        if (!s.CommuneRenseignee) res.Add(ManquantsVitrine.Commune);
        if (!p.Accord.Accord) res.Add(ManquantsVitrine.Accord);
        return res;
    }
}

/// <summary>
/// Semaine type et règle des jours fériés (droit « vitrine.regler ») : contrôlées (bornes, 3 plages, sans chevauchement), enregistrées
/// ensemble ; journal « vitrine_horaires_modifies » avec l'avant et l'après, dans la même transaction.
/// </summary>
public sealed class EnregistrerHorairesVitrine(IVitrineDepot depot, IPermissionService droits)
{
    public const string Action = "vitrine_horaires_modifies";

    public async Task ExecuterAsync(IReadOnlyList<JourHoraire>? jours, string? feries, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.VitrineRegler, "régler les horaires de Tracodex Qarib", ct);
        var horaires = RegleHorairesVitrine.Verifier(jours);
        var f = string.IsNullOrWhiteSpace(feries) ? FeriesVitrine.Ferme : feries.Trim();
        if (!FeriesVitrine.Connue(f)) throw new RegleMetierException("Jours fériés : « fermée » ou « horaires normaux ».", "feries");
        var avantHoraires = await depot.LireHorairesAsync(ct);
        var avantFeries = (await depot.LirePublicationAsync(ct)).Feries;
        await depot.EnregistrerHorairesAsync(horaires, f, utilisateurId, new JournalDansTransaction(Action, "vitrine_horaire", null, new Dictionary<string, object?>
        {
            ["avant"] = Valeur(avantHoraires, avantFeries), ["apres"] = Valeur(horaires, f)
        }, Permissions.VitrineRegler), ct);
    }

    private static object Valeur(IReadOnlyList<JourHoraire> h, string feries) => new
    {
        feries,
        jours = h.Select(j => new { jour = j.Jour, plages = j.Plages.Select(p => $"{RegleHorairesVitrine.Heure(p.DebutMin)}-{RegleHorairesVitrine.Heure(p.FinMin)}").ToList() }).ToList()
    };
}

/// <summary>
/// Fiche publique (droit « vitrine.regler ») : nom, adresse, téléphones contrôlés et mis en forme. Une officine publiée garde une fiche
/// complète. Journal « vitrine_fiche_modifiee » : nom et adresse avant et après ; téléphones seulement « modifié » ou non (jamais en clair).
/// </summary>
public sealed class EnregistrerFicheVitrine(IVitrineDepot depot, IPermissionService droits)
{
    public const string Action = "vitrine_fiche_modifiee";
    public const string RefusPubliee = "Officine publiée dans Tracodex Qarib : le nom, l'adresse et le premier téléphone restent obligatoires (ou retirez d'abord l'officine).";

    public async Task ExecuterAsync(FichePublique saisie, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.VitrineRegler, "modifier la fiche publique de Tracodex Qarib", ct);
        var fiche = RegleFichePublique.Verifier(saisie.Nom, saisie.Adresse, saisie.Telephone1, saisie.Telephone2);
        var avant = await depot.LirePublicationAsync(ct);
        if (avant.Accord.Accord && !fiche.Complete) throw new RegleMetierException(RefusPubliee, fiche.Nom is null ? "nom_public" : fiche.Adresse is null ? "adresse_publique" : "telephone_1");
        var a = avant.Fiche;
        await depot.EnregistrerFicheAsync(fiche, utilisateurId, new JournalDansTransaction(Action, "vitrine_publication", 1, new Dictionary<string, object?>
        {
            ["avant"] = new { nom = a.Nom, adresse = a.Adresse }, ["apres"] = new { nom = fiche.Nom, adresse = fiche.Adresse },
            ["telephone_1"] = a.Telephone1 == fiche.Telephone1 ? "inchangé" : "modifié",
            ["telephone_2"] = a.Telephone2 == fiche.Telephone2 ? "inchangé" : "modifié",
            ["publiee"] = avant.Accord.Accord
        }, Permissions.VitrineRegler), ct);
    }
}

/// <summary>Exceptions, paginées (droit « vitrine.regler ») : à venir, terminées ou toutes.</summary>
public sealed class ListerExceptionsVitrine(IVitrineDepot depot, IPermissionService droits, IHorloge horloge)
{
    public async Task<Page<ExceptionVitrine>> ExecuterAsync(bool? aVenir, DemandePage page, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.VitrineRegler, "voir les exceptions de Tracodex Qarib", ct);
        return await depot.ExceptionsAsync(aVenir, horloge.Aujourdhui, page, ct);
    }
}

/// <summary>Résultat d'un ajout d'exception : Id ; Chevauchement vrai si elle recouvre une exception existante (rien n'est enregistré).</summary>
public sealed record ResultatAjoutException(long? Id, bool Chevauchement);

/// <summary>Ajout d'une exception (droit « vitrine.regler ») ; journal « vitrine_exception_ajoutee » (dates, nature, plages ; jamais la note).</summary>
public sealed class AjouterExceptionVitrine(IVitrineDepot depot, IPermissionService droits, IHorloge horloge)
{
    public const string Action = "vitrine_exception_ajoutee";
    public const string RefusChevauchement = "Cette période recouvre une exception déjà saisie : modifiez les dates ou retirez l'autre exception.";

    public async Task<ResultatAjoutException> ExecuterAsync(DateOnly du, DateOnly au, string? nature, IReadOnlyList<PlageHoraire>? plages, string? note,
        long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.VitrineRegler, "saisir une exception de Tracodex Qarib", ct);
        var e = RegleExceptionVitrine.Verifier(du, au, nature, plages, note, horloge.Aujourdhui);
        var id = await depot.AjouterExceptionAsync(e, utilisateurId, new JournalDansTransaction(Action, "vitrine_exception", null, new Dictionary<string, object?>
        {
            ["du"] = e.Du.ToString("yyyy-MM-dd"), ["au"] = e.Au.ToString("yyyy-MM-dd"), ["nature"] = e.Nature,
            ["plages"] = e.Plages.Select(p => $"{RegleHorairesVitrine.Heure(p.DebutMin)}-{RegleHorairesVitrine.Heure(p.FinMin)}").ToList()
        }, Permissions.VitrineRegler), ct);
        return new ResultatAjoutException(id, id is null);
    }
}

/// <summary>Retrait d'une exception (droit « vitrine.regler ») ; journal « vitrine_exception_retiree ». Faux : introuvable.</summary>
public sealed class RetirerExceptionVitrine(IVitrineDepot depot, IPermissionService droits)
{
    public const string Action = "vitrine_exception_retiree";

    public async Task<bool> ExecuterAsync(long id, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.VitrineRegler, "retirer une exception de Tracodex Qarib", ct);
        if (await depot.ExceptionAsync(id, ct) is not { } e) return false;
        return await depot.RetirerExceptionAsync(id, utilisateurId, new JournalDansTransaction(Action, "vitrine_exception", id, new Dictionary<string, object?>
        {
            ["du"] = e.Du.ToString("yyyy-MM-dd"), ["au"] = e.Au.ToString("yyyy-MM-dd"), ["nature"] = e.Nature
        }, Permissions.VitrineRegler), ct);
    }
}

/// <summary>Charte lue au central, ou motif d'indisponibilité (non_activee, injoignable, service_absent).</summary>
public sealed record ResultatCharteVitrine(CharteVitrine? Charte, string? Indisponible);

/// <summary>
/// Texte de la charte de publication, relu au serveur central dans la langue demandée (droit « vitrine.regler »). La réponse n'est acceptée
/// que si son empreinte est celle du texte reçu (SHA-256) : l'accord porte ainsi sur le texte réellement affiché.
/// </summary>
public sealed partial class LireCharteVitrine(IEnvoiSyncDepot sync, ICertificatSync certificat, IPermissionService droits, IClientVitrine client, IHorloge horloge)
{
    public async Task<ResultatCharteVitrine> ExecuterAsync(string? langue, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.VitrineRegler, "lire la charte de Tracodex Qarib", ct);
        return await LireAsync(sync, certificat, client, horloge, CentralVitrine.Langue(langue), ct);
    }

    internal static async Task<ResultatCharteVitrine> LireAsync(IEnvoiSyncDepot sync, ICertificatSync certificat, IClientVitrine client, IHorloge horloge,
        string langue, CancellationToken ct)
    {
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return new(null, CentralVitrine.NonActivee);
        CharteVitrine c;
        try { c = await client.CharteAsync(adresse, langue, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { return new(null, motif); }
        // Réponse incohérente (version, empreinte, texte vide) : traitée comme une panne, jamais montrée
        if (c.Version < 1 || string.IsNullOrWhiteSpace(c.Texte) || !EmpreinteValide().IsMatch(c.Empreinte ?? "")
            || c.Empreinte != CentralVitrine.Empreinte(c.Texte))
            return new(null, CentralVitrine.Injoignable);
        return new(c with { Langue = langue }, null);
    }

    [GeneratedRegex("^[0-9a-f]{64}$")]
    internal static partial Regex EmpreinteValide();
}

/// <summary>État de publication : réponse du central, ou motif d'indisponibilité ; DeLaMemoire : dernière réponse gardée, à montrer avec son heure.</summary>
public sealed record ResultatEtatVitrine(EtatVitrineCentral? Etat, DateTime? ReponduLeUtc, bool DeLaMemoire, string? Indisponible);

/// <summary>
/// Dernière réponse de l'état de publication (mémoire du serveur de l'officine, singleton). Après un accord ou un retrait (Oublier), le
/// central ne connaît l'action qu'au prochain envoi de la synchronisation : pendant les 10 minutes qui suivent la première relecture, une
/// réponse n'est resservie que 15 secondes, pour que l'écran voie la confirmation dès qu'elle arrive (« go cache état vitrine », 2026-12-01).
/// </summary>
public sealed class MemoireEtatVitrine
{
    /// <summary>Une réponse de moins de 5 minutes est resservie sans nouvel appel au central.</summary>
    public static readonly TimeSpan Duree = TimeSpan.FromMinutes(5);
    /// <summary>Durée de mémoire après un accord ou un retrait local, pendant le suivi.</summary>
    public static readonly TimeSpan DureeApresAction = TimeSpan.FromSeconds(15);
    /// <summary>Durée du suivi après un accord ou un retrait (même borne que l'attente affichée par le poste).</summary>
    public static readonly TimeSpan Suivi = TimeSpan.FromMinutes(10);

    private readonly object verrou = new();
    private (EtatVitrineCentral Etat, DateTime Le)? derniere;
    private bool actionLocale;
    private DateTime? suiviDepuis;

    public void Garder(EtatVitrineCentral etat, DateTime leUtc) { lock (verrou) derniere = (etat, leUtc); }
    /// <summary>Accord ou retrait local : état oublié, mémoire courte pendant le suivi.</summary>
    public void Oublier() { lock (verrou) { derniere = null; actionLocale = true; suiviDepuis = null; } }
    public (EtatVitrineCentral Etat, DateTime Le)? Lire() { lock (verrou) return derniere; }

    /// <summary>Durée de mémoire applicable maintenant : courte pendant le suivi d'un accord ou d'un retrait, 5 minutes sinon.</summary>
    public TimeSpan DureeA(DateTime maintenantUtc)
    {
        lock (verrou)
        {
            if (!actionLocale) return Duree;
            suiviDepuis ??= maintenantUtc;
            if (maintenantUtc >= suiviDepuis && maintenantUtc - suiviDepuis.Value < Suivi) return DureeApresAction;
            (actionLocale, suiviDepuis) = (false, null);
            return Duree;
        }
    }
}

/// <summary>
/// État de publication relu au central (droit « vitrine.regler ») : mémorisé 5 minutes ; central injoignable : dernière réponse avec son heure ;
/// aucune réponse : motif (non_activee, injoignable, service_absent). Ne bloque jamais l'écran.
/// </summary>
public sealed class ConsulterEtatVitrine(IEnvoiSyncDepot sync, ICertificatSync certificat, IPermissionService droits, IClientVitrine client,
    MemoireEtatVitrine memoire, IHorloge horloge, IDiffusionVitrineDepot? diffusion = null)
{
    public async Task<ResultatEtatVitrine> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.VitrineRegler, "voir l'état de Tracodex Qarib", ct);
        var maintenant = horloge.MaintenantUtc;
        var gardee = memoire.Lire();
        if (gardee is { } g && maintenant >= g.Le && maintenant - g.Le < memoire.DureeA(maintenant)) return new(g.Etat, g.Le, true, null);
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return new(null, null, false, CentralVitrine.NonActivee);
        try
        {
            var etat = await client.EtatAsync(adresse, ct);
            memoire.Garder(etat, maintenant);
            // Diffusion (adresse officielle, QR des tickets, textes) : la dernière valeur reçue est gardée en base pour le ticket et l'affiche
            if (diffusion is not null) await diffusion.EnregistrerAsync(RegleDiffusionVitrine.Depuis(etat, maintenant), maintenant, ct);
            return new(etat, maintenant, false, null);
        }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif)
        {
            return gardee is { } d ? new(d.Etat, d.Le, true, null) : new(null, null, false, motif);
        }
    }
}

/// <summary>Résultat de l'accord : Statut ok, version_depassee (charte changée au central : la relire), indisponible (Motif).</summary>
public sealed record ResultatAccordVitrine(string Statut, string? Motif = null, int? VersionCourante = null)
{
    public const string Ok = "ok", VersionDepassee = "version_depassee", Indisponible = "indisponible";
}

/// <summary>
/// Accord de publication dans Tracodex Qarib : pharmacien titulaire SEUL (quel que soit le réglage des droits), fiche complète et semaine
/// type non vide, synchronisation activée, mot de passe ressaisi (mécanisme des actions sensibles), puis charte relue au central : la version
/// et l'empreinte acceptées doivent être celles du texte courant (sinon « version dépassée », rien n'est enregistré). Journal « vitrine_accord ».
/// L'accord ne publie rien à lui seul : le serveur central décide (interrupteur de l'éditeur, coupé par défaut).
/// </summary>
public sealed class DonnerAccordVitrine(IVitrineDepot depot, IEnvoiSyncDepot sync, ICertificatSync certificat, IPermissionService droits,
    VerificationMotDePasseActuel verification, IClientVitrine client, IHorloge horloge, MemoireEtatVitrine? memoire = null)
{
    public const string Action = "vitrine_accord";
    public const string ChampMotDePasse = "mot_de_passe";
    public const string RefusFiche = "Fiche publique incomplète : nom, adresse et premier téléphone sont nécessaires pour publier.";
    public const string RefusHoraires = "Horaires publics vides : saisissez au moins une plage de la semaine type pour publier.";

    public async Task<ResultatAccordVitrine> ExecuterAsync(int version, string? empreinte, string? langue, string? motDePasse, long utilisateurId,
        CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.VitrineRegler, "publier l'officine dans Tracodex Qarib", ct);
        await droits.ExigerTitulaireAsync(utilisateurId, "publier l'officine dans Tracodex Qarib", ct);
        var e = empreinte?.Trim().ToLowerInvariant() ?? "";
        if (version < 1 || !LireCharteVitrine.EmpreinteValide().IsMatch(e))
            throw new RegleMetierException("Charte : version ou empreinte invalide ; relisez la charte.", "charte");
        var publication = await depot.LirePublicationAsync(ct);
        var f = publication.Fiche;
        if (f.Nom is null || f.Adresse is null || f.Telephone1 is null) throw new RegleMetierException(RefusFiche, "fiche");
        if (!(await depot.LireHorairesAsync(ct)).Any(j => j.Plages.Count > 0)) throw new RegleMetierException(RefusHoraires, "horaires");
        // Synchronisation non activée : refusé AVANT de compter un essai de mot de passe
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is null)
            return new ResultatAccordVitrine(ResultatAccordVitrine.Indisponible, CentralVitrine.NonActivee);
        await verification.VerifierAsync(utilisateurId, motDePasse, "vitrine_accord", ChampMotDePasse, ct);

        var lu = CentralVitrine.Langue(langue);
        var charte = await LireCharteVitrine.LireAsync(sync, certificat, client, horloge, lu, ct);
        if (charte.Charte is not { } c) return new ResultatAccordVitrine(ResultatAccordVitrine.Indisponible, charte.Indisponible);
        if (c.Version != version || c.Empreinte != e) return new ResultatAccordVitrine(ResultatAccordVitrine.VersionDepassee, null, c.Version);

        await depot.EnregistrerAccordAsync(c.Version, c.Empreinte, utilisateurId, new JournalDansTransaction(Action, "vitrine_publication", 1, new Dictionary<string, object?>
        {
            ["charte_version"] = c.Version, ["charte_empreinte"] = c.Empreinte, ["langue"] = lu, ["deja_publiee"] = publication.Accord.Accord
        }, Permissions.VitrineRegler), ct);
        memoire?.Oublier();
        return new ResultatAccordVitrine(ResultatAccordVitrine.Ok);
    }
}

/// <summary>
/// Retrait de l'officine de Tracodex Qarib : pharmacien titulaire SEUL, mot de passe ressaisi ; effet local immédiat (accord retiré, date
/// du retrait), sans attendre le central (la synchronisation l'emporte au prochain envoi ; disparition sous ≈ 6 minutes). Journal « vitrine_retrait ».
/// </summary>
public sealed class RetirerAccordVitrine(IVitrineDepot depot, IPermissionService droits, VerificationMotDePasseActuel verification, MemoireEtatVitrine? memoire = null)
{
    public const string Action = "vitrine_retrait";
    public const string RefusSansAccord = "L'officine n'est pas publiée dans Tracodex Qarib : rien à retirer.";

    public async Task ExecuterAsync(string? motDePasse, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.VitrineRegler, "retirer l'officine de Tracodex Qarib", ct);
        await droits.ExigerTitulaireAsync(utilisateurId, "retirer l'officine de Tracodex Qarib", ct);
        var avant = await depot.LirePublicationAsync(ct);
        if (!avant.Accord.Accord) throw new RegleMetierException(RefusSansAccord);
        await verification.VerifierAsync(utilisateurId, motDePasse, "vitrine_retrait", DonnerAccordVitrine.ChampMotDePasse, ct);
        if (!await depot.RetirerAccordAsync(utilisateurId, new JournalDansTransaction(Action, "vitrine_publication", 1, new Dictionary<string, object?>
            {
                ["charte_version"] = avant.Accord.CharteVersion
            }, Permissions.VitrineRegler), ct))
            throw new RegleMetierException(RefusSansAccord);
        memoire?.Oublier();
    }
}
