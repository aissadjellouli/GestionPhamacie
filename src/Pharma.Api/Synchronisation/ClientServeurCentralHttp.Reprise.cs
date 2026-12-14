using Pharma.Application.Stock;
using Pharma.Application.Synchronisation;
using Pharma.Shared;

namespace Pharma.Api.Synchronisation;

// ---- Lot 6 H2-6 (script central 127) : reprise des échanges de la version légère par le poste de l'officine passée au logiciel complet ----
// Même client, même certificat, même jeton que la synchronisation. Nombres seulement à l'envoi ; aucun patient ni employé reçu.

public sealed partial class ClientServeurCentralHttp : IClientRepriseLegere, IClientInvitationLegere
{
    private const string RacineReprise = "api/v1/confreres/legeres/reprise";

    public async Task<EtatRepriseCentral> EtatRepriseAsync(string adresse, CancellationToken ct = default)
    {
        var e = await LireGetAsync<RepriseLegereEtatDto>(adresse, RacineReprise + "/etat", ct)
                ?? throw new ServeurCentralException("Réponse vide du serveur central (état de la reprise).");
        return new EtatRepriseCentral(e.Statut, e.Confreres, e.Lignes, e.Geles);
    }

    public async Task<RepriseCentrale> RepriseAsync(string adresse, CancellationToken ct = default)
    {
        var r = await LireGetAsync<RepriseLegereDto>(adresse, RacineReprise, ct)
                ?? throw new ServeurCentralException("Réponse vide du serveur central (reprise).");
        return new RepriseCentrale(r.Statut,
            (r.Confreres ?? []).Select(c => new ConfrereRepris(c.Officine, c.Nom ?? "", c.Telephone, c.WilayaCode, c.Commune, c.Relation, c.Solde)).ToList(),
            (r.Historique ?? []).Select(l => new LigneReprise(l.Id, l.Confrere, l.Nature, l.Sens, l.Le.UtcDateTime, l.Numero, l.Montant, l.Etat, l.Mode,
                l.Reference, l.Detail, l.Raison)).ToList());
    }

    public async Task<string> NoterRepriseAsync(string adresse, int confreres, int lignes, CancellationToken ct = default) =>
        (await PosterAsync<RepriseLegereNoteeRequete, ReponseMouvementLegereDto>(adresse, RacineReprise + "/notee", new(confreres, lignes), ct)).Statut;

    // H2-7 (script central 128) : invitation d'une pharmacie hors Tracodex (données de l'officine seulement)
    public async Task<string> InviterAsync(string adresse, InvitationAEnvoyer i, CancellationToken ct = default) =>
        (await PosterAsync<InvitationLegereRequete, ReponseMouvementLegereDto>(adresse, "api/v1/confreres/legeres/invitations",
            new(i.FicheId, i.Nom, i.WilayaCode, i.Commune, i.Telephone), ct)).Statut;
}
