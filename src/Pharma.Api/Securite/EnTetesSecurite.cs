namespace Pharma.Api.Securite;

/// <summary>
/// En-têtes de sécurité de l'API locale (modèle : ServeurEcrans du central). Posés au moment de l'envoi de la réponse (le gestionnaire d'erreurs
/// vide les en-têtes déjà posés). Page du scanner mobile et fichiers statiques : CSP « default-src 'self' » (mobile.js et ZXing sont des fichiers du
/// serveur, aucun script ni style en ligne, la caméra n'est pas concernée par la CSP). Routes /api : CSP « default-src 'none' » (réponses JSON).
/// </summary>
public static class EnTetesSecurite
{
    /// <summary>Page mobile : tout vient du serveur lui-même ; formulaires, cadres et balise base limités à lui.</summary>
    public const string CspPages = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; "
                                   + "object-src 'none'; base-uri 'self'; form-action 'self'; frame-ancestors 'none'";

    /// <summary>Routes de l'API : aucune ressource n'est chargée par une réponse JSON.</summary>
    public const string CspApi = "default-src 'none'; frame-ancestors 'none'";

    public static string Csp(PathString chemin) => chemin.StartsWithSegments("/api") ? CspApi : CspPages;

    public static void Poser(HttpResponse reponse, PathString chemin)
    {
        var h = reponse.Headers;
        h.XContentTypeOptions = "nosniff";
        h.ContentSecurityPolicy = Csp(chemin);
        h["Referrer-Policy"] = "no-referrer";
    }

    public static IApplicationBuilder UtiliserEnTetesSecurite(this IApplicationBuilder app) => app.Use((ctx, suite) =>
    {
        ctx.Response.OnStarting(static etat =>
        {
            var c = (HttpContext)etat;
            Poser(c.Response, c.Request.Path);
            return Task.CompletedTask;
        }, ctx);
        return suite();
    });
}
