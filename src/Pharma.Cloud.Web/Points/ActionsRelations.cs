using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// H2-1 (« go all H2 » du 2026-12-11, script central 121) : le titulaire d'une officine légère répond aux demandes de mise en relation des
/// officines équipées (accepter : code « relation » ; refuser : sans code) et retire une mise en relation acceptée (code « relation »). La base
/// vérifie le rattachement, l'officine légère, le service « echanges » (acceptation) et note chaque écriture au journal.
/// </summary>
public static class ActionsRelations
{
    /// <summary>États proposés au filtre de la page (liste fermée, identique à la base).</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Etats =
        [("demandee", "À accepter"), ("acceptee", "Acceptées"), ("refusee", "Refusées"), ("retiree", "Retirées")];

    public static string Libelle(string? etat) => etat switch
    {
        "demandee" => "À accepter",
        "acceptee" => "Acceptée",
        "refusee" => "Refusée",
        "retiree" => "Retirée",
        _ => "—",
    };

    public static string Page(Guid officine) => $"/mes-officines/{officine:D}/relations";

    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/mes-officines/{id:guid}/relation-repondre", async (Guid id, [FromForm] Guid? relation, [FromForm] string? decision, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: false }) return Results.Redirect("/acces-refuse");
            bool? accepte = decision switch { "accepter" => true, "refuser" => false, _ => null };
            var r = relation ?? Guid.Empty;
            var statut = await depot.TitulaireLegereRelationRepondreAsync(ctx.EmpreinteJeton()!,
                accepte == true ? codes.EmpreinteAction(ActionsCode.Relation, code) : null, id, r, accepte, ctx.RequestAborted);
            var liste = ActionsPassage.ListeSansDemande(SansRelation(RetourEcran.Origine(retour, Page(id), Page(id) + "?page=1")));
            return Results.Redirect(statut == "ok"
                ? $"{liste}&ok={(accepte == true ? "relation_acceptee" : "relation_refusee")}"
                : $"{liste}&relation={r:D}&erreur={Cle(statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/mes-officines/{id:guid}/relation-retirer", async (Guid id, [FromForm] Guid? relation, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: false }) return Results.Redirect("/acces-refuse");
            var r = relation ?? Guid.Empty;
            var statut = await depot.TitulaireLegereRelationRetirerAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Relation, code), id, r,
                ctx.RequestAborted);
            var liste = ActionsPassage.ListeSansDemande(SansRelation(RetourEcran.Origine(retour, Page(id), Page(id) + "?page=1")));
            return Results.Redirect(statut == "ok" ? $"{liste}&ok=relation_retiree" : $"{liste}&relation={r:D}&erreur={Cle(statut)}");
        }).RequireRateLimiting("code");
    }

    /// <summary>Adresse de la liste sans la relation ouverte en fenêtre (page et filtre gardés).</summary>
    public static string SansRelation(string adresse)
    {
        var morceaux = adresse.Split('?', 2);
        if (morceaux.Length < 2) return adresse;
        var gardes = morceaux[1].Split('&', StringSplitOptions.RemoveEmptyEntries).Where(x => !x.StartsWith("relation=", StringComparison.Ordinal)).ToArray();
        return morceaux[0] + "?" + (gardes.Length == 0 ? "page=1" : string.Join("&", gardes));
    }

    public static string Cle(string? statut) =>
        Messages.Erreurs.ContainsKey("relation_" + statut) ? "relation_" + statut : Messages.EstStatutCode(statut) ? statut! : "relation_refuse";
}
