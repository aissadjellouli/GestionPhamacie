using System.Security.Claims;
using System.Text.Json;
using Pharma.Application.Offre;

namespace Pharma.Api.Securite;

/// <summary>
/// Code d'activation obligatoire (décision du titulaire du 2026-12-12, docs/offre-et-options.md) : après les 30 jours d'essai sans code lié à ce
/// serveur, le logiciel est en LECTURE SEULE. Toute requête d'écriture (autre que GET, HEAD, OPTIONS) d'une route /api est refusée (403, code
/// « offre.lecture_seule »), sauf la liste FERMÉE ci-dessous : la connexion et la session, la saisie du code (Mon offre), le super admin
/// (restauration), les sauvegardes, la vigie et les échanges entre serveurs. Consultation et export (GET) restent permis. Le serveur refuse
/// lui-même : masquer un bouton au poste ne suffit pas. Toute modification de la liste : docs/securite-et-droits.md.
/// Vente ouverte avant le passage (décision du 2026-12-13, Q5) : POST /api/caisse/calculer et POST /api/caisse/encaisser passent aussi, mais
/// seulement avec le jeton de vente ouverte du panier (JetonsVenteOuverte) : signé par ce serveur, émis avant le début de la lecture seule et
/// depuis moins de 4 heures, par le même poste pour le même employé, pour la même clé d'encaissement. Toute nouvelle vente est refusée.
/// </summary>
public static class LectureSeuleOffre
{
    public const string Code = "offre.lecture_seule";

    public const string Message = JetonsVenteOuverte.LectureSeuleMessage;

    /// <summary>Préfixes (segments entiers) des écritures permises en lecture seule.</summary>
    public static readonly IReadOnlyList<string> Prefixes =
    [
        // Session : connexion, déconnexion, mot de passe (provisoire à changer), affichage
        "/api/auth",
        // Saisie du code d'activation : seule issue de la lecture seule
        "/api/offre",
        // Super admin (restauration d'une sauvegarde) et sauvegardes : protègent les données
        "/api/super-admin", "/api/admin/sauvegardes",
        // Santé, vigie des postes et échanges entre les deux serveurs (continuité de service)
        "/api/healthcheck", "/api/vigie", "/api/inter-serveurs"
    ];

    /// <summary>
    /// Routes (POST, chemin exact) laissées passer en lecture seule avec un jeton de vente ouverte valable : le calcul du panier et l'encaissement
    /// d'une vente ouverte avant le passage. La mise en attente et la reprise d'une vente en attente restent refusées.
    /// </summary>
    public static readonly IReadOnlyList<string> RoutesVenteOuverte = ["/api/caisse/calculer", "/api/caisse/encaisser"];

    public static bool Ecriture(string methode) => !(HttpMethods.IsGet(methode) || HttpMethods.IsHead(methode) || HttpMethods.IsOptions(methode));

    /// <summary>Route laissée passer quel que soit l'état de l'offre : hors /api, ou dans la liste fermée.</summary>
    public static bool Permise(PathString chemin) =>
        !chemin.StartsWithSegments("/api", StringComparison.OrdinalIgnoreCase)
        || Prefixes.Any(p => chemin.StartsWithSegments(p, StringComparison.OrdinalIgnoreCase));

    /// <summary>Route du calcul ou de l'encaissement d'une vente (chemin exact, barre finale tolérée).</summary>
    public static bool EstVenteOuverte(string methode, PathString chemin) =>
        HttpMethods.IsPost(methode) && RoutesVenteOuverte.Any(r => string.Equals(chemin.Value?.TrimEnd('/'), r, StringComparison.OrdinalIgnoreCase));

    public static async Task FiltrerAsync(HttpContext ctx, RequestDelegate suite)
    {
        if (!Ecriture(ctx.Request.Method) || Permise(ctx.Request.Path))
        {
            await suite(ctx);
            return;
        }
        var offre = await ctx.RequestServices.GetRequiredService<OffreCourante>().LireAsync(ctx.RequestAborted);
        var suivi = ctx.RequestServices.GetService<SuiviLectureSeule>();
        suivi?.Noter(offre.LectureSeule, ctx.RequestServices.GetService<Pharma.Application.Commun.IHorloge>()?.MaintenantUtc ?? DateTime.UtcNow);
        if (!offre.LectureSeule)
        {
            await suite(ctx);
            return;
        }
        var message = Message;
        if (EstVenteOuverte(ctx.Request.Method, ctx.Request.Path))
        {
            var verdict = await ControlerVenteOuverteAsync(ctx, suivi);
            if (verdict == VerdictJetonVente.Valable)
            {
                await suite(ctx);
                return;
            }
            message = JetonsVenteOuverte.Message(verdict);
        }
        ctx.Response.StatusCode = StatusCodes.Status403Forbidden;
        await ctx.Response.WriteAsJsonAsync(new Pharma.Shared.ErreurDto(message, null, false, Code), ctx.RequestAborted);
    }

    /// <summary>Jeton du corps (« jetonVente », « cleEncaissement ») contrôlé pour le poste et l'employé de la requête ; le corps reste lisible ensuite.</summary>
    private static async Task<VerdictJetonVente> ControlerVenteOuverteAsync(HttpContext ctx, SuiviLectureSeule? suivi)
    {
        var jetons = ctx.RequestServices.GetService<JetonsVenteOuverte>();
        if (jetons is null || ctx.User.Identity?.IsAuthenticated != true
            || !long.TryParse(ctx.User.FindFirstValue(ClaimTypes.NameIdentifier), out var utilisateurId))
            return VerdictJetonVente.Absent;
        string? jeton = null;
        Guid? cle = null;
        try
        {
            ctx.Request.EnableBuffering();
            using var doc = await JsonDocument.ParseAsync(ctx.Request.Body, cancellationToken: ctx.RequestAborted);
            ctx.Request.Body.Position = 0;
            if (doc.RootElement.ValueKind == JsonValueKind.Object)
                foreach (var p in doc.RootElement.EnumerateObject())
                {
                    if (p.Name.Equals("jetonVente", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String) jeton = p.Value.GetString();
                    else if (p.Name.Equals("cleEncaissement", StringComparison.OrdinalIgnoreCase) && p.Value.ValueKind == JsonValueKind.String
                             && Guid.TryParse(p.Value.GetString(), out var g)) cle = g;
                }
        }
        catch (JsonException) { return VerdictJetonVente.Faux; }
        return jetons.Verifier(jeton, cle, ctx.Request.Poste(), utilisateurId, suivi?.DebutUtc);
    }
}
