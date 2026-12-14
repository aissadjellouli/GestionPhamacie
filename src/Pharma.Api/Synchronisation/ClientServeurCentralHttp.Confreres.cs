using Pharma.Application.Stock;
using Pharma.Application.Synchronisation;
using Pharma.Shared;

namespace Pharma.Api.Synchronisation;

// ---- Lot 2c (script central 109) : client HTTP du serveur central pour les routes /api/v1/confreres ----
// Même client, même certificat, même jeton que la synchronisation (aucun port entrant). Le central rend 200 avec un « statut » stable pour tout résultat
// métier ; une autre réponse devient une ServeurCentralException (404 : service absent). Aucune donnée du patient n'est envoyée.

public sealed partial class ClientServeurCentralHttp : IClientConfreresCentral
{
    private const string RacineConfreres = "api/v1/confreres";

    public async Task<IReadOnlyList<OfficineGroupe>> OfficinesAsync(string adresse, CancellationToken ct = default) =>
        (await LireGetAsync<List<OfficineGroupeDto>>(adresse, RacineConfreres + "/officines", ct) ?? [])
            .Select(o => new OfficineGroupe(o.OfficineId, o.Nom, o.Telephone, o.WilayaCode, o.Commune,
                o.Relation == RegleRelationsLegeres.Legere ? RegleRelationsLegeres.Legere : RegleRelationsLegeres.Groupe)).ToList();

    public async Task<(string Statut, Guid? Id)> DemanderAsync(string adresse, DemandeReseauAEnvoyer d, CancellationToken ct = default)
    {
        var r = await PosterAsync<EnvoiDemandeOfficineDto, ReponseDemandeOfficineDto>(adresse, RacineConfreres + "/demandes",
            new(d.Destinataire, d.Numero, d.Employe, d.PatientAttend,
                d.Lignes.Select(l => new LigneDemandeOfficineDto(l.Rang, l.Produit, l.NumEnregistrement, l.CodeBarre, l.Quantite)).ToList()), ct);
        return (r.Statut, r.DemandeId);
    }

    public async Task<IReadOnlyList<DemandeCentraleConfrere>> FileAsync(string adresse, DateTime? depuisUtc, CancellationToken ct = default)
    {
        var route = RacineConfreres + "/demandes" + (depuisUtc is { } d
            ? "?depuis=" + Uri.EscapeDataString(new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)).ToString("O"))
            : "");
        var file = await LireGetAsync<FileDemandesOfficineDto>(adresse, route, ct) ?? throw new ServeurCentralException("réponse du serveur central vide (demandes entre officines)");
        return (file.Demandes ?? [])
            .Where(x => x is { Sens: "recue" or "envoyee", Numero.Length: > 0, OfficineNom.Length: > 0, Etat.Length: > 0 })
            .Select(x => new DemandeCentraleConfrere(x.Sens, x.Id, x.Numero, x.OfficineId, x.OfficineNom, x.OfficineTelephone, x.OfficineWilaya,
                x.Employe ?? "", x.PatientAttend,
                (x.Lignes ?? []).Select(l => new LigneDemandeReseau(l.Rang, l.Produit, l.NumEnregistrement, l.CodeBarre, l.Quantite)).ToList(),
                x.Etat, x.Raison, x.Reponse?.Select(q => new QuantiteAccordee(q.Rang, q.Quantite)).ToList(),
                x.Remise?.Select(l => new LotRemis(l.Rang, l.Lot, l.Peremption, l.Quantite)).ToList(),
                x.Echeance.UtcDateTime, x.CreeLe.UtcDateTime, x.ModifieLe.UtcDateTime))
            .ToList();
    }

    public async Task<string> RepondreAsync(string adresse, Guid id, bool accepte, string? raison, IReadOnlyList<QuantiteAccordee>? quantites,
        CancellationToken ct = default) =>
        (await PosterAsync<ReponseConfrereRequete, ReponseDemandeOfficineDto>(adresse, $"{RacineConfreres}/demandes/{id:D}/reponse",
            new(accepte, raison, quantites?.Select(q => new QuantiteAccordeeDto(q.Rang, q.Quantite)).ToList()), ct)).Statut;

    public async Task<string> RemettreAsync(string adresse, Guid id, IReadOnlyList<LotRemis> lots, CancellationToken ct = default) =>
        (await PosterAsync<RemiseConfrereRequete, ReponseDemandeOfficineDto>(adresse, $"{RacineConfreres}/demandes/{id:D}/remise",
            new(lots.Select(l => new LotRemisDto(l.Rang, l.Lot, l.Peremption, l.Quantite)).ToList()), ct)).Statut;

    public async Task<string> AnnulerAsync(string adresse, Guid id, string raison, CancellationToken ct = default) =>
        (await PosterAsync<AnnulationConfrereRequete, ReponseDemandeOfficineDto>(adresse, $"{RacineConfreres}/demandes/{id:D}/annulation", new(raison), ct)).Statut;

    public async Task<string> CloturerAsync(string adresse, Guid id, CancellationToken ct = default) =>
        (await PosterAsync<ReponseDemandeOfficineDto>(adresse, $"{RacineConfreres}/demandes/{id:D}/cloture", new StringContent(""), ct)).Statut;

    // ---- H2-1 (script central 121) : mise en relation avec une officine légère ----

    public async Task<(string Statut, Guid? Id)> DemanderRelationAsync(string adresse, string agrement, CancellationToken ct = default)
    {
        var r = await PosterAsync<DemandeRelationLegereRequete, ReponseRelationLegereDto>(adresse, RacineConfreres + "/relations", new(agrement), ct);
        return (r.Statut, r.RelationId);
    }

    public async Task<string> RetirerRelationAsync(string adresse, Guid id, CancellationToken ct = default) =>
        (await PosterAsync<ReponseRelationLegereDto>(adresse, $"{RacineConfreres}/relations/{id:D}/retrait", new StringContent(""), ct)).Statut;

    public async Task<IReadOnlyList<RelationLegereCentrale>> RelationsAsync(string adresse, CancellationToken ct = default) =>
        (await LireGetAsync<List<RelationLegereDto>>(adresse, RacineConfreres + "/relations", ct) ?? [])
            .Where(r => RegleRelationsLegeres.Etats.Contains(r.Etat))
            .Select(r => new RelationLegereCentrale(r.RelationId, r.Etat, r.Legere, r.Nom, r.Telephone, r.WilayaCode, r.Commune, r.RetireePar,
                r.ModifieLe.UtcDateTime, r.Passee)).ToList();

    // ---- Script central 131 : retrait par une ancienne officine légère passée au logiciel complet ----

    public async Task<IReadOnlyList<RelationPasseeCentrale>> RelationsPasseesAsync(string adresse, CancellationToken ct = default) =>
        (await LireGetAsync<List<RelationPasseeDto>>(adresse, RacineConfreres + "/relations/passees", ct) ?? [])
            .Select(r => new RelationPasseeCentrale(r.RelationId, r.Officine, r.Nom, r.WilayaCode, r.Commune)).ToList();

    public async Task<string> RetirerRelationPasseeAsync(string adresse, Guid id, CancellationToken ct = default) =>
        (await PosterAsync<ReponseRelationLegereDto>(adresse, $"{RacineConfreres}/relations/passees/{id:D}/retrait", new StringContent(""), ct)).Statut;
}
