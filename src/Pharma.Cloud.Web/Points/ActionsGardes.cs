using System.Globalization;
using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Scripts centraux 063 et 064, pharmacies de garde (lot RSG) :
///   - ÉDITEUR ou RESPONSABLE DE ZONE désigné (le contrôle d'accès laisse passer les deux rôles, la base revérifie : un titulaire non désigné est
///     refusé) : inscrire ou retirer une garde de sa zone, déposer une liste officielle (CSV) ;
///   - ÉDITEUR seulement : désigner ou retirer un responsable de zone, publier ou rejeter une liste déposée ;
///   - TITULAIRE de l'officine (droit « reseaux ») : confirmer une garde de son officine.
/// Contrôles de la base AVANT le code ; code de l'action « garde » (inscription, retrait, confirmation) ou « editeur » (désignation, décision sur
/// une liste) ; jamais un texte saisi renvoyé dans l'adresse. Le dépôt d'une liste ne publie rien et n'exige pas de code.
/// </summary>
public static class ActionsGardes
{
    public const string Page = "/gardes";

    /// <summary>Revue n° 102 : publication d'une liste dont aucune ligne n'est valide.</summary>
    public const string CleAucuneLigneValide = "gardeimport_aucune_valide";

    /// <summary>Dépôt d'une liste officielle : seule route des gardes dont le corps peut dépasser la limite générale de 16 Ko (revue).</summary>
    public const string RouteDepotImport = "/actions/gardes/import/deposer";
    public const long TailleRequeteImportMax = ImportGardesCsv.OctetsMax + 32 * 1024;

    /// <summary>Vues de l'écran des gardes (liste fermée) : tableau de la zone, listes importées, responsables de zone (éditeur).</summary>
    public static readonly string[] Vues = ["tableau", "import", "responsables"];

    /// <summary>Types de garde (liste fermée, identique à la base).</summary>
    public static readonly (string Cle, string Libelle)[] Types = [("nuit", "Nuit"), ("week_end", "Week-end"), ("ferie", "Jour férié")];

    /// <summary>Zones d'une garde (liste fermée, identique à la base).</summary>
    public static readonly (string Cle, string Libelle)[] Zones = [("commune", "Commune de la pharmacie"), ("wilaya", "Wilaya de la pharmacie")];

    public static string LibelleType(string? cle) => Types.FirstOrDefault(t => t.Cle == cle).Libelle ?? cle ?? "";

