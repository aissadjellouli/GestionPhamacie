using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Service matériel, lot 4 (script central 106) : interventions. ÉDITEUR : ouverture, affectation, renvoi au fournisseur (hors garantie : permis,
/// signalé), retour, rapport, nouvel ordinateur d'un remplacement, fin et annulation, toutes avec le code de confirmation (action « editeur »).
/// TECHNICIEN : son rapport seulement, sur une intervention qui lui est affectée, sans code (sa session a déjà le second facteur). Les contrôles
/// sont faits par la base AVANT le code. Retour sur la page d'origine (RetourEcran) ; jamais un texte saisi dans l'adresse (SaisiesGardees).
/// </summary>
public static class ActionsMaterielInterventions
{
    private const string Page = MaterielLibelles.PageInterventions;
    private const string PageTech = MaterielLibelles.PageTechnicien;

    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/materiel/interventions/ouvrir", async ([FromForm] string? officine, [FromForm] long? parc, [FromForm] string? nature,
            [FromForm] string? description, [FromForm] string? contact, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var (statut, id) = await depot.MatInterOuvrirAsync(ctx.EmpreinteJeton()!, Guid.TryParse(officine, out var o) ? o : null, parc, nature,
                TexteSaisi.UnParagraphe(description), TexteSaisi.UnParagraphe(contact), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            if (statut != "ok") return Results.Redirect($"{Origine(retour, $"{Page}?action=creer")}&erreur={ActionsMateriel.Cle("matinter_", statut)}");
            return Results.Redirect($"{SansChoix(Origine(retour, Page + "?page=1"))}&intervention={id}&action=fiche&ok=matinter_ouverte");
        }).RequireRateLimiting("code");

        // Affectation : un compte technicien, ou « moi » (l'éditeur la prend en charge lui-même : technicien vide)
        g.MapPost("/materiel/interventions/affecter", async ([FromForm] long? intervention, [FromForm] string? technicien, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MatInterAffecterAsync(ctx.EmpreinteJeton()!, intervention ?? 0, Guid.TryParse(technicien, out var t) ? t : null,
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, intervention, "fiche", statut, "matinter_", "matinter_affectee");
        }).RequireRateLimiting("code");

        g.MapPost("/materiel/interventions/renvoyer", async ([FromForm] long? intervention, [FromForm] string? note, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var (statut, horsGarantie) = await depot.MatInterRenvoyerAsync(ctx.EmpreinteJeton()!, intervention ?? 0, TexteSaisi.UnParagraphe(note),
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, intervention, "fournisseur", statut, "matinter_", horsGarantie ? "matinter_renvoyee_hors_garantie" : "matinter_renvoyee");
        }).RequireRateLimiting("code");

        g.MapPost("/materiel/interventions/retour", async ([FromForm] long? intervention, [FromForm] string? note, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MatInterRetourAsync(ctx.EmpreinteJeton()!, intervention ?? 0, TexteSaisi.UnParagraphe(note),
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, intervention, "fournisseur", statut, "matinter_", "matinter_revenue");
        }).RequireRateLimiting("code");

        g.MapPost("/materiel/interventions/rapport", async ([FromForm] long? intervention, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var rapport = await RapportAsync(ctx);
            var statut = await depot.MatInterRapportAsync(ctx.EmpreinteJeton()!, intervention ?? 0, rapport, codes.EmpreinteAction(ActionsCode.Editeur, code),
                ctx.RequestAborted);
            return Fin(retour, intervention, "rapport", statut, "matinter_", "matinter_rapport");
        }).RequireRateLimiting("code");

        g.MapPost("/materiel/interventions/nouveau-poste", async ([FromForm] long? intervention, [FromForm(Name = "nouveau_parc")] long? nouveau, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MatInterNouveauPosteAsync(ctx.EmpreinteJeton()!, intervention ?? 0, nouveau, codes.EmpreinteAction(ActionsCode.Editeur, code),
                ctx.RequestAborted);
            return Fin(retour, intervention, "fin", statut, "matinter_", "matinter_nouveau");
        }).RequireRateLimiting("code");

        g.MapPost("/materiel/interventions/terminer", async ([FromForm] long? intervention, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MatInterTerminerAsync(ctx.EmpreinteJeton()!, intervention ?? 0, codes.EmpreinteAction(ActionsCode.Editeur, code),
                ctx.RequestAborted);
            return Fin(retour, intervention, "fin", statut, "matinterfin_", "matinter_terminee");
        }).RequireRateLimiting("code");

        g.MapPost("/materiel/interventions/annuler", async ([FromForm] long? intervention, [FromForm] string? motif, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MatInterAnnulerAsync(ctx.EmpreinteJeton()!, intervention ?? 0, TexteSaisi.UnParagraphe(motif),
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, intervention, "fin", statut, "matinter_", "matinter_annulee");
        }).RequireRateLimiting("code");

        // Technicien : son rapport, sans code de confirmation
        g.MapPost("/interventions/rapport", async ([FromForm] long? intervention, [FromForm] string? retour, HttpContext ctx, DepotEcrans depot) =>
        {
            if (ctx.Session() is not { Technicien: true }) return Results.Redirect("/acces-refuse");
            var rapport = await RapportAsync(ctx);
            var statut = await depot.TechInterRapportAsync(ctx.EmpreinteJeton()!, intervention ?? 0, rapport, ctx.RequestAborted);
            var origine = RetourEcran.Origine(retour, PageTech, $"{PageTech}?intervention={intervention ?? 0}");
            return Results.Redirect(statut == "ok"
                ? $"{SansChoix(origine)}&intervention={intervention ?? 0}&ok=matinter_rapport"
                : $"{origine}&erreur={ActionsMateriel.Cle("matinter_", statut)}");
        }).RequireRateLimiting("code");
    }

    /// <summary>Rapport lu dans le formulaire : textes en un paragraphe, durée illisible hors bornes (refusée par la base), essais cochés, cases.</summary>
    private static async Task<RapportIntervention> RapportAsync(HttpContext ctx)
    {
        var f = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
        var duree = f["duree"].ToString();
        int? minutes = string.IsNullOrWhiteSpace(duree) ? null : MaterielLibelles.EntierSaisi(duree) ?? -1;
        return new RapportIntervention(TexteSaisi.UnParagraphe(f["constat"]), TexteSaisi.UnParagraphe(f["travail"]), TexteSaisi.UnParagraphe(f["piece"]), minutes,
            f["essais"].Where(e => !string.IsNullOrEmpty(e)).Select(e => e!).ToArray(), f["fini"] == "oui", f["installes"] == "oui", f["retires"] == "oui");
    }

    private static string Origine(string? retour, string defaut) => RetourEcran.Origine(retour, Page, defaut);

    private static IResult Fin(string? retour, long? intervention, string rubrique, string statut, string prefixe, string cleOk)
    {
        var origine = Origine(retour, $"{Page}?intervention={intervention ?? 0}&action={rubrique}");
        return Results.Redirect(statut == "ok"
            ? $"{SansChoix(origine)}&intervention={intervention ?? 0}&action={rubrique}&ok={cleOk}"
            : $"{origine}&erreur={ActionsMateriel.Cle(prefixe, statut)}");
    }

    /// <summary>Adresse sans l'intervention, la rubrique ni l'officine choisie pour l'ouverture (filtres et page gardés) ; au moins un paramètre.</summary>
    public static string SansChoix(string adresse)
    {
        var morceaux = adresse.Split('?', 2);
        var gardes = morceaux.Length < 2 ? [] : morceaux[1].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.StartsWith("intervention=", StringComparison.Ordinal) && !x.StartsWith("action=", StringComparison.Ordinal)
                        && !x.StartsWith("officine_texte=", StringComparison.Ordinal) && !x.StartsWith("choix=", StringComparison.Ordinal)).ToArray();
        return morceaux[0] + "?" + (gardes.Length == 0 ? "page=1" : string.Join("&", gardes));
    }
}
