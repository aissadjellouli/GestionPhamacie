using System.Globalization;
using System.Security.Claims;
using Microsoft.AspNetCore.Http.Features;
using Pharma.Api.Securite;
using Pharma.Application.Caisse;

namespace Pharma.Api.Endpoints;

/// <summary>
/// Flux d'événements des postes (SSE, décision du titulaire du 2026-11-29) : GET api/caisse/evenements, réponse « text/event-stream »
/// gardée ouverte. Chaque ligne « event: &lt;sorte&gt; / data: &lt;version&gt; » dit seulement « ceci a changé » (attentes, dispo, compteurs) :
/// AUCUNE donnée métier ni personnelle ; le poste relit alors par les routes habituelles, avec leurs contrôles. Requête HTTP ordinaire :
/// preuve de poste, jeton et contrôle du poste lié au jeton s'appliquent à l'ouverture. Fermée par le serveur au plus tard à l'expiration
/// du jeton et toutes les <see cref="DureeMax"/> : la reconnexion revérifie preuve, jeton, compte et poste. Commentaire de vie toutes les
/// <see cref="Vie"/>. Jamais relayée par un serveur en veille (le poste reste sur la relecture).
/// </summary>
public static class FluxPostes
{
    public const string Route = "/api/caisse/evenements";
    public static readonly TimeSpan Vie = TimeSpan.FromSeconds(15);
    public static readonly TimeSpan DureeMax = TimeSpan.FromMinutes(10);

    // Lambda, jamais la méthode privée directement (constaté le 2026-12-18 sur la livraison obfusquée : les paramètres d'une méthode
    // privée sont renommés, ASP.NET Core ne peut plus les relier et l'API refuse de démarrer). Règle : RoutesObfuscationTests.
    internal static void MapFluxPostes(this RouteGroupBuilder caisse) =>
        caisse.MapGet("/evenements", (HttpContext ctx, DiffuseurCaisse diffuseur, ILoggerFactory journaux) => OuvrirAsync(ctx, diffuseur, journaux))
            .ExigerConnexion();

    private static async Task OuvrirAsync(HttpContext ctx, DiffuseurCaisse diffuseur, ILoggerFactory journaux)
    {
        var journal = journaux.CreateLogger("Pharma.Api.FluxPostes");
        if (ctx.Request.Poste() is not { Length: > 0 } poste)
        {
            ctx.Response.StatusCode = StatusCodes.Status400BadRequest;
            return;
        }
        if (diffuseur.Abonner(poste) is not { } abonnement)
        {
            // Trop d'abonnements sur ce serveur : le poste reste sur la relecture (aucune perte, seulement un délai)
            ctx.Response.StatusCode = StatusCodes.Status503ServiceUnavailable;
            return;
        }
        try
        {
            ctx.Response.StatusCode = StatusCodes.Status200OK;
            ctx.Response.ContentType = "text/event-stream; charset=utf-8";
            ctx.Response.Headers.CacheControl = "no-cache, no-store";
            // Proxy éventuel : ne pas garder la réponse en tampon
            ctx.Response.Headers["X-Accel-Buffering"] = "no";
            ctx.Features.Get<IHttpResponseBodyFeature>()?.DisableBuffering();

            using var fin = CancellationTokenSource.CreateLinkedTokenSource(ctx.RequestAborted);
            fin.CancelAfter(Duree(ctx.User, DateTimeOffset.UtcNow));
            journal.LogDebug("Flux d'événements ouvert pour le poste {Poste}", abonnement.Poste);
            await EcrireAsync(ctx, $"retry: 2000\nevent: version\ndata: {diffuseur.Version}\n\n", fin.Token);

            while (!fin.IsCancellationRequested)
            {
                using var attente = CancellationTokenSource.CreateLinkedTokenSource(fin.Token);
                attente.CancelAfter(Vie);
                bool encore;
                try { encore = await abonnement.Lecteur.WaitToReadAsync(attente.Token); }
                catch (OperationCanceledException) when (!fin.IsCancellationRequested)
                {
                    await EcrireAsync(ctx, ": ok\n\n", fin.Token);
                    continue;
                }
                if (!encore) break;   // abonnement fermé (reconnexion du même poste) : le poste rouvre
                // Plusieurs signaux d'un coup : une ligne par sorte, la version la plus récente
                var dernieres = new Dictionary<string, long>(StringComparer.Ordinal);
                while (abonnement.Lecteur.TryRead(out var s)) dernieres[s.Sorte] = s.Version;
                await EcrireAsync(ctx, string.Concat(dernieres.Select(kv =>
                    $"event: {kv.Key}\ndata: {kv.Value.ToString(CultureInfo.InvariantCulture)}\n\n")), fin.Token);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception e) when (e is IOException or InvalidOperationException)
        {
            // Poste parti (réseau, poste éteint) : rien à faire, l'abonnement est levé ci-dessous
        }
        finally
        {
            diffuseur.Desabonner(abonnement);
            journal.LogDebug("Flux d'événements fermé pour le poste {Poste}", abonnement.Poste);
        }
    }

    /// <summary>Durée du flux : jusqu'à l'expiration du jeton (claim « exp »), au plus <see cref="DureeMax"/>, au moins 1 seconde.</summary>
    internal static TimeSpan Duree(ClaimsPrincipal user, DateTimeOffset maintenant)
    {
        var duree = DureeMax;
        if (long.TryParse(user.FindFirstValue("exp"), NumberStyles.None, CultureInfo.InvariantCulture, out var exp))
        {
            var reste = DateTimeOffset.FromUnixTimeSeconds(exp) - maintenant;
            if (reste < duree) duree = reste;
        }
        return duree < TimeSpan.FromSeconds(1) ? TimeSpan.FromSeconds(1) : duree;
    }

    private static async Task EcrireAsync(HttpContext ctx, string texte, CancellationToken ct)
    {
        await ctx.Response.WriteAsync(texte, ct);
        await ctx.Response.Body.FlushAsync(ct);
    }
}
