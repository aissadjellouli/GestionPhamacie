using System.Net;

namespace Pharma.Api.Securite;

/// <summary>
/// Détail de /api/healthcheck (rôle du serveur, adresse du serveur retenu) : réservé à un appel authentifié (jeton valide), à un poste prouvé par sa
/// signature (la vigie du poste sonde aussi sans employé connecté) ou à un appel local au PC serveur (scripts de bascule et de contrôle). Un appel
/// anonyme venu du réseau reçoit seulement le statut et l'heure.
/// </summary>
public static class DetailSante
{
    public static bool Autorise(HttpContext ctx) =>
        ctx.User.Identity?.IsAuthenticated == true
        || ctx.PosteProuve() is not null
        || (ctx.Connection.RemoteIpAddress is { } ip && IPAddress.IsLoopback(ip) && !RelaisOrigineMiddleware.ViaRelais(ctx));
}
