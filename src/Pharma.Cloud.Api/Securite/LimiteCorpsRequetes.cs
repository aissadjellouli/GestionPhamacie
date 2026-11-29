using Microsoft.AspNetCore.Http.Features;
using Pharma.Cloud.Api.Referentiels;

namespace Pharma.Cloud.Api.Securite;

/// <summary>
/// Limite de taille des corps de requête de l'API centrale (2026-11-29, demande du titulaire) : 16 Kio partout, et une taille élevée seulement
/// pour un APPELANT CONNU (certificat d'officine délivré par l'autorité du central et valable) sur le dépôt des lots (limite de Kestrel,
/// ControleLot.TailleMax) et sur les empreintes des référentiels géographiques (lot RS3d, ReferentielsPoste.OctetsMax). Un appelant inconnu,
/// même sur ces deux routes, garde 16 Kio : refus 413 par Kestrel avant toute lecture.
/// </summary>
public static class LimiteCorpsRequetes
{
    public const long Defaut = 16 * 1024;
    public const string RouteEmpreintes = "/api/v1/referentiels/empreintes";
    public const string RouteLots = "/api/v1/lots";

    /// <summary>Taille maximale à imposer ; null : la limite de Kestrel reste celle du serveur (dépôt des lots d'un appelant connu).</summary>
    public static long? Taille(bool appelantConnu, PathString chemin)
    {
        if (!appelantConnu) return Defaut;
        if (chemin.StartsWithSegments(RouteEmpreintes)) return ReferentielsPoste.OctetsMax;
        return chemin.StartsWithSegments(RouteLots) ? null : Defaut;
    }

    /// <summary>Pose la limite sur la requête (sans effet si Kestrel la déclare en lecture seule : corps déjà commencé).</summary>
    public static void Appliquer(HttpContext ctx, bool appelantConnu)
    {
        if (ctx.Features.Get<IHttpMaxRequestBodySizeFeature>() is not { IsReadOnly: false } fonction) return;
        if (Taille(appelantConnu, ctx.Request.Path) is { } taille) fonction.MaxRequestBodySize = taille;
    }
}
