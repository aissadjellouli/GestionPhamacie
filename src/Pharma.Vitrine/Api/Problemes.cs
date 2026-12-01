using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Unicode;
using Pharma.Vitrine.Calculs;

namespace Pharma.Vitrine.Api;

/// <summary>
/// Erreurs en ProblemDetails (plan P0 § 5.2) : type, title, status, detail, code, traceId ; title et detail dans la langue demandée ;
/// jamais de détail technique ni de valeur reçue ; Cache-Control: no-store. 503 : Retry-After 300.
/// </summary>
public static class Problemes
{
    public const string TypeContenu = "application/problem+json; charset=utf-8";

    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Encoder = JavaScriptEncoder.Create(UnicodeRanges.All),
    };

    private static readonly Dictionary<string, (string Fr, string Ar, string En)> Titres = new(StringComparer.Ordinal)
    {
        ["parametres"] = ("Paramètres invalides", "معطيات غير صالحة", "Invalid parameters"),
        ["officine_inconnue"] = ("Officine introuvable", "الصيدلية غير موجودة", "Pharmacy not found"),
        ["introuvable"] = ("Adresse introuvable", "العنوان غير موجود", "Not found"),
        ["methode"] = ("Méthode non permise", "طريقة غير مسموح بها", "Method not allowed"),
        ["trop_de_requetes"] = ("Trop de demandes", "طلبات كثيرة جدا", "Too many requests"),
        ["service_ferme"] = ("Tracodex Qarib arrive bientôt", "تراكودكس قريب قريبا", "Tracodex Qarib is coming soon"),
        ["indisponible"] = ("Service momentanément indisponible", "الخدمة غير متوفرة مؤقتا", "Service temporarily unavailable"),
        ["instantane_trop_ancien"] = ("Données trop anciennes", "معطيات قديمة جدا", "Data too old"),
        ["erreur"] = ("Erreur", "خطأ", "Error"),
    };

    private static readonly Dictionary<string, (string Fr, string Ar, string En)> Details = new(StringComparer.Ordinal)
    {
        ["lieu"] = ("Indiquez une commune, une wilaya ou « autour ».", "حدد بلدية أو ولاية أو « بالقرب ».", "Give a commune, a wilaya or « autour »."),
        ["commune"] = ("Commune inconnue.", "بلدية غير معروفة.", "Unknown commune."),
        ["wilaya"] = ("Wilaya inconnue.", "ولاية غير معروفة.", "Unknown wilaya."),
        ["page"] = ("Page ou taille hors bornes.", "الصفحة أو الحجم خارج الحدود.", "Page or size out of range."),
        ["id"] = ("Identifiant mal formé.", "معرف غير صالح.", "Malformed identifier."),
        ["langue"] = ("Langue inconnue (fr, ar ou en).", "لغة غير معروفة (fr أو ar أو en).", "Unknown language (fr, ar or en)."),
        ["quand"] = ("« quand » : maintenant, aujourdhui ou demain.", "« quand » : maintenant أو aujourdhui أو demain.", "« quand »: maintenant, aujourdhui or demain."),
        ["ouvertes"] = ("« ouvertes » : true ou false.", "« ouvertes » : true أو false.", "« ouvertes »: true or false."),
        ["double"] = ("Paramètre répété.", "معطى مكرر.", "Repeated parameter."),
        ["attendre"] = ("Réessayez dans quelques instants.", "أعد المحاولة بعد قليل.", "Please try again shortly."),
    };

    public static string Titre(string code, string langue) => Choisir(Titres.GetValueOrDefault(code, Titres["erreur"]), langue);

    public static string? Detail(string? cle, string langue) => cle is not null && Details.TryGetValue(cle, out var d) ? Choisir(d, langue) : null;

    private static string Choisir((string Fr, string Ar, string En) t, string langue) => langue switch { Textes.Ar => t.Ar, Textes.En => t.En, _ => t.Fr };

    /// <summary>Écrit une réponse ProblemDetails (code public, détail traduit) ; extensions facultatives (ingestion : erreurs).</summary>
    public static Task EcrireAsync(HttpContext ctx, int statut, string code, string? titre, string? detail, string urlPublique,
        IReadOnlyDictionary<string, object?>? extensions = null)
    {
        var r = ctx.Response;
        if (r.HasStarted) return Task.CompletedTask;
        r.StatusCode = statut;
        r.ContentType = TypeContenu;
        r.Headers.CacheControl = "no-store";
        r.Headers.Remove("ETag");
        if (statut == 503) r.Headers.RetryAfter = "300";
        var corps = new Dictionary<string, object?>
        {
            ["type"] = (string.IsNullOrWhiteSpace(urlPublique) ? "" : urlPublique.TrimEnd('/')) + "/erreurs/" + code,
            ["title"] = titre ?? Titre(code, Textes.Fr),
            ["status"] = statut,
        };
        if (detail is not null) corps["detail"] = detail;
        corps["code"] = code;
        corps["traceId"] = System.Diagnostics.Activity.Current?.Id ?? ctx.TraceIdentifier;
        if (extensions is not null)
            foreach (var (k, v) in extensions) corps[k] = v;
        if (HttpMethods.IsHead(ctx.Request.Method)) return Task.CompletedTask;
        return r.WriteAsync(JsonSerializer.Serialize(corps, Json), ctx.RequestAborted);
    }
}
