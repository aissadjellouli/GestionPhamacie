using System.Security.Claims;
using Microsoft.AspNetCore.Http.HttpResults;
using Pharma.Application.Commun;
using Pharma.Application.SecuriteBase;
using Pharma.Shared;

namespace Pharma.Api.Securite;

/// <summary>Identifiant de la session de l'employé : le « jti » du jeton de connexion présenté (déjà validé par l'authentification).</summary>
public static class SessionJeton
{
    public static string Identifiant(HttpContext http)
    {
        var porteur = http.Request.Headers.Authorization.FirstOrDefault()?.Split(' ', 2) is { Length: 2 } p ? p[1] : null;
        if (string.IsNullOrWhiteSpace(porteur)) return "";
        try { return new Microsoft.IdentityModel.JsonWebTokens.JsonWebTokenHandler().ReadJsonWebToken(porteur).Id ?? ""; }
        catch (ArgumentException) { return ""; }
    }
}

/// <summary>
/// Export de données protégé (décision C du titulaire, 2026-12-13) : la route refuse sans le jeton d'export à usage unique (en-tête
/// <see cref="EnteteExport.Jeton"/>) obtenu en ressaisissant le mot de passe de l'employé, même session ouverte. Le jeton est lié à l'employé, à sa
/// session et à la famille d'export ; chaque export réussi est inscrit au journal (qui, quoi, période, taille, lignes du fichier CSV).
/// À placer APRÈS le droit exigé : un refus de droit ne consomme pas le jeton.
/// </summary>
public static class ExportProtege
{
    private static readonly string[] ParametresJournalises = ["format", "periode", "date", "du", "au", "produit", "dormant"];

    public static TBuilder ExigerJetonExport<TBuilder>(this TBuilder builder, string objet, Func<HttpContext, bool>? quand = null)
        where TBuilder : IEndpointConventionBuilder
    {
        builder.AddEndpointFilter(async (ctx, next) =>
        {
            var http = ctx.HttpContext;
            if (quand is not null && !quand(http)) return await next(ctx);
            if (!long.TryParse(http.User.FindFirstValue(ClaimTypes.NameIdentifier), out var utilisateurId)) return Results.Unauthorized();
            var journal = http.RequestServices.GetRequiredService<IJournal>();
            var issue = http.RequestServices.GetRequiredService<JetonsExport>().Consommer(
                http.Request.Headers[EnteteExport.Jeton].FirstOrDefault(), utilisateurId, SessionJeton.Identifiant(http), objet);
            if (issue != IssueJetonExport.Valable)
            {
                await journal.EcrireAsync(utilisateurId, "export_refuse", null, null, new Dictionary<string, object?>
                    { ["objet"] = objet, ["motif"] = issue == IssueJetonExport.Absent ? "jeton absent" : "jeton refusé" }, null, http.RequestAborted);
                var absent = issue == IssueJetonExport.Absent;
                return Results.Json(new ErreurDto(absent
                        ? "Export protégé : saisissez de nouveau votre mot de passe pour exporter."
                        : "Autorisation d’export expirée ou déjà utilisée : saisissez de nouveau votre mot de passe pour exporter.",
                    null, false, absent ? EnteteExport.CodeRequis : EnteteExport.CodeInvalide), statusCode: StatusCodes.Status403Forbidden);
            }
            var resultat = await next(ctx);
            await JournaliserAsync(http, journal, utilisateurId, objet, resultat);
            return resultat;
        });
        return builder;
    }

    private static Task JournaliserAsync(HttpContext http, IJournal journal, long utilisateurId, string objet, object? resultat)
    {
        // Aucun fichier remis (format inconnu, période refusée…) : noté comme export refusé, jamais comme export fait (revue du 2026-12-14)
        if (resultat is not IFileHttpResult)
            return journal.EcrireAsync(utilisateurId, "export_refuse", null, null, new Dictionary<string, object?>
                { ["objet"] = objet, ["route"] = http.Request.Path.Value, ["motif"] = "fichier non produit" }, null, http.RequestAborted);
        var details = new Dictionary<string, object?> { ["objet"] = objet, ["route"] = http.Request.Path.Value };
        foreach (var nom in ParametresJournalises)
            if (http.Request.Query[nom].FirstOrDefault() is { Length: > 0 } v) details[nom] = v.Length > 40 ? v[..40] : v;
        if (http.GetRouteValue("code") is string classe) details["classe"] = classe;
        // Filtres sur une personne : seulement le fait qu'il y en a un (jamais le nom)
        if (http.Request.Query.ContainsKey("patient")) details["filtre_patient"] = true;
        if (http.Request.Query.ContainsKey("medecin") || http.Request.Query.ContainsKey("prescripteur")) details["filtre_prescripteur"] = true;
        if (resultat is FileContentHttpResult f)
        {
            details["taille_octets"] = f.FileContents.Length;
            if (f.ContentType?.StartsWith("text/csv", StringComparison.OrdinalIgnoreCase) == true)
                details["lignes_fichier"] = f.FileContents.Span.Count((byte)'\n');
        }
        return journal.EcrireAsync(utilisateurId, "export_donnees", null, null, details, null, http.RequestAborted);
    }
}
