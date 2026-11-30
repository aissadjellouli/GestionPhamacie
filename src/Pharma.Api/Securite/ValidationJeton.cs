using System.Security.Claims;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Pharma.Application.Securite;

namespace Pharma.Api.Securite;

/// <summary>
/// À chaque appel authentifié, l'état du compte est relu en base : compte désactivé, mot de passe changé ou réinitialisé,
/// code comptoir effacé ou base restaurée depuis l'ouverture de la connexion → refus (401), l'employé se reconnecte.
/// Un jeton révoqué par la déconnexion est refusé (liste en base locale, script 186, avec un cache mémoire court : RevocationJetons).
/// Le super admin n'est pas en base (fichier du PC serveur, jeton d'une heure) : seul le contrôle de révocation s'applique, sans bloquer
/// si la base est illisible.
/// </summary>
public static class ValidationJeton
{
    public static async Task VerifierAsync(TokenValidatedContext ctx)
    {
        var user = ctx.Principal;
        if (user is null) return;
        if (user.EstSuperAdmin())
        {
            // Jeton du super admin révoqué par sa déconnexion (revue) : refusé ; base illisible (restauration d'urgence) : jamais bloquant
            try
            {
                if (ctx.HttpContext.RequestServices.GetService<RevocationJetons>() is { } rev
                    && await rev.EstRevoqueAsync(ctx.SecurityToken.Id, ctx.HttpContext.RequestAborted))
                    ctx.Fail("Jeton révoqué par la déconnexion.");
            }
            catch (Exception e) when (e is not OperationCanceledException) { }
            return;
        }
        if (!long.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id))
        {
            ctx.Fail("Jeton sans employé.");
            return;
        }
        // Déconnexion explicite (jeton sans poste de la page mobile) : le jeton révoqué est refusé jusqu'à son expiration
        var revocation = ctx.HttpContext.RequestServices.GetService<RevocationJetons>();
        if (revocation is not null && await revocation.EstRevoqueAsync(ctx.SecurityToken.Id, ctx.HttpContext.RequestAborted))
        {
            ctx.Fail("Jeton révoqué par la déconnexion.");
            return;
        }
        EtatConnexion? etat;
        try { etat = await ctx.HttpContext.RequestServices.GetRequiredService<IEtatConnexions>().LireAsync(id, ctx.HttpContext.RequestAborted); }
        // Base illisible : le healthcheck (route publique, sans base) répond comme avant ; le jeton est simplement tenu pour non valide (poste non compté « vu »)
        catch (Exception e) when (e is not OperationCanceledException && ctx.HttpContext.Request.Path.StartsWithSegments("/api/healthcheck", StringComparison.OrdinalIgnoreCase))
        {
            ctx.Fail("État du compte illisible.");
            return;
        }
        if (ValidationConnexion.Refus(etat, ctx.SecurityToken.ValidFrom, user.MotDePasseAChanger()) is { } refus)
            ctx.Fail(refus);
    }
}
