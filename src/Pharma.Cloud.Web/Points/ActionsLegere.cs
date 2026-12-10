using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Version légère, étape 1, sous-lot 1b (scripts centraux 110 et 111), ÉDITEUR seulement (le contrôle d'accès renvoie les autres rôles vers
/// « accès refusé », la base revérifie le rôle) : création d'une officine légère et du compte de son titulaire, fiche, état, interrupteurs (par
/// officine et généraux), n° d'agrément d'une officine (légère ou équipée). Code de confirmation réservé à l'action « legere » (« editeur » pour
/// l'agrément, qui vaut pour toute officine), motif obligatoire, contrôles de forme faits par la base AVANT le code. Jamais un texte saisi dans
/// l'adresse : la saisie refusée revient du serveur (SaisiesGardees). Mot de passe provisoire du titulaire : tiré ici, empreinte BCrypt seule en
/// base, montré UNE fois à l'éditeur (même page que « Comptes »), jamais envoyé par e-mail.
/// </summary>
public static class ActionsLegere
{
    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/legeres/creer", async (HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes, ComptesAffiches affiches, ChoixEnvoiCodes choix,
            Pharma.Shared.IEnvoiSmsMotDePasse sms, ReglagesEcrans reglages) =>
        {
            if (ctx.Session() is not { Editeur: true } session) return Results.Redirect("/acces-refuse");
            var f = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var wilaya = LegereLibelles.Wilaya(f["wilaya"].ToString());
            var saisie = new NouvelleLegere(TexteSaisi.UnParagraphe(f["motif"].ToString()), f["agrement"].ToString(), f["rappel"].ToString() == "oui",
                f["nom"].ToString(), TexteSaisi.UnParagraphe(f["adresse"].ToString()), f["telephone"].ToString(), wilaya, LegereLibelles.Commune(f["commune"].ToString()),
                f["identifiant"].ToString(), f["nom_titulaire"].ToString(), f["telephone_titulaire"].ToString(), f["email_titulaire"].ToString());
            var provisoire = Pharma.Shared.ComptesDistants.MotDePasseProvisoire();
            // Sous-lot 1f : création depuis une première demande reçue (la demande est close dans la même transaction)
            var demande = Guid.TryParseExact(f["demande"].ToString(), "D", out var dm) ? dm : (Guid?)null;
            var empreinteCode = codes.EmpreinteAction(ActionsCode.Legere, f["code"].ToString());
            var empreinteMdp = BCrypt.Net.BCrypt.HashPassword(provisoire, Pharma.Shared.ComptesDistants.CoutBcrypt);
            var (statut, officine, compte) = demande is { } dmd
                ? await depot.DemandeCreerAsync(ctx.EmpreinteJeton()!, empreinteCode, dmd, saisie, empreinteMdp, ctx.RequestAborted)
                : await depot.LegereCreerAsync(ctx.EmpreinteJeton()!, empreinteCode, saisie, empreinteMdp, ctx.RequestAborted);
            if (statut != "ok" || officine is not { } off || compte is not { } cpt)
                return Results.Redirect($"{LegereLibelles.PageNouvelle}?{(wilaya is null ? "" : $"wilaya={wilaya}&")}{(demande is null ? "" : $"demande={demande}&")}erreur={Cle(statut)}");
            // Mêmes normalisations que la base (identifiant en minuscules, téléphone sans espace, champs rognés)
            var l = Pharma.Shared.ImportComptesCsv.Normaliser(0, "titulaire", f["identifiant"].ToString(), f["nom_titulaire"].ToString(), saisie.EmailTitulaire,
                saisie.TelephoneTitulaire);
            var transmis = await ActionsImportComptes.TransmettreAsync(ctx, depot, choix, sms, reglages,
                [new Pharma.Shared.CompteATransmettre(cpt, l.Identifiant, l.Role, l.Email, l.Telephone, provisoire)],
                f[ActionsImportComptes.CaseIdentifiant].ToString() == "1", remise: false);
            return Results.Redirect($"/comptes/mot-de-passe-affiche?compte={cpt}&ref={affiches.Garder(session.Id, "creation", transmis)}&cree=1&legere={off}");
        }).RequireRateLimiting("code");

        g.MapPost("/legeres/fiche", async ([FromForm] Guid? officine, [FromForm] string? motif, [FromForm] string? nom, [FromForm] string? adresse,
            [FromForm] string? telephone, [FromForm] string? wilaya, [FromForm] string? commune, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes, ChoixEnvoiCodes choixEnvoi, ReglagesEcrans reglages) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var id = officine ?? Guid.Empty;
            var statut = await depot.LegereModifierAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Legere, code), id, TexteSaisi.UnParagraphe(motif), nom,
                TexteSaisi.UnParagraphe(adresse), telephone, LegereLibelles.Wilaya(wilaya), LegereLibelles.Commune(commune), ctx.RequestAborted);
            // Refus : la rubrique revient sur la wilaya saisie, pour que la liste des communes corresponde à la saisie gardée
            var avis = statut == "ok" ? await AvisLegere.EnvoyerAsync(ctx, depot, choixEnvoi, reglages, id,
                (n, a) => AvisLegere.Fiche(n, a, TexteSaisi.UnParagraphe(motif) ?? "")) : null;
            return Resultat(retour, id, statut, LegereLibelles.Wilaya(wilaya) is { } w ? $"modifier&wilaya_fiche={w}" : "modifier", "legere_fiche_modifiee", avis);
        }).RequireRateLimiting("code");

        g.MapPost("/legeres/etat", async ([FromForm] Guid? officine, [FromForm] string? etat, [FromForm] string? motif, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes, ChoixEnvoiCodes choixEnvoi, ReglagesEcrans reglages) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var id = officine ?? Guid.Empty;
            var statut = await depot.LegereEtatAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Legere, code), id,
                LegereLibelles.Parmi(LegereLibelles.Etats, etat), TexteSaisi.UnParagraphe(motif), ctx.RequestAborted);
            var avis = statut == "ok" && LegereLibelles.Parmi(LegereLibelles.Etats, etat) is { } e
                ? await AvisLegere.EnvoyerAsync(ctx, depot, choixEnvoi, reglages, id, (n, a) => AvisLegere.Etat(n, a, e, TexteSaisi.UnParagraphe(motif) ?? ""))
                : null;
            return Resultat(retour, id, statut, "etat", "legere_etat_change", avis);
        }).RequireRateLimiting("code");

        // Interrupteur d'un service : celui d'une officine (champ « officine ») ou le général (sans officine, écran « Services de la version légère »)
        g.MapPost("/legeres/service", async ([FromForm] Guid? officine, [FromForm] string? service, [FromForm] string? choix, [FromForm] string? motif,
            [FromForm] string? code, [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes, ChoixEnvoiCodes choixEnvoi,
            ReglagesEcrans reglages) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.LegereServiceReglerAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Legere, code), officine, service,
                LegereLibelles.Ouvert(choix), TexteSaisi.UnParagraphe(motif), ctx.RequestAborted);
            var avis = statut == "ok" && LegereLibelles.Service(service) is { } sv && LegereLibelles.Ouvert(choix) is { } ouvert
                ? await AvisLegere.EnvoyerAsync(ctx, depot, choixEnvoi, reglages, officine, (n, a) => officine is null
                    ? AvisLegere.General(n, a, sv, ouvert, TexteSaisi.UnParagraphe(motif) ?? "")
                    : AvisLegere.Service(n, a, sv, ouvert, TexteSaisi.UnParagraphe(motif) ?? ""))
                : null;
            if (officine is { } id) return Resultat(retour, id, statut, "services", "legere_service_regle", avis);
            return Results.Redirect(statut == "ok" ? $"{LegereLibelles.PageServices}?ok=legere_service_regle{AvisParametre(avis)}"
                : $"{LegereLibelles.PageServices}?{(LegereLibelles.Service(service) is { } s ? $"service={s}&" : "")}erreur={Cle(statut)}");
        }).RequireRateLimiting("code");

        // N° d'agrément d'une officine, légère (fenêtre de la liste) ou équipée (fiche de l'officine)
        g.MapPost("/officines/agrement", async ([FromForm] Guid? officine, [FromForm] string? agrement, [FromForm] string? motif, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var id = officine ?? Guid.Empty;
            var statut = await depot.OfficineAgrementAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Editeur, code), id, agrement,
                TexteSaisi.UnParagraphe(motif), ctx.RequestAborted);
            if (retour?.StartsWith(LegereLibelles.PageListe + "?", StringComparison.Ordinal) == true)
                return Resultat(retour, id, statut, "agrement", "legere_agrement_enregistre");
            return Results.Redirect(statut == "ok" ? $"/officines/{id}?ok=legere_agrement_enregistre" : $"/officines/{id}/agrement?erreur={Cle(statut)}");
        }).RequireRateLimiting("code");

        // Script central 116 (lot MN1) : préparer le passage à la version équipée (éditeur seul, 30 jours) et émettre le code d'activation de
        // mise à niveau (24 h), affiché une fois comme un code d'activation ordinaire ; annuler la préparation.
        g.MapPost("/legeres/mise-a-niveau/preparer", async ([FromForm] Guid? officine, [FromForm] string? motif, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes, EpinglageAutorite autorite, CodesAffiches affiches) =>
        {
            if (ctx.Session() is not { Editeur: true } session) return Results.Redirect("/acces-refuse");
            var id = officine ?? Guid.Empty;
            if (autorite.Empreinte() is not { } epinglage) return Resultat(retour, id, "autorite", "passage", "");
            var (activation, empreinte) = ActionsEcrans.CodeActivation(epinglage);
            var statut = await depot.MiseANiveauPreparerAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Legere, code), id, TexteSaisi.UnParagraphe(motif),
                empreinte, ctx.RequestAborted);
            if (statut != "ok") return Resultat(retour, id, statut, "passage", "");
            return Results.Redirect($"/officines/{id:D}/code-affiche?ref={affiches.Garder(session.Id, id, "principal", activation)}");
        }).RequireRateLimiting("code");

        g.MapPost("/legeres/mise-a-niveau/annuler", async ([FromForm] Guid? officine, [FromForm] string? motif, [FromForm] string? code, [FromForm] string? retour,
            HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var id = officine ?? Guid.Empty;
            var statut = await depot.MiseANiveauAnnulerAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(ActionsCode.Legere, code), id, TexteSaisi.UnParagraphe(motif),
                ctx.RequestAborted);
            return Resultat(retour, id, statut, "passage", "legere_mise_a_niveau_annulee");
        }).RequireRateLimiting("code");
    }

    /// <summary>
    /// Retour dans la fenêtre de l'officine légère (liste, page et filtres gardés par le champ « retour ») : réussite sur la fiche, refus sur la
    /// rubrique du formulaire.
    /// </summary>
    public static IResult Resultat(string? retour, Guid officine, string? statut, string rubrique, string reussite, string? avis = null)
    {
        var liste = ListeSans(RetourEcran.Origine(retour, LegereLibelles.PageListe, LegereLibelles.PageListe + "?page=1"));
        return Results.Redirect(statut == "ok"
            ? $"{liste}&officine={officine}&rubrique=fiche&ok={reussite}{AvisParametre(avis)}"
            : $"{liste}&officine={officine}&rubrique={rubrique}&erreur={Cle(statut)}");
    }

    /// <summary>Sort du courriel au titulaire, dans l'adresse seulement s'il n'est pas parti (liste fermée : echec, sans_reglage).</summary>
    public static string AvisParametre(string? avis) => avis is "echec" or "sans_reglage" ? $"&avis={avis}" : "";

    /// <summary>Adresse de la liste sans l'officine, la rubrique ni la wilaya de la fiche (filtres et page gardés) ; toujours au moins un paramètre.</summary>
    public static string ListeSans(string adresse)
    {
        var morceaux = adresse.Split('?', 2);
        var gardes = morceaux.Length < 2 ? [] : morceaux[1].Split('&', StringSplitOptions.RemoveEmptyEntries)
            .Where(x => !x.StartsWith("officine=", StringComparison.Ordinal) && !x.StartsWith("rubrique=", StringComparison.Ordinal)
                && !x.StartsWith("wilaya_fiche=", StringComparison.Ordinal) && !x.StartsWith("avis=", StringComparison.Ordinal)).ToArray();
        return morceaux[0] + "?" + (gardes.Length == 0 ? "page=1" : string.Join("&", gardes));
    }

    /// <summary>Statut de la base → clé du message : propre à la version légère, sinon code de confirmation, sinon refus générique.</summary>
    public static string Cle(string? statut) =>
        Messages.Erreurs.ContainsKey("legere_" + statut) ? "legere_" + statut : Messages.EstStatutCode(statut) ? statut! : "legere_refuse";
}
