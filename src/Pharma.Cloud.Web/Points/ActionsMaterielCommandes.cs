using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Service matériel, lot 2 (script central 103), ÉDITEUR seulement : devis et commandes de matériel des officines. Code de confirmation (action
/// « editeur ») pour toute écriture. Les contrôles de forme sont faits par la base AVANT le code ; une valeur illisible part en « null » ou hors
/// bornes et la base la refuse avec le statut du champ. Retour sur la page d'origine (filtres, commande et rubrique gardés, RetourEcran) ; jamais un
/// texte saisi renvoyé dans l'adresse (la saisie refusée revient du serveur, SaisiesGardees).
/// </summary>
public static class ActionsMaterielCommandes
{
    private const string Page = MaterielLibelles.PageCommandes;

    public static void Mapper(RouteGroupBuilder g)
    {
        // Création d'un devis : officine choisie dans la liste proposée, mode de vente, date de validité
        g.MapPost("/materiel/commandes/creer", async ([FromForm] string? officine, [FromForm(Name = "mode_vente")] string? mode,
            [FromForm(Name = "valide_jusqu_au")] string? validite, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var (statut, id) = await depot.MatCommandeCreerAsync(ctx.EmpreinteJeton()!, Guid.TryParse(officine, out var o) ? o : null, mode,
                FiltreListe.Jour(validite), codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            var origine = Origine(retour, $"{Page}?action=creer");
            return Results.Redirect(statut == "ok"
                ? $"{SansChoix(origine)}&commande={id}&action=lignes&ok=matcmd_cree"
                : $"{origine}&erreur={ActionsMateriel.Cle("matcmd_", statut)}");
        }).RequireRateLimiting("code");

        // Mode de vente et validité d'un devis pas encore accepté
        g.MapPost("/materiel/commandes/entete", async ([FromForm] long? commande, [FromForm(Name = "mode_vente")] string? mode,
            [FromForm(Name = "valide_jusqu_au")] string? validite, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MatCommandeEnteteAsync(ctx.EmpreinteJeton()!, commande ?? 0, mode, FiltreListe.Jour(validite),
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, commande, "devis", statut, "matcmd_", "matcmd_modifie");
        }).RequireRateLimiting("code");

        // Ligne d'un devis : quantité (0 = retirer) ; marge facultative (type et valeur ensemble), sinon celle du catalogue à l'ajout
        g.MapPost("/materiel/commandes/ligne", async ([FromForm] long? commande, [FromForm] long? article, [FromForm] string? quantite,
            [FromForm(Name = "marge_type")] string? margeType, [FromForm(Name = "marge_valeur")] string? margeValeur, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var n = MaterielLibelles.EntierSaisi(quantite);
            // Marge laissée vide : null pour les deux ; une valeur illisible avec un type part en null, refusée (« marge »)
            var type = string.IsNullOrWhiteSpace(margeType) ? null : margeType;
            var valeur = string.IsNullOrWhiteSpace(margeValeur) ? null : MaterielLibelles.MontantSaisi(margeValeur) ?? (type is null ? -1m : null);
            var statut = await depot.MatCommandeLigneAsync(ctx.EmpreinteJeton()!, commande ?? 0, article ?? 0, n, type, valeur,
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, commande, "lignes", statut, "matcmdligne_", n == 0 ? "matcmdligne_retiree" : "matcmdligne_enregistree");
        }).RequireRateLimiting("code");

        // Formule dépliée dans un devis : une ligne par article
        g.MapPost("/materiel/commandes/formule", async ([FromForm] long? commande, [FromForm] long? formule, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MatCommandeFormuleAsync(ctx.EmpreinteJeton()!, commande ?? 0, formule ?? 0, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, commande, "lignes", statut, "matcmdformule_", "matcmdformule_ajoutee");
        }).RequireRateLimiting("code");

        // Installation : qui monte, date prévue (facultative ; illisible : refusée)
        g.MapPost("/materiel/commandes/installation", async ([FromForm] long? commande, [FromForm] string? monteur, [FromForm(Name = "prevue_le")] string? prevueLe,
            [FromForm] string? code, [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            DateOnly? prevue = string.IsNullOrWhiteSpace(prevueLe) ? null : FiltreListe.Jour(prevueLe) ?? DateOnly.MaxValue;
            var statut = await depot.MatCommandeInstallationAsync(ctx.EmpreinteJeton()!, commande ?? 0, monteur, prevue, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, commande, "installation", statut, "matcmdinstall_", "matcmdinstall_enregistree");
        }).RequireRateLimiting("code");

        // Étape suivante (ordre strict), avec sa date ; mode de règlement pour « paye »
        g.MapPost("/materiel/commandes/avancer", async ([FromForm] long? commande, [FromForm] string? etape, [FromForm(Name = "date_etape")] string? date,
            [FromForm] string? reglement, [FromForm] string? code, [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MatCommandeAvancerAsync(ctx.EmpreinteJeton()!, commande ?? 0, etape, FiltreListe.Jour(date),
                string.IsNullOrWhiteSpace(reglement) ? null : reglement, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, commande, "etapes", statut, "matcmdetape_", "matcmdetape_franchie");
        }).RequireRateLimiting("code");

        // Annulation avant la livraison, avec son motif
        g.MapPost("/materiel/commandes/annuler", async ([FromForm] long? commande, [FromForm] string? motif, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MatCommandeAnnulerAsync(ctx.EmpreinteJeton()!, commande ?? 0, TexteSaisi.UnParagraphe(motif),
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, commande, statut == "ok" ? "devis" : "annuler", statut, "matcmdannul_", "matcmdannul_annulee");
        }).RequireRateLimiting("code");

        // Pièce suivie : ajout (sans n° de pièce) ou correction
        g.MapPost("/materiel/commandes/piece", async ([FromForm] long? commande, [FromForm] long? piece, [FromForm(Name = "type_piece")] string? type,
            [FromForm] string? numero, [FromForm(Name = "date_piece")] string? date, [FromForm] string? montant, [FromForm(Name = "etat_piece")] string? etat,
            [FromForm] string? code, [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MatCommandePieceAsync(ctx.EmpreinteJeton()!, commande ?? 0, piece, type, numero, FiltreListe.Jour(date),
                MaterielLibelles.MontantSaisi(montant), string.IsNullOrWhiteSpace(etat) ? null : etat, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Fin(retour, commande, "pieces", statut, "matcmdpiece_", "matcmdpiece_enregistree");
        }).RequireRateLimiting("code");
    }

    /// <summary>Page d'origine (champ caché « retour » de ChampCode), sinon la liste.</summary>
    private static string Origine(string? retour, string defaut) => RetourEcran.Origine(retour, Page, defaut);

    /// <summary>Redirection après une action sur une commande : réussite vers la rubrique de la commande, refus vers la page d'origine.</summary>
    private static IResult Fin(string? retour, long? commande, string rubrique, string statut, string prefixe, string cleOk)
    {
        var fiche = $"{Page}?commande={commande ?? 0}&action={rubrique}";
        var origine = Origine(retour, fiche);
        return Results.Redirect(statut == "ok"
            ? $"{SansChoix(origine)}&commande={commande ?? 0}&action={rubrique}&ok={cleOk}"
            : $"{origine}&erreur={ActionsMateriel.Cle(prefixe, statut)}");
    }

    /// <summary>Adresse sans la commande, la rubrique ni la pièce choisies (filtres et page gardés) ; toujours au moins un paramètre.</summary>
    public static string SansChoix(string adresse)
    {
        var morceaux = adresse.Split('?', 2);
        var gardes = morceaux.Length < 2 ? [] : morceaux[1].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.StartsWith("commande=", StringComparison.Ordinal) && !x.StartsWith("action=", StringComparison.Ordinal)
                        && !x.StartsWith("piece=", StringComparison.Ordinal) && !x.StartsWith("officine_texte=", StringComparison.Ordinal)).ToArray();
        return morceaux[0] + "?" + (gardes.Length == 0 ? "page=1" : string.Join("&", gardes));
    }
}
