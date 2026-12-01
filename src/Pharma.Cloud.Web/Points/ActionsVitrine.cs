using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Tracodex Qarib (vitrine publique), lot C3, scripts centraux 080 et 083, ÉDITEUR seulement (le contrôle d'accès renvoie le titulaire vers
/// « accès refusé », la base revérifie le rôle) : interrupteur (coupé par défaut ; l'ouverture exige les trois conditions R1, R4 et R7),
/// seuils, diffusion (script 084 : adresse officielle, QR des tickets, textes), exclusion et levée, jours fériés. Chaque action exige un code de confirmation (action « editeur »). Les contrôles de forme sont
/// faits par la base AVANT le code ; jamais un texte saisi renvoyé dans l'adresse (la saisie refusée revient du serveur, SaisiesGardees).
/// </summary>
public static class ActionsVitrine
{
    public const string PageOfficines = "/vitrine/officines";
    public const string PageExclusions = "/vitrine/exclusions";
    public const string PageFeries = "/vitrine/feries";
    public const string PageDiffusion = "/vitrine/diffusion";
    public const string PageMentions = "/vitrine/mentions";

    public static void Mapper(RouteGroupBuilder g)
    {
        // Interrupteur : « oui » ouvre, « non » coupe. L'ouverture exige les trois cases (R1 avis du CNOP, R4 hébergeur, R7 avis juridique) ;
        // la base revérifie la case unique « conditions levées » et refuse l'ouverture sans elle.
        g.MapPost("/vitrine/regler", async ([FromForm] string? active, [FromForm] string? r1, [FromForm] string? r4, [FromForm] string? r7,
            [FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            bool? valeur = active == "oui" ? true : active == "non" ? false : null;
            var conditions = r1 == "oui" && r4 == "oui" && r7 == "oui";
            var statut = await depot.VitrineReglerAsync(ctx.EmpreinteJeton()!, valeur, conditions, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{VitrineLibelles.Page}?ok={(valeur == true ? "vitrine_active" : "vitrine_desactive")}" : $"{VitrineLibelles.Page}?erreur={Cle("vitrine_", statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/vitrine/seuils", async ([FromForm(Name = "gardes_heures")] string? gardes, [FromForm(Name = "silence_jours")] string? silence, [FromForm] string? code,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.VitrineSeuilsAsync(ctx.EmpreinteJeton()!, VitrineLibelles.Entier(gardes), VitrineLibelles.Entier(silence), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{VitrineLibelles.Page}?ok=vitrine_seuils" : $"{VitrineLibelles.Page}?erreur={Cle("vitrine_", statut)}");
        }).RequireRateLimiting("code");

        // Diffusion (script 084) : adresse officielle, option « QR sur les tickets » (case cochée = oui), textes fr et ar ; refus : retour sur l'écran, saisie gardée
        g.MapPost("/vitrine/diffusion", async ([FromForm] string? adresse, [FromForm(Name = "qr_ticket")] string? qr, [FromForm(Name = "texte_fr")] string? texteFr,
            [FromForm(Name = "texte_ar")] string? texteAr, [FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.VitrineDiffusionReglerAsync(ctx.EmpreinteJeton()!, TexteSaisi.UnParagraphe(adresse), qr == "oui", TexteSaisi.UnParagraphe(texteFr),
                TexteSaisi.UnParagraphe(texteAr), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PageDiffusion}?ok=vitrine_diffusion" : $"{PageDiffusion}?erreur={Cle("vitrinediff_", statut)}");
        }).RequireRateLimiting("code");

        // Mentions légales (script 085) : champs d'une ligne, tous facultatifs (vide = « À COMPLÉTER » dans l'application) ; refus : retour sur l'écran, saisie gardée
        g.MapPost("/vitrine/mentions", async (HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var formulaire = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var valeurs = DepotEcrans.ChampsMentions.ToDictionary(c => c, c => TexteSaisi.UnParagraphe(formulaire[c].ToString()), StringComparer.Ordinal);
            var code = formulaire["code"].ToString();
            var statut = await depot.VitrineMentionsReglerAsync(ctx.EmpreinteJeton()!, valeurs, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PageMentions}?ok=vitrine_mentions" : $"{PageMentions}?erreur={Cle("vitrinement_", statut)}");
        }).RequireRateLimiting("code");

        // Exclusion d'une officine : retour sur la page d'origine (filtre, page) ; refus : le formulaire reste ouvert, motif gardé
        g.MapPost("/vitrine/exclure", async ([FromForm] Guid? officine, [FromForm] string? motif, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var origine = RetourEcran.Origine(retour, PageOfficines, $"{PageOfficines}?page=1");
            var statut = await depot.VitrineExclureAsync(ctx.EmpreinteJeton()!, officine ?? Guid.Empty, TexteSaisi.UnParagraphe(motif), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{origine}&ok=vitrine_exclue" : $"{origine}&erreur={Cle("vitrineexcl_", statut)}&exclure={officine}&fenetre=exclure");
        }).RequireRateLimiting("code");

        // Levée d'une exclusion : depuis la liste des officines ou celle des exclusions (la page d'origine est rejouée)
        g.MapPost("/vitrine/lever", async ([FromForm] Guid? officine, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var page = retour is not null && retour.StartsWith(PageExclusions + "?", StringComparison.Ordinal) ? PageExclusions : PageOfficines;
            var origine = RetourEcran.Origine(retour, page, $"{page}?page=1");
            var statut = await depot.VitrineLeverAsync(ctx.EmpreinteJeton()!, officine ?? Guid.Empty, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{origine}&ok=vitrine_levee" : $"{origine}&erreur={Cle("vitrinelever_", statut)}&lever={officine}&fenetre=lever");
        }).RequireRateLimiting("code");

        g.MapPost("/vitrine/ferie/ajouter", async ([FromForm] string? jour, [FromForm] string? fr, [FromForm] string? ar, [FromForm] string? en, [FromForm] string? code,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.VitrineFerieAjouterAsync(ctx.EmpreinteJeton()!, VitrineLibelles.Jour(jour), TexteSaisi.UnParagraphe(fr), TexteSaisi.UnParagraphe(ar),
                TexteSaisi.UnParagraphe(en), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PageFeries}?annee={VitrineLibelles.Jour(jour)?.Year}&ok=vitrine_ferie_ajoute" : $"{PageFeries}?erreur={Cle("vitrineferie_", statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/vitrine/ferie/retirer", async ([FromForm] string? jour, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var origine = RetourEcran.Origine(retour, PageFeries, $"{PageFeries}?page=1");
            var statut = await depot.VitrineFerieRetirerAsync(ctx.EmpreinteJeton()!, VitrineLibelles.Jour(jour), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{origine}&ok=vitrine_ferie_retire" : $"{origine}&erreur={Cle("vitrineferie_", statut)}&retirer={Uri.EscapeDataString(jour ?? "")}&fenetre=retirer");
        }).RequireRateLimiting("code");
    }

    /// <summary>Statut de la base → clé du message : propre à l'action, sinon code de confirmation, sinon refus générique.</summary>
    public static string Cle(string prefixe, string? statut) =>
        Messages.Erreurs.ContainsKey(prefixe + statut) ? prefixe + statut : Messages.EstStatutCode(statut) ? statut! : prefixe + "refuse";
}
