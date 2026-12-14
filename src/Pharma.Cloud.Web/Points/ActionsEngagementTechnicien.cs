using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Engagement de confidentialité de l'intervenant (script central 132, loi 26-02 : signature électronique simple liée à l'empreinte du texte exact).
/// TECHNICIEN seulement. « engagement-apercu » : la société saisie est vérifiée et la page « Mes interventions » affiche le texte exact rempli (la
/// saisie revient du serveur, SaisiesGardees) ; « engagement » : la case cochée, la version et l'EMPREINTE du texte affiché sont renvoyées ; la base
/// recalcule le texte exact et refuse toute différence (« texte_change », « version »). L'adresse du client est gardée avec l'acceptation si elle
/// est connue. Aucun code de confirmation : la session a déjà son second facteur. Retour toujours sur l'écran du technicien.
/// </summary>
public static class ActionsEngagementTechnicien
{
    public const string Page = MaterielLibelles.PageTechnicien;
    public const string FormulaireApercu = "engagement-apercu";
    public const string FormulaireAccepter = "engagement-accepter";

    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/interventions/engagement-apercu", async ([FromForm] string? societe, HttpContext ctx, DepotEcrans depot) =>
        {
            if (ctx.Session() is not { Technicien: true }) return Results.Redirect("/acces-refuse");
            var (statut, _, _, _) = await depot.TechEngagementTexteAsync(ctx.EmpreinteJeton()!, TexteSaisi.UnParagraphe(societe), ctx.RequestAborted);
            return statut switch
            {
                "ok" => Results.Redirect($"{Page}?ok=engagement_apercu"),
                "deja" => Results.Redirect($"{Page}?ok=engagement_accepte"),
                _ => Results.Redirect($"{Page}?erreur={Cle(statut)}"),
            };
        }).RequireRateLimiting("code");

        g.MapPost("/interventions/engagement", async ([FromForm] int? version, [FromForm] string? societe, [FromForm] string? empreinte, [FromForm] string? accepte,
            HttpContext ctx, DepotEcrans depot) =>
        {
            if (ctx.Session() is not { Technicien: true }) return Results.Redirect("/acces-refuse");
            if (accepte != "oui") return Results.Redirect($"{Page}?erreur=engagement_case");
            var statut = await depot.TechEngagementAccepterAsync(ctx.EmpreinteJeton()!, version, TexteSaisi.UnParagraphe(societe), empreinte?.Trim(),
                ctx.Connection.RemoteIpAddress?.ToString(), ctx.RequestAborted);
            return statut is "ok" or "deja" ? Results.Redirect($"{Page}?ok=engagement_accepte") : Results.Redirect($"{Page}?erreur={Cle(statut)}");
        }).RequireRateLimiting("code");
    }

    /// <summary>Clé du message d'un statut de la base (« engagement_refuse » si le statut est inconnu).</summary>
    public static string Cle(string? statut) => Messages.Erreurs.ContainsKey("engagement_" + statut) ? "engagement_" + statut : "engagement_refuse";
}
