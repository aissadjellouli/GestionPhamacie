using Pharma.Application.Materiel;
using Pharma.Application.Synchronisation;
using Pharma.Shared;

namespace Pharma.Api.Synchronisation;

// ---- Service matériel, lot 5 (script central 108) : client HTTP du serveur central pour les routes du poste /api/v1/materiel ----
// Même client, même certificat, même jeton que la synchronisation (aucun port entrant). Le central rend 200 avec un « statut » stable pour tout
// résultat métier ; une autre réponse devient une ServeurCentralException (le poste affiche « central injoignable »).

public sealed partial class ClientServeurCentralHttp : IClientMaterielPoste
{
    public async Task<EtatMateriel> MaterielEtatAsync(string adresse, CancellationToken ct = default)
    {
        var r = await LireGetAsync<EtatMaterielDto>(adresse, "api/v1/materiel", ct) ?? throw new ServeurCentralException("réponse du serveur central vide (matériel)");
        return new EtatMateriel(
            (r.Offre ?? []).Select(o => new ElementOffreMateriel(o.Genre, o.Id, o.Type, o.Libelle, o.Composition, o.PrixVente, o.GarantieMois)).ToList(),
            (r.Parc ?? []).Select(p => new MaterielPose(p.Id, p.TypeMateriel, p.Materiel, p.NumeroSerie, p.Emplacement, p.PoseLe, p.Etat, p.FinGarantie, p.Garant,
                p.GarantNom, p.Intervention)).ToList(),
            (r.Suivi ?? []).Select(s => new ElementSuiviMateriel(s.Genre, s.Id, s.Numero, s.Etat, s.Objet, s.Montant, s.CreeLe, s.DateCle, s.Detail)).ToList());
    }

    public async Task<IReadOnlyList<LigneMateriel>> MaterielLignesAsync(string adresse, string genre, long id, CancellationToken ct = default)
    {
        var route = genre == "demande" ? $"api/v1/materiel/demandes/{id}/lignes" : $"api/v1/materiel/devis/{id}/lignes";
        var r = await LireGetAsync<LignesMaterielDto>(adresse, route, ct) ?? throw new ServeurCentralException("réponse du serveur central vide (lignes de matériel)");
        return (r.Lignes ?? []).Select(l => new LigneMateriel(l.Libelle, l.Quantite, l.PrixVente, l.Total, l.GarantieMois, l.Genre)).ToList();
    }

    public async Task<ResultatMateriel> MaterielDemanderDevisAsync(string adresse, long auteur, string? message, IReadOnlyList<LigneDemandeDevis> lignes, CancellationToken ct = default)
    {
        var r = await PosterAsync<DemandeDevisMaterielCentralDto, ReponseMaterielCentralDto>(adresse, "api/v1/materiel/devis",
            new(auteur, message, lignes.Select(l => new LigneDemandeDevisDto(l.Genre, l.Id, l.Quantite)).ToList()), ct);
        return new ResultatMateriel(r.Statut, r.Numero);
    }

    public async Task<ResultatMateriel> MaterielSignalerAsync(string adresse, long auteur, long? parc, string nature, string description, string? contact, CancellationToken ct = default)
    {
        var r = await PosterAsync<SignalementMaterielCentralDto, ReponseMaterielCentralDto>(adresse, "api/v1/materiel/pannes",
            new(auteur, parc, nature, description, contact), ct);
        return new ResultatMateriel(r.Statut, r.Numero);
    }
}
