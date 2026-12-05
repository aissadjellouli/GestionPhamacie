using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Patients.Qarib;

// ---- Tracodex Qarib, étape « Ordonnance et réservation » (lot L1) : réglage, accord du titulaire, clé Qarib ----

/// <summary>État affiché au poste : réglage, clé en service (jamais la clé privée) et nombre d'ordonnances à juger.</summary>
public sealed record EtatQarib(ReglageQarib Reglage, CleQarib? Cle, int AJuger);

/// <summary>Lecture de l'état (droit « patients.consulter »).</summary>
public sealed class ConsulterEtatQarib(IQaribDepot depot, IPermissionService droits)
{
    public async Task<EtatQarib> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.PatientsConsulter, "voir les ordonnances Tracodex Qarib", ct);
        var aJuger = await depot.ListerAsync(RegleQarib.EtatAJuger, new DemandePage(1, DemandePage.TailleMin), ct);
        return new EtatQarib(await depot.LireReglageAsync(ct), await depot.LireCleEnServiceAsync(ct), aJuger.Total);
    }
}

/// <summary>
/// Compteur des ordonnances à juger pour TOUS les postes de l'officine (décision du titulaire du 2026-12-05, « notif sur tous les postes ») :
/// tout utilisateur connecté, sans droit particulier ; rend seulement le nombre et l'échéance la plus proche, jamais prénom ni donnée de santé.
/// </summary>
public sealed class CompterQaribAJuger(IQaribDepot depot)
{
    public async Task<(int AJuger, DateTime? ProchaineEcheanceUtc)> ExecuterAsync(CancellationToken ct = default)
    {
        var p = await depot.ListerAsync(RegleQarib.EtatAJuger, new DemandePage(1, 50), ct);
        return (p.Total, p.Lignes.Where(d => d.EcheanceReponseUtc is not null).Select(d => d.EcheanceReponseUtc).Min());
    }
}

/// <summary>
/// Réglage local : interrupteur, validité d'une réservation (2 h à 48 h), réserve de boîtes. Pharmacien titulaire seul (comme l'accord). L'interrupteur
/// ne s'allume qu'avec l'accord du titulaire et une clé Qarib en service. Journal « patient_reglage ».
/// </summary>
public sealed class EnregistrerReglageQarib(IQaribDepot depot, IPermissionService droits)
{
    public const string Action = "patient_reglage";
    public const string RefusSansAccord = "L'accord du titulaire sur la charte Tracodex Qarib est nécessaire pour activer « Ordonnance et réservation ».";
    public const string RefusSansCle = "Générez d'abord la clé Qarib de l'officine : sans elle, aucune ordonnance ne peut être lue.";

    public async Task ExecuterAsync(bool active, int delaiRetraitMinutes, int? reserveBoites, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "régler Tracodex Qarib (ordonnance et réservation)", ct);
        if (!RegleQarib.DelaiRetraitValide(delaiRetraitMinutes))
            throw new RegleMetierException("La validité d'une réservation est de 2 heures à 48 heures (120 à 2 880 minutes).");
        if (reserveBoites is < 0 or > RegleQarib.ReserveMax)
            throw new RegleMetierException($"La réserve est de 0 à {RegleQarib.ReserveMax} boîtes (vide : stock minimum du produit, sinon 2).");
        var avant = await depot.LireReglageAsync(ct);
        if (active && !avant.Accord) throw new RegleMetierException(RefusSansAccord, "active");
        if (active && await depot.LireCleEnServiceAsync(ct) is null) throw new RegleMetierException(RefusSansCle, "active");
        await depot.EnregistrerReglageAsync(active, delaiRetraitMinutes, reserveBoites, utilisateurId, new JournalDansTransaction(Action, "patient_reglage", 1,
            new Dictionary<string, object?>
            {
                ["active"] = active, ["delai_retrait_minutes"] = delaiRetraitMinutes, ["reserve_boites"] = reserveBoites,
                ["avant_active"] = avant.Active, ["avant_delai_retrait_minutes"] = avant.DelaiRetraitMinutes, ["avant_reserve_boites"] = avant.ReserveBoites
            }, null), ct);
    }
}

/// <summary>Génère la clé Qarib de l'officine (titulaire, mot de passe ressaisi) : la clé privée reste dans un fichier protégé du PC serveur, la clé publique est enregistrée (copiée au central). Journal « patient_cle ».</summary>
public sealed class GenererCleQarib(IQaribDepot depot, IMagasinCleQarib magasin, IPermissionService droits, VerificationMotDePasseActuel verification)
{
    public const string Action = "patient_cle";
    public const string ChampMotDePasse = "mot_de_passe";

