using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Version légère, passage en douceur vers le logiciel complet (script central 115, décisions du titulaire du 2026-12-10).
/// Titulaire : « Plus tard » (panneau replié 30 jours, cookie du navigateur seulement : rien n'est écrit au central) et demande de démonstration
/// (code « passage » ; PREMIÈRE écriture du compte du titulaire léger, baisse de sécurité acceptée et compensée en base : une demande ouverte,
/// 3 sur 30 jours, journal sans le message). Éditeur : demande traitée et texte d'offre (code « legere », motif).
/// </summary>
public static class ActionsPassage
{
    /// <summary>Cookie « Plus tard » : panneau replié dans ce navigateur. Valeur fixe, aucune donnée ; durée décidée : 30 jours.</summary>
    public const string CookieReplie = "tracodex_passage_replie";
    public static readonly TimeSpan DureeReplie = TimeSpan.FromDays(30);
    public const string Page = "/legeres/passage";

    public static readonly IReadOnlyList<(string Cle, string Libelle)> Creneaux =
        [("matin", "Le matin"), ("apres_midi", "L'après-midi"), ("indifferent", "Peu importe")];

    public static string Creneau(string? cle) => Creneaux.FirstOrDefault(c => c.Cle == cle).Libelle ?? "—";

    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/mes-officines/passage/plus-tard", ([FromForm] Guid? officine, HttpContext ctx) =>
        {
            if (ctx.Session() is not { Editeur: false }) return Results.Redirect("/acces-refuse");
            ctx.Response.Cookies.Append(CookieReplie, "1", new CookieOptions
            {
                HttpOnly = true, Secure = ctx.Request.IsHttps, SameSite = SameSiteMode.Strict, Path = "/", MaxAge = DureeReplie, IsEssential = true,
            });
            return Results.Redirect(officine is { } id ? $"/mes-officines/{id:D}" : "/mes-officines");
        });

        g.MapPost("/mes-officines/passage/demander", async ([FromForm] Guid? officine, [FromForm] string? creneau, [FromForm] string? message,
            [FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: false }) return Results.Redirect("/acces-refuse");
            if (officine is not { } id) return Results.Redirect("/mes-officines");
            var statut = await depot.TitulaireLegerePassageDemanderAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Passage, code), id,
                Creneaux.Any(c => c.Cle == creneau) ? creneau : null, TexteSaisi.UnParagraphe(message), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"/mes-officines/{id:D}?ok=passage_demandee" : $"/mes-officines/{id:D}?passage=1&erreur={Cle(statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/legeres/passage/traiter", async ([FromForm] Guid? demande, [FromForm] string? motif, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var id = demande ?? Guid.Empty;
            var statut = await depot.PassageTraiterAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Legere, code), id, TexteSaisi.UnParagraphe(motif),
                ctx.RequestAborted);
            var liste = ListeSansDemande(RetourEcran.Origine(retour, Page, Page + "?page=1"));
            return Results.Redirect(statut == "ok" ? $"{liste}&ok=passage_traitee" : $"{liste}&demande={id:D}&erreur={Cle(statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/legeres/passage/offre", async ([FromForm] string? texte, [FromForm] string? motif, [FromForm] string? code, HttpContext ctx, DepotEcrans depot,
            CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.PassageOffreAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Legere, code), TexteSaisi.UnParagraphe(texte),
                TexteSaisi.UnParagraphe(motif), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{Page}?page=1&ok=passage_offre" : $"{Page}?page=1&erreur={Cle(statut)}");
        }).RequireRateLimiting("code");
    }

    /// <summary>
    /// Adresse de la liste sans la demande ouverte ni les messages (page et filtres gardés), toujours avec au moins un paramètre : le
    /// formulaire n'envoie qu'un champ « retour », celui du code de confirmation, qui rouvre la fiche (2026-12-10 : deux champs « retour »
    /// étaient joints par le serveur, « page=1,/legeres… », et la page de retour tombait en erreur 500).
    /// </summary>
    public static string ListeSansDemande(string adresse)
    {
        var morceaux = adresse.Split('?', 2);
        var gardes = morceaux.Length < 2 ? [] : morceaux[1].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.StartsWith("demande=", StringComparison.Ordinal) && !x.StartsWith("erreur=", StringComparison.Ordinal)
                && !x.StartsWith("ok=", StringComparison.Ordinal) && !x.StartsWith("s=", StringComparison.Ordinal)).ToArray();
        return morceaux[0] + "?" + (gardes.Length == 0 ? "page=1" : string.Join("&", gardes));
    }

    public static string Cle(string? statut) =>
        Messages.Erreurs.ContainsKey("passage_" + statut) ? "passage_" + statut : Messages.EstStatutCode(statut) ? statut! : "passage_refuse";
}
