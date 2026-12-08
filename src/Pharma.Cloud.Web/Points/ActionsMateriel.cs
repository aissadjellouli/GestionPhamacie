using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Service matériel, lot 1 (script central 102), ÉDITEUR seulement (le contrôle d'accès renvoie le titulaire vers « accès refusé », la base revérifie
/// le rôle) : fournisseurs et leurs notes de suivi, catalogue du matériel, formules et leurs lignes. Code de confirmation (action « editeur ») pour
/// créer ou modifier un fournisseur, un article, une formule ou une ligne ; pas de code pour une note de suivi. Les contrôles de forme sont faits par
/// la base AVANT le code ; jamais un texte saisi renvoyé dans l'adresse (la saisie refusée revient du serveur, SaisiesGardees).
/// </summary>
public static class ActionsMateriel
{
    public static void Mapper(RouteGroupBuilder g)
    {
        // Fournisseur : création (sans n°) ou modification ; wilayas couvertes en liste à choix multiple
        g.MapPost("/materiel/fournisseurs/enregistrer", async ([FromForm] long? fournisseur, [FromForm(Name = "raison_sociale")] string? raison,
            [FromForm(Name = "contact_nom")] string? contactNom, [FromForm(Name = "contact_fonction")] string? contactFonction,
            [FromForm(Name = "contact_telephone")] string? contactTelephone, [FromForm(Name = "contact_email")] string? contactEmail, [FromForm] string? delai,
            [FromForm] string? montage, [FromForm(Name = "mode_vente")] string? mode, [FromForm] string? statut, [FromForm] string? code,
            [FromForm] int? page, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            // Délai vide : non renseigné ; délai illisible : valeur hors bornes, refusée par la base (« delai »)
            // Liste à choix multiple : plusieurs valeurs du même champ, lues dans le formulaire
            var wilayas = (await ctx.Request.ReadFormAsync(ctx.RequestAborted))["wilayas"].Where(w => !string.IsNullOrEmpty(w)).Select(w => w!).ToArray();
            int? jours = string.IsNullOrWhiteSpace(delai) ? null : MaterielLibelles.EntierSaisi(delai) ?? -1;
            var (resultat, id) = await depot.MaterielFournisseurEnregistrerAsync(ctx.EmpreinteJeton()!, fournisseur, raison, contactNom, contactFonction, contactTelephone,
                contactEmail, jours, montage == "oui", mode, statut, wilayas, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            var origine = fournisseur is { } f ? $"{MaterielLibelles.PageFournisseurs}?fournisseur={f}&page={Page(page)}" : $"{MaterielLibelles.PageFournisseurs}?action=creer";
            return Results.Redirect(resultat == "ok"
                ? $"{MaterielLibelles.PageFournisseurs}?fournisseur={id}&page={Page(page)}&ok={(fournisseur is null ? "matfourn_cree" : "matfourn_modifie")}"
                : $"{origine}&erreur={Cle("matfourn_", resultat)}");
        }).RequireRateLimiting("code");

        // Note de suivi : ajout seul, sans code de confirmation
        g.MapPost("/materiel/fournisseurs/noter", async ([FromForm] long? fournisseur, [FromForm] string? texte, [FromForm] int? page, HttpContext ctx, DepotEcrans depot) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.MaterielFournisseurNoterAsync(ctx.EmpreinteJeton()!, fournisseur ?? 0, TexteSaisi.UnParagraphe(texte), ctx.RequestAborted);
            var origine = $"{MaterielLibelles.PageFournisseurs}?fournisseur={fournisseur ?? 0}&page={Page(page)}&action=notes";
            return Results.Redirect(statut == "ok" ? $"{origine}&ok=matnote_ajoutee" : $"{origine}&erreur={Cle("matnote_", statut)}");
        }).RequireRateLimiting("code");

        // Article du catalogue : un montant, une durée ou une date illisible part en « null », refusé par la base avec le statut du champ
        g.MapPost("/materiel/catalogue/enregistrer", async ([FromForm] long? article, [FromForm(Name = "type_materiel")] string? type, [FromForm] string? marque,
            [FromForm] string? modele, [FromForm(Name = "fournisseur")] long? fournisseur, [FromForm(Name = "prix_achat")] string? prixAchat,
            [FromForm(Name = "marge_type")] string? margeType, [FromForm(Name = "marge_valeur")] string? margeValeur, [FromForm(Name = "garantie_mois")] string? garantie,
            [FromForm(Name = "essaye_le")] string? essayeLe, [FromForm] string? actif, [FromForm] string? code, [FromForm] string? retour,
            [FromForm(Name = "modele_ref")] string? modeleRef, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var origine = SansChoix(RetourEcran.Origine(retour, MaterielLibelles.PageCatalogue, $"{MaterielLibelles.PageCatalogue}?page=1"));
            // Refus : la fiche revient sur le même type, pour que la liste des modèles corresponde à la saisie gardée
            var refus = $"{origine}{(article is { } a ? $"&article={a}" : "&action=creer")}"
                + (MaterielLibelles.Parmi(MaterielLibelles.Types, type) is { } t ? $"&type_article={t}" : "");
            // Modèle choisi dans la liste du référentiel (script 104) : marque et modèle repris du référentiel ; « autre » : marque et modèle saisis,
            // ajoutés au référentiel par la base s'ils y manquent
            if (long.TryParse(modeleRef, System.Globalization.NumberStyles.None, System.Globalization.CultureInfo.InvariantCulture, out var idModele))
            {
                var liste = await depot.MatRefModelesAsync(ctx.EmpreinteJeton()!, type, ctx.RequestAborted);
                var choisi = liste.Lignes.FirstOrDefault(l => liste.Valeur(l, "id") is long v && v == idModele);
                if (choisi is null) return Results.Redirect($"{refus}&erreur=matarticle_reference");
                marque = liste.Valeur(choisi, "marque") as string;
                modele = liste.Valeur(choisi, "modele") as string;
            }
            // Date d'essai vide : pas encore essayé ; date illisible : date future impossible, refusée par la base (« essai »)
            DateOnly? essai = string.IsNullOrWhiteSpace(essayeLe) ? null : FiltreListe.Jour(essayeLe) ?? DateOnly.MaxValue;
            var (resultat, id) = await depot.MaterielArticleEnregistrerAsync(ctx.EmpreinteJeton()!, article, type, marque, modele, fournisseur,
                MaterielLibelles.MontantSaisi(prixAchat), margeType, MaterielLibelles.MontantSaisi(margeValeur), MaterielLibelles.EntierSaisi(garantie), essai,
                actif == "oui", codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(resultat == "ok"
                ? $"{origine}&article={id}&ok={(article is null ? "matarticle_cree" : "matarticle_modifie")}"
                : $"{refus}&erreur={Cle("matarticle_", resultat)}");
        }).RequireRateLimiting("code");

        // Formule : type, libellé, proposée ou non
        g.MapPost("/materiel/formules/enregistrer", async ([FromForm] long? formule, [FromForm(Name = "type_formule")] string? type, [FromForm] string? libelle,
            [FromForm] string? active, [FromForm] string? code, [FromForm] int? page, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var (resultat, id) = await depot.MaterielFormuleEnregistrerAsync(ctx.EmpreinteJeton()!, formule, type, libelle, active == "oui",
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            var origine = formule is { } f ? $"{MaterielLibelles.PageFormules}?formule={f}&page={Page(page)}" : $"{MaterielLibelles.PageFormules}?action=creer";
            return Results.Redirect(resultat == "ok"
                ? $"{MaterielLibelles.PageFormules}?formule={id}&page={Page(page)}{(formule is null ? "&action=composition" : "")}&ok={(formule is null ? "matformule_creee" : "matformule_modifiee")}"
                : $"{origine}&erreur={Cle("matformule_", resultat)}");
        }).RequireRateLimiting("code");

        // Ligne d'une formule : quantité de 1 à 20 (ajout ou remplacement), 0 = retirer
        g.MapPost("/materiel/formules/ligne", async ([FromForm] long? formule, [FromForm] long? article, [FromForm] string? quantite, [FromForm] string? code,
            [FromForm] int? page, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var n = MaterielLibelles.EntierSaisi(quantite);
            var statut = await depot.MaterielFormuleLigneAsync(ctx.EmpreinteJeton()!, formule ?? 0, article ?? 0, n, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            var origine = $"{MaterielLibelles.PageFormules}?formule={formule ?? 0}&page={Page(page)}&action=composition";
            return Results.Redirect(statut == "ok" ? $"{origine}&ok={(n == 0 ? "matligne_retiree" : "matligne_enregistree")}" : $"{origine}&erreur={Cle("matligne_", statut)}");
        }).RequireRateLimiting("code");
    }

    /// <summary>Adresse du catalogue sans l'article choisi ni l'action (filtres et page gardés) ; toujours au moins un paramètre.</summary>
    public static string SansChoix(string adresse)
    {
        var morceaux = adresse.Split('?', 2);
        var gardes = morceaux.Length < 2 ? [] : morceaux[1].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.StartsWith("article=", StringComparison.Ordinal) && !x.StartsWith("action=", StringComparison.Ordinal)
                && !x.StartsWith("type_article=", StringComparison.Ordinal)).ToArray();
        return morceaux[0] + "?" + (gardes.Length == 0 ? "page=1" : string.Join("&", gardes));
    }

    private static int Page(int? page) => Math.Clamp(page ?? 1, 1, 10_000);

    /// <summary>Statut de la base → clé du message : propre à l'action, sinon code de confirmation, sinon refus générique.</summary>
    public static string Cle(string prefixe, string? statut) =>
        Messages.Erreurs.ContainsKey(prefixe + statut) ? prefixe + statut : Messages.EstStatutCode(statut) ? statut! : prefixe + "refuse";
}