    public async Task<CleQarib> ExecuterAsync(string? motDePasse, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "générer la clé Tracodex Qarib", ct);
        await verification.VerifierAsync(utilisateurId, motDePasse, "patient_cle", ChampMotDePasse, ct);
        var ancienne = await depot.LireCleEnServiceAsync(ct);
        var (cleId, clePublique) = magasin.Generer();
        try
        {
            await depot.EnregistrerCleAsync(cleId, clePublique, utilisateurId, new JournalDansTransaction(Action, "patient_cle", null, new Dictionary<string, object?>
            {
                ["cle_id"] = cleId, ["remplace"] = ancienne?.CleId
            }, null), ct);
        }
        catch
        {
            // Rien n'est enregistré : la clé privée orpheline est retirée (jamais de clé privée sans clé publique en base)
            magasin.Supprimer(cleId);
            throw;
        }
        return (await depot.LireCleEnServiceAsync(ct))!;
    }
}

/// <summary>Lit la charte Qarib au serveur central (titulaire).</summary>
public sealed class LireCharteQarib(IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IPermissionService droits, IHorloge horloge)
{
    public sealed record Resultat(CharteQarib? Charte, string? Indisponible);

    public async Task<Resultat> ExecuterAsync(string? langue, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "lire la charte Tracodex Qarib", ct);
        return await LireAsync(sync, certificat, client, horloge, CentralVitrine.Langue(langue), ct);
    }

    internal static async Task<Resultat> LireAsync(IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IHorloge horloge, string langue, CancellationToken ct)
    {
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return new Resultat(null, CentralVitrine.NonActivee);
        try { return new Resultat(await client.CharteAsync(adresse, langue, ct), null); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { return new Resultat(null, motif); }
    }
}

/// <summary>Résultat de l'accord : Ok, VersionDepassee (la charte a changé au central) ou Indisponible (motif).</summary>
public sealed record ResultatAccordQarib(string Statut, string? Motif = null, int? VersionCourante = null)
{
    public const string Ok = "ok", VersionDepassee = "version_depassee", Indisponible = "indisponible";
}

/// <summary>
/// Accord du titulaire sur la charte Qarib « ordonnance et réservation » : titulaire seul, mot de passe ressaisi, charte lue au central (version
/// et empreinte acceptées = texte courant). L'accord ne publie rien et n'active rien à lui seul. Journal « patient_accord ».
/// </summary>
public sealed class DonnerAccordQarib(IQaribDepot depot, IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IPermissionService droits,
    VerificationMotDePasseActuel verification, IHorloge horloge)
{
    public const string Action = "patient_accord";
    public const string ChampMotDePasse = "mot_de_passe";
    public const string RefusSansCle = EnregistrerReglageQarib.RefusSansCle;

    public async Task<ResultatAccordQarib> ExecuterAsync(int version, string? empreinte, string? langue, string? motDePasse, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "accepter la charte Tracodex Qarib (ordonnance et réservation)", ct);
        var e = empreinte?.Trim().ToLowerInvariant() ?? "";
        if (version < 1 || !RegleQarib.EmpreinteValide(e)) throw new RegleMetierException("Charte : version ou empreinte invalide ; relisez la charte.", "charte");
        if (await depot.LireCleEnServiceAsync(ct) is null) throw new RegleMetierException(RefusSansCle, "cle");
        // Synchronisation non activée : refusé AVANT de compter un essai de mot de passe
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is null) return new ResultatAccordQarib(ResultatAccordQarib.Indisponible, CentralVitrine.NonActivee);
        await verification.VerifierAsync(utilisateurId, motDePasse, "patient_accord", ChampMotDePasse, ct);

        var lu = CentralVitrine.Langue(langue);
        var charte = await LireCharteQarib.LireAsync(sync, certificat, client, horloge, lu, ct);
        if (charte.Charte is not { } c) return new ResultatAccordQarib(ResultatAccordQarib.Indisponible, charte.Indisponible);
        if (c.Version != version || c.Empreinte != e) return new ResultatAccordQarib(ResultatAccordQarib.VersionDepassee, null, c.Version);

        await depot.EnregistrerAccordAsync(c.Version, c.Empreinte, utilisateurId, new JournalDansTransaction(Action, "patient_reglage", 1, new Dictionary<string, object?>
        {
            ["charte_version"] = c.Version, ["charte_empreinte"] = c.Empreinte, ["langue"] = lu
        }, null), ct);
        return new ResultatAccordQarib(ResultatAccordQarib.Ok);
    }
}

/// <summary>Retrait de l'accord : titulaire seul, mot de passe ressaisi ; coupe aussi l'interrupteur. Journal « patient_accord_retire ».</summary>
public sealed class RetirerAccordQarib(IQaribDepot depot, IPermissionService droits, VerificationMotDePasseActuel verification)
{
    public const string Action = "patient_accord_retire";
    public const string RefusSansAccord = "Aucun accord à retirer : « Ordonnance et réservation » n'est pas accepté par le titulaire.";

    public async Task ExecuterAsync(string? motDePasse, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerTitulaireAsync(utilisateurId, "retirer l'accord Tracodex Qarib (ordonnance et réservation)", ct);
        await verification.VerifierAsync(utilisateurId, motDePasse, "patient_accord_retire", DonnerAccordQarib.ChampMotDePasse, ct);
        if (!await depot.RetirerAccordAsync(utilisateurId, new JournalDansTransaction(Action, "patient_reglage", 1, new Dictionary<string, object?>(), null), ct))
            throw new RegleMetierException(RefusSansAccord);
    }
}
