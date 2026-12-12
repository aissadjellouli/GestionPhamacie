using Pharma.Application.Stock;
using Pharma.Shared;

namespace Pharma.Api.Synchronisation;

// ---- Lot 6 H2-4 (script central 124) : client HTTP du serveur central pour les routes /api/v1/confreres/legeres ----
// Même client, même certificat, même jeton que la synchronisation. Le central rend 200 avec un « statut » stable pour tout résultat métier.
// Aucune donnée du patient ni nom d'employé : montant, mode, référence, produits et lots d'un échange hors demande seulement.

public sealed partial class ClientServeurCentralHttp : IClientLegeresCentral
{
    private const string RacineLegeres = "api/v1/confreres/legeres";

    public async Task<(string Statut, Guid? Id)> AnnoncerReglementAsync(string adresse, ReglementLegereAAnnoncer r, CancellationToken ct = default)
    {
        var rep = await PosterAsync<AnnonceReglementLegereRequete, ReponseMouvementLegereDto>(adresse, RacineLegeres + "/reglements",
            new(r.Legere, r.Id, r.Sens, r.Mode, r.Montant, r.Reference, r.AnnuleRef), ct);
        return (rep.Statut, rep.Id);
    }

    public async Task<(string Statut, Guid? Id)> AnnoncerEchangeAsync(string adresse, EchangeLegereAAnnoncer e, CancellationToken ct = default)
    {
        var rep = await PosterAsync<AnnonceEchangeLegereRequete, ReponseMouvementLegereDto>(adresse, RacineLegeres + "/echanges",
            new(e.Legere, e.Id, e.Numero, e.Sens, e.Lignes.Select(l => new LigneEchangeLegereDto(l.Produit, l.NumEnregistrement, l.Lot, l.Peremption,
                l.Quantite, l.Prix)).ToList()), ct);
        return (rep.Statut, rep.Id);
    }

    public async Task<string> TraiterAsync(string adresse, Guid id, string nature, string decision, string? raison, long? reference, CancellationToken ct = default) =>
        (await PosterAsync<TraitementMouvementLegereRequete, ReponseMouvementLegereDto>(adresse, $"{RacineLegeres}/mouvements/{id:D}/traitement",
            new(nature, decision, raison, reference), ct)).Statut;

    public async Task<IReadOnlyList<MouvementLegereCentral>> MouvementsAsync(string adresse, DateTime? depuisUtc, CancellationToken ct = default)
    {
        var route = RacineLegeres + "/mouvements" + (depuisUtc is { } d
            ? "?depuis=" + Uri.EscapeDataString(new DateTimeOffset(DateTime.SpecifyKind(d, DateTimeKind.Utc)).ToString("O"))
            : "");
        return (await LireGetAsync<List<MouvementLegereDto>>(adresse, route, ct) ?? [])
            .Where(m => m is { Nature: RegleMouvementsLegeres.Reglement or RegleMouvementsLegeres.Echange, DeclarePar: "poste" or "legere" }
                        && RegleMouvementsLegeres.Etats.Contains(m.Etat))
            .Select(m => new MouvementLegereCentral(m.Nature, m.Id, m.Legere, m.LegereNom, m.Sens, m.Mode, m.Montant, m.Reference, m.DeclarePar, m.Etat,
                m.Raison, m.PosteRef, m.DemandeNumero, m.DeclareLe.UtcDateTime, m.ModifieLe.UtcDateTime))
            .ToList();
    }
}
