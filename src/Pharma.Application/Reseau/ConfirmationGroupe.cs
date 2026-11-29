using Pharma.Application.Commun;
using Pharma.Application.Securite;
using Pharma.Application.Synchronisation;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;

namespace Pharma.Application.Reseau;

// ---- Réseau d'officines : confirmation du groupe du titulaire depuis le poste (script central 060, décision M3) ----

/// <summary>
/// État de la confirmation côté serveur central : cette officine a-t-elle confirmé (et quand), combien d'autres officines du même titulaire
/// existent, combien ont confirmé. Le groupe n'est actif que si chaque officine du groupe a confirmé.
/// </summary>
public sealed record EtatConfirmationGroupe(bool Confirme, DateTime? ConfirmeLeUtc, int AutresOfficines, int AutresConfirmees)
{
    /// <summary>Le groupe fonctionne pour cette officine : elle a confirmé et chacune des autres a confirmé (ou elle est seule).</summary>
    public bool GroupeActif => Confirme && AutresOfficines > 0 && AutresConfirmees == AutresOfficines;
}

/// <summary>Lecture de l'état de la confirmation (droit « reseau.regler », celui des réglages du réseau) ; passe par le serveur central.</summary>
public sealed class ConsulterConfirmationGroupe(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientReseau client, IHorloge horloge)
{
    public const string RefusInjoignable = "Serveur central injoignable : l’état de la confirmation n’est pas disponible pour l’instant.";

    public async Task<EtatConfirmationGroupe> ExecuterAsync(long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauRegler, "voir la confirmation du groupe du titulaire", ct);
        var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
        try { return await client.EtatGroupeAsync(adresse, ct); }
        catch (Exception e) when (e is ServeurCentralException or HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new RegleMetierException(RefusInjoignable);
        }
    }
}

/// <summary>
/// Confirmation (ou retrait de la confirmation) que cette officine fait partie du groupe du titulaire. Droit « reseau.regler ». Rien
/// n'est gardé sur le poste : la confirmation est enregistrée par le serveur central (qui la journalise), le poste en garde une trace
/// au journal des actions (action « reseau_groupe_confirme », sans donnée personnelle).
/// </summary>
public sealed class ConfirmerGroupe(IEnvoiSyncDepot depot, ICertificatSync certificat, IPermissionService droits, IClientReseau client, IJournal journal, IHorloge horloge)
{
    public const string Action = "reseau_groupe_confirme";
    public const string RefusInjoignable = "Serveur central injoignable : la confirmation n’a pas été enregistrée. Réessayez dans un instant.";
    public const string RefusInattendu = "Réponse du serveur central inattendue : la confirmation n’a pas été enregistrée.";

    public async Task<EtatConfirmationGroupe> ExecuterAsync(bool confirme, long utilisateurId, CancellationToken ct = default)
    {
        await droits.ExigerAsync(utilisateurId, Permissions.ReseauRegler, "confirmer le groupe du titulaire", ct);
        var adresse = await ChercherStockGroupe.AdresseAsync(depot, certificat, horloge, ct);
        EtatConfirmationGroupe etat;
        try { etat = await client.ConfirmerGroupeAsync(adresse, confirme, ct); }
        catch (Exception e) when (e is ServeurCentralException or HttpRequestException || (e is TaskCanceledException && !ct.IsCancellationRequested))
        {
            throw new RegleMetierException(RefusInjoignable);
        }
        if (etat.Confirme != confirme) throw new RegleMetierException(RefusInattendu);
        await journal.EcrireAsync(utilisateurId, Action, "reseau_adhesion", null, new Dictionary<string, object?>
        {
            ["confirme"] = confirme, ["autres_officines"] = etat.AutresOfficines, ["autres_confirmees"] = etat.AutresConfirmees
        }, Permissions.ReseauRegler, ct);
        return etat;
    }
}
