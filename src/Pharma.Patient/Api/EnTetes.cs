namespace Pharma.Patient.Api;

/// <summary>
/// En-têtes de sécurité posés sur TOUTES les réponses, y compris les erreurs (posés au démarrage de la réponse). L'API ne sert que du JSON :
/// aucune ressource n'est chargeable (CSP « default-src 'none' »). Le cookie de session est posé par l'API elle-même ; aucun en-tête CORS.
/// </summary>
public static class EnTetes
{
    public const string Csp = "default-src 'none'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'";

    public static void Poser(HttpResponse r)
    {
        var h = r.Headers;
        h.StrictTransportSecurity = "max-age=31536000; includeSubDomains";
        h.ContentSecurityPolicy = Csp;
        h.XContentTypeOptions = "nosniff";
        h["Referrer-Policy"] = "no-referrer";
        h["Permissions-Policy"] = "geolocation=(), camera=(), microphone=(), payment=()";
        h["Cross-Origin-Opener-Policy"] = "same-origin";
        h["Cross-Origin-Resource-Policy"] = "same-origin";
        h.Remove("Access-Control-Allow-Origin");
        h.Remove("Access-Control-Allow-Credentials");
        h.CacheControl = "no-store";
    }
}
