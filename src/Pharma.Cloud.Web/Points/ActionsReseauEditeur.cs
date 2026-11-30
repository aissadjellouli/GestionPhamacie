using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Script central 052, ÉDITEUR seulement (le contrôle d'accès renvoie le titulaire vers « accès refusé », la base revérifie le rôle) :
///   - noms refusés des réseaux d'entraide (décision N1) : ajout (libellé, catégorie) et retrait, code de confirmation ;
///   - publication d'une nouvelle version de la référence des référentiels (décision R5), source obligatoire, code de confirmation.
/// Contrôles par la base AVANT le code ; jamais un texte saisi renvoyé dans l'adresse.
/// </summary>
public static class ActionsReseauEditeur
{
    public const string PageNoms = "/noms-refuses";
    public const string PageReference = "/reference-referentiels";
    public const string PageRecherche = "/recherche-reseaux";

    /// <summary>Catégories d'un nom refusé (liste fermée, identique à la contrainte ck_reseau_nom_refuse_categorie du 052).</summary>
    public static readonly (string Cle, string Libelle)[] Categories =
        [("marque", "Marque"), ("laboratoire", "Laboratoire"), ("grossiste", "Grossiste"), ("injurieux", "Mot injurieux"), ("autre", "Autre")];

    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/noms-refuses/ajouter", async ([Microsoft.AspNetCore.Mvc.FromForm] string? libelle, [Microsoft.AspNetCore.Mvc.FromForm] string? categorie,
            [Microsoft.AspNetCore.Mvc.FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.AjouterNomRefuseAsync(ctx.EmpreinteJeton()!, libelle?.Trim(), categorie, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PageNoms}?ok=nomrefuse_ajoute" : $"{PageNoms}?erreur={Cle("nomrefuse_", statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/noms-refuses/retirer", async ([Microsoft.AspNetCore.Mvc.FromForm] string? forme, [Microsoft.AspNetCore.Mvc.FromForm] string? code,
            [Microsoft.AspNetCore.Mvc.FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            // Revue n° 65 : retour sur la page d'origine (recherche, catégorie, page) ; refus : le retrait reste ouvert
            var origine = RetourEcran.Origine(retour, PageNoms, $"{PageNoms}?page=1");
            var statut = await depot.RetirerNomRefuseAsync(ctx.EmpreinteJeton()!, forme, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{origine}&ok=nomrefuse_retire"
                : $"{origine}&erreur={Cle("nomrefuse_", statut)}&retirer={Uri.EscapeDataString(forme ?? "")}");
        }).RequireRateLimiting("code");

        // Script central 062 : interrupteur « RS4 activé » (recherche dans les réseaux par défaut et d'entraide), code de confirmation
        g.MapPost("/recherche-reseaux/regler", async ([Microsoft.AspNetCore.Mvc.FromForm] string? active, [Microsoft.AspNetCore.Mvc.FromForm] string? conditions,
            [Microsoft.AspNetCore.Mvc.FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            bool? valeur = active == "oui" ? true : active == "non" ? false : null;
            // La case « Les conditions R1 à R5 sont levées » est revérifiée par la base : l'activation est refusée sans elle
            var statut = await depot.ReglerRs4Async(ctx.EmpreinteJeton()!, valeur, conditions == "oui", codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PageRecherche}?ok={(valeur == true ? "rs4_active" : "rs4_desactive")}" : $"{PageRecherche}?erreur={Cle("rs4_", statut)}");
        }).RequireRateLimiting("code");

        // Script central 062 : limites par défaut de la recherche dans les réseaux ; bornes contrôlées par la base AVANT le code
        g.MapPost("/recherche-reseaux/limites", async ([Microsoft.AspNetCore.Mvc.FromForm] string? limite_jour, [Microsoft.AspNetCore.Mvc.FromForm] string? limite_minute,
            [Microsoft.AspNetCore.Mvc.FromForm] string? essais_quantites, [Microsoft.AspNetCore.Mvc.FromForm] string? plafond_defaut,
            [Microsoft.AspNetCore.Mvc.FromForm] string? resultats_max, [Microsoft.AspNetCore.Mvc.FromForm] string? code,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            static int? Nombre(string? s) => int.TryParse(s?.Trim(), System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
            var statut = await depot.ReglerLimitesRs4Async(ctx.EmpreinteJeton()!,
                [Nombre(limite_jour), Nombre(limite_minute), Nombre(essais_quantites), Nombre(plafond_defaut), Nombre(resultats_max)],
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PageRecherche}?ok=rs4_limites" : $"{PageRecherche}?erreur={Cle("rs4_", statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/reference/publier", async ([Microsoft.AspNetCore.Mvc.FromForm] string? source, [Microsoft.AspNetCore.Mvc.FromForm] string? code,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var (statut, _) = await depot.PublierReferenceAsync(ctx.EmpreinteJeton()!, TexteSaisi.UnParagraphe(source), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PageReference}?ok=reference_publiee" : $"{PageReference}?erreur={Cle("reference_", statut)}");
        }).RequireRateLimiting("code");
    }

    /// <summary>Statut de la base → clé du message : propre à l'écran, sinon code de confirmation, sinon refus générique.</summary>
    public static string Cle(string prefixe, string? statut) =>
        Messages.Erreurs.ContainsKey(prefixe + statut) ? prefixe + statut : Messages.EstStatutCode(statut) ? statut : prefixe + "refuse";
}
