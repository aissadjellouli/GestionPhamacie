using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Restes d'ordonnance à délivrer (script 231, lot 3b) : liste (filtres serveur, pagination), restes ouverts d'un patient (rappel à la Caisse),
/// clôture motivée. Création et délivrance : avec la vente (encaissement). Droit de vendre.
/// </summary>
internal static class RestesOrdonnanceEndpoints
{
    public static void MapRestesOrdonnance(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/caisse/restes-ordonnance");

        g.MapGet("", async (string? etat, long? patient, string? texte, string? produit, int? page, int? taille,
                ConsulterRestesOrdonnance consulter, CancellationToken ct) =>
            {
                var p = await consulter.ListerAsync(new FiltreRestesOrdonnance(etat, patient, texte, produit), DemandePage.Lire(page, taille), ct);
                return Results.Ok(new PageDto<ResteOrdonnanceDto>(p.Lignes.Select(Dto).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.CaisseVendre);
        g.MapGet("/patient/{patientId:long}", async (long patientId, ConsulterRestesOrdonnance consulter, CancellationToken ct) =>
                Results.Ok((await consulter.PatientAsync(patientId, ct)).Select(Dto).ToList()))
           .ExigerPermission(Permissions.CaisseVendre);
        g.MapPut("/{id:long}/cloture", async (long id, MotifResteRequete req, CloreResteOrdonnance clore, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await clore.ExecuterAsync(id, req.Motif, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.CaisseVendre);
    }

    private static ResteOrdonnanceDto Dto(ResteOrdonnance r) => new(r.Id, r.PatientId, r.Patient, r.ProduitId, r.Produit, r.QuantitePrescrite,
        r.QuantiteDelivree, r.Restant, r.Statut, r.CreeLe, r.DatePrescription, r.NumeroOrdonnance, r.MedecinId, r.Medecin, r.MedecinWilaya,
        r.VenteNumero, r.MotifCloture, r.ClotureLe, r.DerniereDelivrance);
}
