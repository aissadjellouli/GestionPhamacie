using System.Security.Cryptography;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Application.Synchronisation;
using Pharma.Application.Vitrine;

namespace Pharma.Application.Patients.Qarib;

// ---- Tracodex Qarib, étape « Ordonnance et réservation » (lot L1) : relève du central (toutes les 15 s) et entretien horaire ----
// Connexions initiées par l'officine seulement (T17, plan § 4). Une enveloppe n'est accusée au central (qui efface alors son exemplaire) qu'après
// avoir été rangée en base : jamais de perte en route. Le SSE existant prévient les postes (sorte « qarib_file », sans donnée).

/// <summary>Bilan d'une relève : nouvelles demandes rangées, demandes refusées (forme, clé inconnue, empreinte), motif d'arrêt éventuel.</summary>
public sealed record ResultatReleveQarib(int Recues, int Refusees, string? Arret, int Effacees = 0)
{
    public const string Inactif = "inactif", NonActivee = CentralVitrine.NonActivee, Injoignable = CentralVitrine.Injoignable, ServiceAbsent = CentralVitrine.ServiceAbsent;
}

/// <summary>
/// Relève : interroge le central, télécharge les enveloppes des demandes nouvelles, contrôle (empreinte, identifiant de clé, forme, échéance d'effacement
/// de 7 jours au plus), les range, puis accuse réception. Inactive tant que le titulaire n'a pas donné son accord et allumé l'interrupteur. Une demande
/// déjà rangée n'est pas téléchargée de nouveau (seul son accusé est renvoyé).
/// </summary>
public sealed class ReleverQarib(IQaribDepot depot, IMagasinCleQarib magasin, IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IHorloge horloge,
    ISignauxCaisse? signaux = null, IJournal? journal = null)
{
    public const string ActionEffacementOrdre = "patient_effacement_ordre";

    /// <summary>
    /// Ordres d'effacement du central (délivrance, refus, 7 jours, annulation) : la photo locale est effacée (sans effet si elle l'est déjà), puis l'accusé part.
    /// Tant que l'accusé n'est pas passé, le central rend l'ordre à chaque relève : c'est la file de rattrapage (central injoignable : rien n'est perdu, rien
    /// n'est à stocker ici). Un accusé « inconnu » (aucun ordre au central) n'est pas une erreur.
    /// </summary>
    private async Task<int> EffacerSurOrdreAsync(string adresse, CancellationToken ct)
    {
        var effacees = 0;
        foreach (var id in (await client.OrdresEffacementAsync(adresse, ct)).Where(RegleQarib.DossierIdValide).Distinct().Take(100))
        {
            ct.ThrowIfCancellationRequested();
            var etaitPresente = await depot.EffacerAsync(id, ct);
            if (etaitPresente && journal is not null)
                await journal.EcrireSansUtilisateurAsync(ActionEffacementOrdre, "patient_ordonnance_locale", null, new Dictionary<string, object?> { ["dossier"] = id }, ct);
            await client.AccuserEffacementAsync(adresse, id, ct);
            effacees++;
        }
        if (effacees > 0) signaux?.Signaler(SortesSignal.QaribFile);
        return effacees;
    }

    public async Task<ResultatReleveQarib> ExecuterAsync(CancellationToken ct = default)
    {
        var reglage = await depot.LireReglageAsync(ct);
        if (!reglage.Active || !reglage.Accord) return new(0, 0, ResultatReleveQarib.Inactif);
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return new(0, 0, ResultatReleveQarib.NonActivee);
        // Ordres d'effacement d'abord : une photo à effacer n'attend jamais derrière de nouvelles demandes
        int effacees;
        try { effacees = await EffacerSurOrdreAsync(adresse, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { return new(0, 0, motif); }
        IReadOnlyList<DemandeCentrale> annoncees;
        try { annoncees = await client.ReleverAsync(adresse, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { return new(0, 0, motif, effacees); }

        int recues = 0, refusees = 0;
        foreach (var c in annoncees.Take(50))
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                if (await depot.LireAsync(c.DossierId, ct) is not null)
                {
                    // Déjà rangée (accusé perdu à la relève précédente) : on accuse de nouveau, sans rien télécharger
                    await client.AccuserReceptionAsync(adresse, c.DossierId, c.EmpreinteHex, ct);
                    continue;
                }
                if (!RegleQarib.DossierIdValide(c.DossierId) || !RegleQarib.CleIdValide(c.CleId) || !magasin.Existe(c.CleId)) { refusees++; continue; }
                var enveloppe = await client.TelechargerEnveloppeAsync(adresse, c.DossierId, ct);
                var (demande, _) = RegleQarib.ControlerDemande(c, enveloppe, horloge.MaintenantUtc);
                if (demande is null
                    || !CryptographicOperations.FixedTimeEquals(SHA256.HashData(enveloppe), Convert.FromHexString(c.EmpreinteHex))
                    || IdentifiantDeEnveloppe(enveloppe) != c.CleId)
                {
                    refusees++;
                    continue;
                }
                if (await depot.RecevoirAsync(demande, ct)) recues++;
                await client.AccuserReceptionAsync(adresse, c.DossierId, c.EmpreinteHex, ct);
            }
            catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif)
            {
                // Le central a cessé de répondre : ce qui est rangé reste rangé (accusé renvoyé à la relève suivante)
                if (recues > 0) signaux?.Signaler(SortesSignal.QaribFile);
                return new(recues, refusees, motif, effacees);
            }
        }
        if (recues > 0) signaux?.Signaler(SortesSignal.QaribFile);
        return new(recues, refusees, null, effacees);
    }

    private static string? IdentifiantDeEnveloppe(byte[] enveloppe)
    {
        try { return EnveloppeQarib.LireIdentifiantCle(enveloppe); }
        catch (EnveloppeInvalideException) { return null; }
    }
}

/// <summary>
/// Filet des refus interrompus (à chaque passage de la relève, central joint ou non) : un refus à la réception retient l'ordonnance 10 minutes pendant l'appel au
/// central ; si le poste plante pendant l'appel, la retenue n'est jamais levée. Une ordonnance « à juger » dont la retenue est échue est remise à juger (sans retenue),
/// avec une entrée au journal d'audit, un signal de la file et une alerte au titulaire (sans donnée de patient). Si le central avait accepté le refus, son ordre
/// d'effacement, rendu à la relève, efface la photo comme avant. Une seule écriture côté base : un seul poste libère (et alerte) chaque ordonnance.
/// </summary>
public sealed class LibererRefusInterrompusQarib(IQaribDepot depot, IHorloge horloge, Notifications.IAlertesTitulaire? alertes = null,
    ISignauxCaisse? signaux = null, ITraceErreurs? trace = null)
{
    public const string Action = "patient_refus_interrompu_libere";

    public async Task<int> ExecuterAsync(CancellationToken ct = default)
    {
        // Libération et journal d'audit dans la même transaction (base) ; signal et alerte (une seule par passage, avec le nombre) après le commit
        var liberees = await depot.LibererRefusEchusAsync(horloge.MaintenantUtc, Action, ct);
        var n = liberees.Count;
        if (n == 0) return 0;
        signaux?.Signaler(SortesSignal.QaribFile);
        if (alertes is not null)
            await Notifications.AlerteNonEnvoyeeSignalee.SansBlocageAsync(() => alertes.RefusQaribInterrompuAsync(n, ct), "refus Qarib interrompu", trace);
        return n;
    }
}

/// <summary>
/// Entretien (chaque heure) : efface les enveloppes échues (7 jours au plus), supprime les lignes effacées depuis plus de 30 jours, retire du
/// serveur les clés privées de clés RETIRÉES dont plus aucune enveloppe n'est gardée. Renvoie le nombre d'enveloppes effacées.
/// </summary>
public sealed class EntretenirQarib(IQaribDepot depot, IMagasinCleQarib magasin, IHorloge horloge, ISignauxCaisse? signaux = null)
{
    public async Task<int> ExecuterAsync(CancellationToken ct = default)
    {
        var effacees = await depot.PurgerAsync(horloge.MaintenantUtc, ct);
        foreach (var cle in await depot.ListerClesAsync(ct))
            if (cle.RetireeLeUtc is not null && magasin.Existe(cle.CleId) && await depot.CompterEnveloppesAsync(cle.CleId, ct) == 0)
                magasin.Supprimer(cle.CleId);
        if (effacees > 0) signaux?.Signaler(SortesSignal.QaribFile);
        return effacees;
    }
}