    public static void Mapper(RouteGroupBuilder g)
    {
        // Inscription d'une garde par le responsable de la zone (ou l'éditeur) : heure d'Algérie, contrôles de la base avant le code
        g.MapPost("/gardes/ajouter", async ([FromForm] string? pharmacie, [FromForm] string? zone, [FromForm] string? type, [FromForm] string? debut,
            [FromForm] string? fin, [FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var statut = await depot.GardeAjouterAsync(ctx.EmpreinteJeton()!, pharmacie?.Trim(), zone, type, Horodatage(debut), Horodatage(fin),
                codes.EmpreinteAction(ActionsCode.Garde, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{Page}?ok=garde_ajoutee" : $"{Page}?erreur={Cle("garde_", statut)}");
        }).RequireRateLimiting("code");

        // Revue n° 65 : retour sur la page d'origine (vue, dates, type, page) gardée par le champ « retour » du formulaire
        g.MapPost("/gardes/retirer", async ([FromForm] string? garde, [FromForm] string? code, [FromForm] string? retour, HttpContext ctx, DepotEcrans depot,
            CodesSecondFacteur codes) =>
        {
            var origine = RetourEcran.Origine(retour, Page, $"{Page}?vue=tableau");
            if (!long.TryParse(garde, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return Results.Redirect($"{origine}&erreur=garde_inconnue");
            var statut = await depot.GardeRetirerAsync(ctx.EmpreinteJeton()!, id, codes.EmpreinteAction(ActionsCode.Garde, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{origine}&ok=garde_retiree" : $"{origine}&erreur={Cle("garde_", statut)}&retirer={id}");
        }).RequireRateLimiting("code");

        // Désignation des responsables de zone : éditeur seulement
        g.MapPost("/gardes/responsables/designer", async ([FromForm] string? identifiant, [FromForm] string? zone, [FromForm] string? code, HttpContext ctx,
            DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.GardeDesignerAsync(ctx.EmpreinteJeton()!, identifiant?.Trim(), zone?.Trim(), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{Page}?vue=responsables&ok=gardesresp_designe" : $"{Page}?vue=responsables&erreur={ActionsReseauEditeur.Cle("gardesresp_", statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/gardes/responsables/retirer", async ([FromForm] string? responsable, [FromForm] string? code, [FromForm] string? retour, HttpContext ctx,
            DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var origine = RetourEcran.Origine(retour, Page, $"{Page}?vue=responsables");
            if (!long.TryParse(responsable, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return Results.Redirect($"{origine}&erreur=gardesresp_inconnu");
            var statut = await depot.GardeRetirerResponsableAsync(ctx.EmpreinteJeton()!, id, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{origine}&ok=gardesresp_retire"
                : $"{origine}&erreur={ActionsReseauEditeur.Cle("gardesresp_", statut)}&retirer={id}");
        }).RequireRateLimiting("code");

        // Dépôt d'une liste officielle (CSV) : lecture ici (forme, séparateur, BOM, 2 000 lignes), jugement de chaque ligne par la base ; rien
        // n'est publié ; l'éditeur décide ensuite (publier ou rejeter, avec code)
        g.MapPost("/gardes/import/deposer", async (IFormFile? fichier, [FromForm] string? organisme, HttpContext ctx, DepotEcrans depot) =>
        {
            const string retour = $"{Page}?vue=import";
            if (fichier is null || fichier.Length == 0) return Results.Redirect($"{retour}&erreur=gardeimport_vide");
            if (fichier.Length > ImportGardesCsv.OctetsMax) return Results.Redirect($"{retour}&erreur=gardeimport_taille");
            byte[] contenu;
            await using (var flux = fichier.OpenReadStream())
            using (var memoire = new MemoryStream())
            {
                await flux.CopyToAsync(memoire, ctx.RequestAborted);
                contenu = memoire.ToArray();
            }
            var lecture = ImportGardesCsv.Lire(contenu);
            if (lecture.Refus is { } refus) return Results.Redirect($"{retour}&erreur=gardeimport_{refus}");
            var nom = Path.GetFileName(fichier.FileName);
            var (statut, lot, _, _) = await depot.GardeImportDeposerAsync(ctx.EmpreinteJeton()!, organisme?.Trim(), nom, ImportGardesCsv.Json(lecture.Lignes), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" && lot is { } id ? $"{retour}&lot={id}&ok=gardeimport_depose"
                : $"{retour}&erreur={ActionsReseauEditeur.Cle("gardeimport_", statut)}");
        }).RequireRateLimiting("code");

        // Décision sur une liste déposée : éditeur seulement
        g.MapPost("/gardes/import/publier", async ([FromForm] string? lot, [FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            if (!long.TryParse(lot, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return Results.Redirect($"{Page}?vue=import&erreur=gardeimport_inconnu");
            var (statut, _, _) = await depot.GardeImportPublierAsync(ctx.EmpreinteJeton()!, id, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            // Revue n° 102 : « vide » à la publication = aucune ligne valide (et non un fichier vide, clé du dépôt)
            return Results.Redirect(statut == "ok" ? $"{Page}?vue=import&lot={id}&ok=gardeimport_publie"
                : $"{Page}?vue=import&lot={id}&erreur={(statut == "vide" ? CleAucuneLigneValide : ActionsReseauEditeur.Cle("gardeimport_", statut))}");
        }).RequireRateLimiting("code");

        g.MapPost("/gardes/import/rejeter", async ([FromForm] string? lot, [FromForm] string? motif, [FromForm] string? code, HttpContext ctx, DepotEcrans depot,
            CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            if (!long.TryParse(lot, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return Results.Redirect($"{Page}?vue=import&erreur=gardeimport_inconnu");
            var statut = await depot.GardeImportRejeterAsync(ctx.EmpreinteJeton()!, id, TexteSaisi.UnParagraphe(motif), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{Page}?vue=import&lot={id}&ok=gardeimport_rejete"
                : $"{Page}?vue=import&lot={id}&erreur={ActionsReseauEditeur.Cle("gardeimport_", statut)}");
        }).RequireRateLimiting("code");

        // Confirmation d'une garde par le titulaire de l'officine (droit « reseaux », revérifié par la base)
        g.MapPost("/mes-officines/{officine:guid}/garde-confirmer", async (Guid officine, [FromForm] string? garde, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            var page = $"/mes-officines/{officine}/gardes";
            var origine = RetourEcran.Origine(retour, page, $"{page}?page=1");   // revue n° 65 : page d'origine gardée
            if (!long.TryParse(garde, NumberStyles.None, CultureInfo.InvariantCulture, out var id)) return Results.Redirect($"{origine}&erreur=gardeconf_inconnue");
            var statut = await depot.TitulaireGardeConfirmerAsync(ctx.EmpreinteJeton()!, officine, id, codes.EmpreinteAction(ActionsCode.Garde, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{origine}&ok=gardeconf_ok" : $"{origine}&erreur={ActionsReseauEditeur.Cle("gardeconf_", statut)}&confirmer={id}");
        }).RequireRateLimiting("code");
    }

    /// <summary>Date et heure d'un champ « datetime-local » (AAAA-MM-JJTHH:MM), sans fuseau : heure d'Algérie ; null si illisible (la base refuse la période).</summary>
    public static DateTime? Horodatage(string? texte) =>
        DateTime.TryParseExact(texte?.Trim(), ["yyyy-MM-ddTHH:mm", "yyyy-MM-dd HH:mm", "yyyy-MM-ddTHH:mm:ss"], CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;

    /// <summary>Statut de la base → clé du message : propre à l'écran, sinon code de confirmation, sinon refus générique.</summary>
    public static string Cle(string prefixe, string? statut) => ActionsReseauEditeur.Cle(prefixe, statut);

    /// <summary>Vue demandée : une de la liste fermée, « responsables » réservée à l'éditeur ; sinon le tableau.</summary>
    public static string Vue(string? demandee, bool editeur) =>
        demandee is "import" ? "import" : demandee is "responsables" && editeur ? "responsables" : "tableau";
}
