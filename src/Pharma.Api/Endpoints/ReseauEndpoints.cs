using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Offre;
using Pharma.Application.Reseau;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Réseau d'officines, socle (lot RS1, script 178) : localisation de la pharmacie et adhésion aux cercles (groupe du titulaire,
/// réseaux d'entraide, zone), avec leurs restrictions. Droit « reseau.regler » ; pack G (le partage passe par le serveur central).
/// </summary>
internal static class ReseauEndpoints
{
    public static void MapReseau(this RouteGroupBuilder api)
    {
        var g = api.MapGroup("/reseau");

        g.MapGet("/reglages", async (ConsulterReseau c, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(VersDto(await c.ExecuterAsync(user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.ReseauRegler)
           .ExigerPack(PacksOffre.MultiOfficines);

        g.MapPut("/reglages", async (ReglagesReseauDto d, ModifierReseau m, ClaimsPrincipal user, CancellationToken ct) =>
            {
                await m.ExecuterAsync(new ReglagesReseau(
                    new LocalisationPharmacie(d.Localisation.WilayaCode, d.Localisation.Commune, d.Localisation.Latitude, d.Localisation.Longitude),
                    d.Adhesions.Select(a => new AdhesionReseau(a.Cercle, a.Actif, a.Niveau, a.ExclurePsychotropes, a.ExclureSensibles,
                        a.PlafondBoites, a.ReserveBoites, a.RecherchesJour)).ToList()), user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.ReseauRegler)
           .ExigerPack(PacksOffre.MultiOfficines);
    }

    private static ReglagesReseauDto VersDto(ReglagesReseau r) => new(
        new LocalisationPharmacieDto(r.Localisation.WilayaCode, r.Localisation.Commune, r.Localisation.Latitude, r.Localisation.Longitude),
        r.Adhesions.Select(a => new AdhesionReseauDto(a.Cercle, a.Actif, a.Niveau, a.ExclurePsychotropes, a.ExclureSensibles,
            a.PlafondBoites, a.ReserveBoites, a.RecherchesJour)).ToList());
}
