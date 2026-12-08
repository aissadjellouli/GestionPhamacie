using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Service matériel, lot 3 (script central 105), ÉDITEUR seulement : parc installé et garanties. Code de confirmation (action « editeur ») pour toute
/// écriture. Les contrôles de forme sont faits par la base AVANT le code ; une valeur illisible part en « null » ou hors bornes et la base la refuse
/// avec le statut du champ. Retour sur la page d'origine (filtres, matériel et rubrique gardés, RetourEcran) ; jamais un texte saisi renvoyé dans
/// l'adresse (la saisie refusée revient du serveur, SaisiesGardees).
/// </summary>
public static class ActionsMaterielParc
{
    private const string Page = MaterielLibelles.PageParc;

    public static void Mapper(RouteGroupBuilder g)
    {
        // Création (parc absent) ou modification d'un matériel posé ; commande et article d'origine en champs cachés quand il vient d'une commande
        g.MapPost("/materiel/parc/enregistrer", async ([FromForm] long? parc, [FromForm] string? officine, [FromForm] string? emplacement,
            [FromForm] long? modele, [FromForm(Name = "numero_serie")] string? serie, [FromForm(Name = "pose_le")] string? poseLe, [FromForm] string? garant,
            [FromForm(Name = "garantie_pharmacien")] string? garantiePharmacien, [FromForm] long? fournisseur,
            [FromForm(Name = "garantie_fournisseur")] string? garantieFournisseur, [FromForm] long? article, [FromForm] long? commande,
            [FromForm] string? code, [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var (statut, id) = await depot.MatParcEnregistrerAsync(ctx.EmpreinteJeton()!, parc, Guid.TryParse(officine, out var o) ? o : null, emplacement,
                modele, serie, FiltreListe.Jour(poseLe), garant, Mois(garantiePharmacien), fournisseur, Mois(garantieFournisseur), article, commande,
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            if (statut != "ok") return Results.Redirect($"{Origine(retour, $"{Page}?action=creer")}&erreur={ActionsMateriel.Cle("matparc_", statut)}");
            return Results.Redirect(parc is null
                ? $"{SansChoix(Origine(retour, Page + "?page=1"))}&parc={id}&action=service&ok=matparc_cree"
                : $"{SansChoix(Origine(retour, Page + "?page=1"))}&parc={id}&action=fiche&ok=matparc_modifie");
        }).RequireRateLimiting("code");

        // Fiche de mise en service : essais cochés (liste fermée), accord du pharmacien coché
        g.MapPost("/materiel/parc/service", async ([FromForm] long? parc, [FromForm(Name = "service_le")] string? le, [FromForm] string? technicien,
            [FromForm] string? accord, [FromForm] string? note, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            // Essais cochés : plusieurs valeurs du même champ, lues dans le formulaire (un tableau ne se lie pas en paramètre)
            var essais = (await ctx.Request.ReadFormAsync(ctx.RequestAborted))["essais"].Where(e => !string.IsNullOrEmpty(e)).Select(e => e!).ToArray();
            var statut = await depot.MatParcServiceAsync(ctx.EmpreinteJeton()!, parc ?? 0, FiltreListe.Jour(le), technicien, essais, accord == "oui",
                TexteSaisi.UnParagraphe(note), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, parc, "service", statut, "matparcservice_", "matparcservice_enregistree");
        }).RequireRateLimiting("code");

        // État : en service, en panne, retiré (date de retrait obligatoire, définitif)
        g.MapPost("/materiel/parc/etat", async ([FromForm] long? parc, [FromForm(Name = "etat_parc")] string? etat, [FromForm(Name = "retire_le")] string? retireLe,
            [FromForm] string? code, [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MatParcEtatAsync(ctx.EmpreinteJeton()!, parc ?? 0, string.IsNullOrWhiteSpace(etat) ? null : etat, FiltreListe.Jour(retireLe),
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, parc, "etat", statut, "matparcetat_", "matparcetat_change");
        }).RequireRateLimiting("code");
    }

    /// <summary>Durée saisie en mois ; illisible : hors bornes, refusée par la base (« garantie »).</summary>
    private static int? Mois(string? texte) => MaterielLibelles.EntierSaisi(texte) ?? -1;

    private static string Origine(string? retour, string defaut) => RetourEcran.Origine(retour, Page, defaut);

    private static IResult Fin(string? retour, long? parc, string rubrique, string statut, string prefixe, string cleOk)
    {
        var origine = Origine(retour, $"{Page}?parc={parc ?? 0}&action={rubrique}");
        return Results.Redirect(statut == "ok"
            ? $"{SansChoix(origine)}&parc={parc ?? 0}&action={rubrique}&ok={cleOk}"
            : $"{origine}&erreur={ActionsMateriel.Cle(prefixe, statut)}");
    }

    /// <summary>Adresse sans le matériel, la rubrique ni la ligne de commande choisis (filtres et page gardés) ; toujours au moins un paramètre.</summary>
    public static string SansChoix(string adresse)
    {
        var morceaux = adresse.Split('?', 2);
        var gardes = morceaux.Length < 2 ? [] : morceaux[1].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.StartsWith("parc=", StringComparison.Ordinal) && !x.StartsWith("action=", StringComparison.Ordinal)
                        && !x.StartsWith("commande=", StringComparison.Ordinal) && !x.StartsWith("article=", StringComparison.Ordinal)
                        && !x.StartsWith("officine_texte=", StringComparison.Ordinal) && !x.StartsWith("type_pose=", StringComparison.Ordinal)).ToArray();
        return morceaux[0] + "?" + (gardes.Length == 0 ? "page=1" : string.Join("&", gardes));
    }
}
