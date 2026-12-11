using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Caisse;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Délivrance sur une ancienne ordonnance du patient (script 233) : anciennes ordonnances proposées à la Caisse (droit de vendre ; la
/// délivrance elle-même se fait avec la vente, droit « caisse.ancienne_ordonnance » ou code d'un ayant droit), réglages du titulaire
/// (lecture : droit de vendre ; modification : « admin.parametres », revérifié par l'application et journalisé).
/// </summary>
internal static class AnciennesOrdonnancesEndpoints
{
    public static void MapAnciennesOrdonnances(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/caisse/anciennes-ordonnances");

        g.MapGet("/patient/{patientId:long}", async (long patientId, ConsulterAnciennesOrdonnances consulter, CancellationToken ct) =>
                Results.Ok((await consulter.PatientAsync(patientId, ct)).Select(Dto).ToList()))
           .ExigerPermission(Permissions.CaisseVendre);
        g.MapGet("/reglages", async (ConsulterAnciennesOrdonnances consulter, CancellationToken ct) =>
            {
                var p = await consulter.ParametresAsync(ct);
                return Results.Ok(new ReglagesAncienneOrdonnanceDto(p.AgeMaxMois, p.DelivrancesMax));
            })
           .ExigerPermission(Permissions.CaisseVendre);
        g.MapPut("/reglages", async (ReglagesAncienneOrdonnanceDto req, ReglerAnciennesOrdonnances regler, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await regler.EnregistrerAsync(req.AgeMaxMois, req.DelivrancesMax, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.AdminParametres);
    }

    private static AncienneOrdonnanceDto Dto(AncienneOrdonnanceProposee a)
    {
        var o = a.Ordonnance;
        return new AncienneOrdonnanceDto(o.Id, o.PatientId, o.DatePrescription, o.Numero, o.MedecinId, o.Medecin, o.Image, o.VenteNumero, o.VenteLe,
            a.Produits.Select(p => new ProduitAncienneOrdonnanceDto(p.ProduitId, p.Produit, p.Quantite, p.Delivrable, p.Raison)).ToList(),
            o.Delivrances, a.DelivrancesMax, a.MaximumAtteint, o.DerniereDelivrance);
    }
}
