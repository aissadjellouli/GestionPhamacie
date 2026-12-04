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
public sealed record ResultatReleveQarib(int Recues, int Refusees, string? Arret)
{
    public const string Inactif = "inactif", NonActivee = CentralVitrine.NonActivee, Injoignable = CentralVitrine.Injoignable, ServiceAbsent = CentralVitrine.ServiceAbsent;
}

/// <summary>
/// Relève : interroge le central, télécharge les enveloppes des demandes nouvelles, contrôle (empreinte, identifiant de clé, forme, échéance d'effacement
/// de 7 jours au plus), les range, puis accuse réception. Inactive tant que le titulaire n'a pas donné son accord et allumé l'interrupteur. Une demande
/// déjà rangée n'est pas téléchargée de nouveau (seul son accusé est renvoyé).
/// </summary>
public sealed class ReleverQarib(IQaribDepot depot, IMagasinCleQarib magasin, IEnvoiSyncDepot sync, ICertificatSync certificat, IClientQaribCentral client, IHorloge horloge,
    ISignauxCaisse? signaux = null)
{
    public async Task<ResultatReleveQarib> ExecuterAsync(CancellationToken ct = default)
    {
        var reglage = await depot.LireReglageAsync(ct);
        if (!reglage.Active || !reglage.Accord) return new(0, 0, ResultatReleveQarib.Inactif);
        if (await CentralVitrine.AdresseAsync(sync, certificat, horloge, ct) is not { } adresse) return new(0, 0, ResultatReleveQarib.NonActivee);
        IReadOnlyList<DemandeCentrale> annoncees;
        try { annoncees = await client.ReleverAsync(adresse, ct); }
        catch (Exception e) when (CentralVitrine.Motif(e, ct) is { } motif) { return new(0, 0, motif); }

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
                return new(recues, refusees, motif);
            }
        }
        if (recues > 0) signaux?.Signaler(SortesSignal.QaribFile);
        return new(recues, refusees, null);
    }

    private static string? IdentifiantDeEnveloppe(byte[] enveloppe)
    {
        try { return EnveloppeQarib.LireIdentifiantCle(enveloppe); }
        catch (EnveloppeInvalideException) { return null; }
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
