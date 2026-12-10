using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http.Features;
using Pharma.Patient.Comptes;
using Pharma.Patient.Demandes;

namespace Pharma.Patient.Api;

/// <summary>Corps de POST /demandes-tracodex/lien : le jeton du lien (dans le corps, jamais dans l'adresse ni au journal).</summary>
public sealed record LienDemandeDto(string? Jeton);

/// <summary>
/// Routes publiques des premières demandes (version légère, sous-lot 1f), sans cookie ni session : le lien sécurisé et le code tiennent lieu
/// d'accès. Verrou propre Patient:Demandes:Ouvertes (fermé par défaut, voir ServeurPatient).
/// </summary>
public static partial class ApiDemandes
{
    public const string Prefixe = ApiPatient.Racine + "/demandes-tracodex";

    [GeneratedRegex("^/api/patient/v1/demandes-tracodex/[0-9a-fA-F-]{36}/morceaux/?$", RegexOptions.IgnoreCase)]
    private static partial Regex RouteMorceau();

    /// <summary>Vrai pour la route des morceaux de la pièce chiffrée (application/octet-stream).</summary>
    public static bool EstRouteMorceau(string? chemin) => chemin is not null && RouteMorceau().IsMatch(chemin);

    public static bool EstRouteLien(string? chemin) => string.Equals(chemin?.TrimEnd('/'), Prefixe + "/lien", StringComparison.OrdinalIgnoreCase);

    public static bool EstRouteDepot(string? chemin) => string.Equals(chemin?.TrimEnd('/'), Prefixe, StringComparison.OrdinalIgnoreCase);

    public static bool EstRouteDemande(string? chemin) => chemin is not null
        && (chemin.Equals(Prefixe, StringComparison.OrdinalIgnoreCase) || chemin.StartsWith(Prefixe + "/", StringComparison.OrdinalIgnoreCase));

    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/demandes-tracodex/lien", async (HttpContext ctx, LienDemandeDto dto, ServiceDemandes service, OptionsPatient o, CancellationToken ct) =>
        {
            var r = await service.ConsulterAsync(dto.Jeton, ct);
            return r.Succes ? ApiPatient.Json(200, r.Valeur) : ApiPatient.Erreur(ctx, r.Erreur!, o);
        });

        g.MapPost("/demandes-tracodex", async (HttpContext ctx, DepotDemandeDto dto, ServiceDemandes service, OptionsPatient o, CancellationToken ct) =>
        {
            var r = await service.DeposerAsync(dto, ct);
            return r.Succes ? ApiPatient.Json(202, r.Valeur) : ApiPatient.Erreur(ctx, r.Erreur!, o);
        });

        g.MapPost("/demandes-tracodex/{id:guid}/morceaux", async (HttpContext ctx, Guid id, int? n, ServiceDemandes service, OptionsPatient o, CancellationToken ct) =>
        {
            if (n is null) return ApiPatient.Erreur(ctx, new Refus(400, "parametres"), o);
            var max = o.Demandes.TailleMorceauMaxOctets;
            if (ctx.Request.ContentLength > max) return ApiPatient.Erreur(ctx, new Refus(413, "trop_gros"), o);
            if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } taille) taille.MaxRequestBodySize = max + 1;
            var corps = await ApiOrdonnances.LireBorneAsync(ctx.Request.Body, max, ct);
            if (corps is null) return ApiPatient.Erreur(ctx, new Refus(413, "trop_gros"), o);
            var r = await service.RecevoirMorceauAsync(id, ctx.Request.Headers["X-Depot"].ToString(), n.Value, corps, ct);
            return r.Succes ? ApiPatient.Json(200, r.Valeur) : ApiPatient.Erreur(ctx, r.Erreur!, o);
        });
    }
}
