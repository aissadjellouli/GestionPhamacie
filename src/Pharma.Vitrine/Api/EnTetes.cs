namespace Pharma.Vitrine.Api;

/// <summary>
/// En-têtes de sécurité posés sur TOUTES les réponses (plan P0 § 5.6), y compris les erreurs (posés au démarrage de la réponse, donc
/// après un éventuel effacement par le gestionnaire d'exceptions). Aucun en-tête CORS, aucun cookie.
/// </summary>
public static class EnTetes
{
    public const string Csp = "default-src 'self'; script-src 'self'; style-src 'self'; img-src 'self' data:; font-src 'self'; connect-src 'self'; "
                              + "manifest-src 'self'; worker-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

    public static void Poser(HttpResponse r)
    {
        var h = r.Headers;
        h.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
        h.ContentSecurityPolicy = Csp;
        h.XContentTypeOptions = "nosniff";
        h["Referrer-Policy"] = "no-referrer";
        h["Permissions-Policy"] = "geolocation=(self), camera=(), microphone=(), payment=()";
        h["Cross-Origin-Opener-Policy"] = "same-origin";
        h["Cross-Origin-Resource-Policy"] = "same-origin";
        // Ceinture et bretelles : aucune réponse ne pose de cookie ni n'autorise une autre origine
        h.Remove("Set-Cookie");
        h.Remove("Access-Control-Allow-Origin");
        h.Remove("Access-Control-Allow-Credentials");
        if (!h.ContainsKey("Cache-Control")) h.CacheControl = "no-store";
    }
}
