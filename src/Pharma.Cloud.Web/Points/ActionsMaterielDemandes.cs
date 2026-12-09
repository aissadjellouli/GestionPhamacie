using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Service matériel, lot 5 (script central 108) : demandes de devis envoyées depuis le poste des officines. ÉDITEUR seulement : créer le devis
/// (brouillon relié à la demande, formules dépliées, prix du catalogue du moment) ou classer la demande sans suite avec un motif, toutes deux avec
/// le code de confirmation (action « editeur »). Les contrôles sont faits par la base AVANT le code. Retour sur la page d'origine (RetourEcran) ;
/// jamais un texte saisi dans l'adresse (SaisiesGardees). Les pannes signalées se traitent dans l'écran « Interventions ».
/// </summary>
public static class ActionsMaterielDemandes
{
    private const string Page = MaterielLibelles.PageDemandes;

    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/materiel/demandes/devis", async ([FromForm] long? demande, [FromForm(Name = "mode_vente")] string? mode, [FromForm] string? validite,
            [FromForm] string? code, [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            DateOnly? jusquAu = DateOnly.TryParseExact(validite, "yyyy-MM-dd", out var j) ? j : null;
            var (statut, commande) = await depot.MatDemandeDevisAsync(ctx.EmpreinteJeton()!, demande ?? 0, mode, jusquAu,
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            var origine = Origine(retour, demande);
            // Devis créé : il se complète et s'envoie dans l'écran « Commandes et devis »
            return Results.Redirect(statut == "ok"
                ? $"{MaterielLibelles.PageCommandes}?commande={commande}&ok=matdemande_devis"
                : $"{origine}&erreur={ActionsMateriel.Cle("matdemande_", statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/materiel/demandes/classer", async ([FromForm] long? demande, [FromForm] string? motif, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MatDemandeClasserAsync(ctx.EmpreinteJeton()!, demande ?? 0, TexteSaisi.UnParagraphe(motif),
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            var origine = Origine(retour, demande);
            return Results.Redirect(statut == "ok"
                ? $"{SansChoix(origine)}&demande={demande ?? 0}&ok=matdemande_classee"
                : $"{origine}&erreur={ActionsMateriel.Cle("matdemande_", statut)}");
        }).RequireRateLimiting("code");
    }

    private static string Origine(string? retour, long? demande) => RetourEcran.Origine(retour, Page, $"{Page}?demande={demande ?? 0}");

    /// <summary>Adresse sans la demande choisie (filtres, vue et page gardés) ; au moins un paramètre.</summary>
    public static string SansChoix(string adresse)
    {
        var morceaux = adresse.Split('?', 2);
        var gardes = morceaux.Length < 2 ? [] : morceaux[1].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.StartsWith("demande=", StringComparison.Ordinal)).ToArray();
        return morceaux[0] + "?" + (gardes.Length == 0 ? "page=1" : string.Join("&", gardes));
    }
}
