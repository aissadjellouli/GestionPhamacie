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
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.RetirerNomRefuseAsync(ctx.EmpreinteJeton()!, forme, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PageNoms}?ok=nomrefuse_retire" : $"{PageNoms}?erreur={Cle("nomrefuse_", statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/reference/publier", async ([Microsoft.AspNetCore.Mvc.FromForm] string? source, [Microsoft.AspNetCore.Mvc.FromForm] string? code,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var (statut, _) = await depot.PublierReferenceAsync(ctx.EmpreinteJeton()!, source, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PageReference}?ok=reference_publiee" : $"{PageReference}?erreur={Cle("reference_", statut)}");
        }).RequireRateLimiting("code");
    }

    /// <summary>Statut de la base → clé du message : propre à l'écran, sinon code de confirmation, sinon refus générique.</summary>
    public static string Cle(string prefixe, string? statut) =>
        Messages.Erreurs.ContainsKey(prefixe + statut) ? prefixe + statut : statut is "faux" or "expire" or "epuise" or "aucun" ? statut : prefixe + "refuse";
}
