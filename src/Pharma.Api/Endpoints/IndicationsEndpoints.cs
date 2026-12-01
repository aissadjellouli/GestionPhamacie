using System.Security.Claims;
using Pharma.Api.Securite;
using Pharma.Application.Catalogue;
using Pharma.Application.Commun;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Securite;
using Pharma.Shared;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Indications thérapeutiques (2026-11-15, script 104) : liste paginée et filtrée, ajout, modification, désactivation et association
/// à un produit avec le droit de créer au catalogue (catalogue.creer). Jamais de suppression. Recherche au comptoir : api/caisse/produits.
/// </summary>
internal static class IndicationsEndpoints
{
    public static void MapIndications(this RouteGroupBuilder api)
    {
        api.MapGet("/indications", async (bool? actif, string? q, int? page, int? taille, Indications indications, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                var p = await indications.ListerAsync(actif, q, DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                return Results.Ok(new PageDto<IndicationDto>(p.Lignes.Select(Dto).ToList(), p.Total, p.Numero, p.Taille));
            })
           .ExigerPermission(Permissions.CatalogueCreer)
           .GererErreursMetier();

        api.MapPost("/indications", async (IndicationSaisie s, Indications indications, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(Dto(await indications.EnregistrerAsync(null, s.Libelle, true, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.CatalogueCreer)
           .GererErreursMetier();

        api.MapPut("/indications/{id:long}", async (long id, IndicationSaisie s, Indications indications, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(Dto(await indications.EnregistrerAsync(id, s.Libelle, s.Actif, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.CatalogueCreer)
           .GererErreursMetier();

        api.MapGet("/produits/{id:long}/indications", async (long id, Indications indications, ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok((await indications.DuProduitAsync(id, user.UtilisateurId(), ct)).Select(Dto).ToList()))
           .ExigerPermission(Permissions.CatalogueCreer)
           .GererErreursMetier();

        api.MapPut("/produits/{id:long}/indications", async (long id, IndicationsProduitRequete r, Indications indications, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                await indications.AssocierAsync(id, r.IndicationIds, user.UtilisateurId(), ct);
                return Results.NoContent();
            })
           .ExigerPermission(Permissions.CatalogueCreer)
           .GererErreursMetier();

        // ---- Écran « Produits de l'indication » (2026-12-01, lot C) : ajout et retrait en masse, raccourci « tous les produits de cette DCI » ----

        api.MapGet("/indications/{id:long}/produits", async (long id, string? q, int? page, int? taille, Indications indications, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                var (i, p) = await indications.ProduitsAsync(id, q, DemandePage.Lire(page, taille), user.UtilisateurId(), ct);
                return Results.Ok(new ProduitsIndicationDto(Dto(i), new PageDto<ProduitIndiqueDto>(p.Lignes.Select(x => new ProduitIndiqueDto(x.Id,
                    x.NomCommercial, x.Dci, x.Dosage, x.Forme, x.Stock, x.Actif, x.NbIndications)).ToList(), p.Total, p.Numero, p.Taille)));
            })
           .ExigerPermission(Permissions.CatalogueCreer)
           .GererErreursMetier();

        api.MapGet("/indications/{id:long}/apercu-dci", async (long id, string? dci, Indications indications, ClaimsPrincipal user, CancellationToken ct) =>
            {
                var a = await indications.ApercuDciAsync(id, dci, user.UtilisateurId(), ct);
                return Results.Ok(new ApercuAjoutIndicationDto(a.Produits, a.DejaAssocies, a.AAjouter, a.AuMaximum));
            })
           .ExigerPermission(Permissions.CatalogueCreer)
           .GererErreursMetier();

        api.MapPost("/indications/{id:long}/produits", async (long id, AjoutProduitsIndicationRequete r, Indications indications, ClaimsPrincipal user,
                CancellationToken ct) =>
            {
                var res = await indications.AjouterProduitsAsync(id, r.ProduitIds, r.Dci, user.UtilisateurId(), ct);
                return Results.Ok(new ResultatAjoutIndicationDto(res.Ajoutes, res.DejaAssocies));
            })
           .ExigerPermission(Permissions.CatalogueCreer)
           .GererErreursMetier();

        api.MapPost("/indications/{id:long}/produits/retrait", async (long id, RetraitProduitsIndicationRequete r, Indications indications,
                ClaimsPrincipal user, CancellationToken ct) =>
                Results.Ok(new ResultatRetraitIndicationDto(await indications.RetirerProduitsAsync(id, r.ProduitIds, user.UtilisateurId(), ct))))
           .ExigerPermission(Permissions.CatalogueCreer)
           .GererErreursMetier();

        // Pastille de la caisse : indications proposées, pour reconnaître un texte tapé égal à une indication (filtre indicationId)
        api.MapGet("/caisse/indications", async (Indications indications, CancellationToken ct) =>
                Results.Ok((await indications.ActivesAsync(ct)).Select(Dto).ToList()))
           .ExigerPermission(Permissions.CaisseVendre, Permissions.StockConsulter);
    }

    private static IndicationDto Dto(Indication i) => new(i.Id, i.Libelle, i.Actif, i.NbProduits);
}
