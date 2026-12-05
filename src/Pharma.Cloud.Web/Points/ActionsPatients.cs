using Microsoft.AspNetCore.Mvc;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Tracodex Qarib « ordonnance et réservation » (lot C7, scripts centraux 091 et 092), ÉDITEUR seulement (le contrôle d'accès renvoie le titulaire
/// vers « accès refusé », la base revérifie le rôle) : interrupteur et ses cinq cases, délais et seuils, publication de la charte, décision sur un
/// signalement, décision sur un recours. Chaque action exige un code de confirmation (action « editeur »). Les contrôles de forme sont faits par la
/// base AVANT le code ; jamais un texte saisi renvoyé dans l'adresse (la saisie refusée revient du serveur, SaisiesGardees).
/// </summary>
public static class ActionsPatients
{
    public const string PageDelais = "/patients/delais";
    public const string PageCharte = "/patients/charte";
    public const string PageSignalements = "/patients/signalements";
    public const string PageRecours = "/patients/recours";

    public static void Mapper(RouteGroupBuilder g)
    {
        // Ouverture : les cinq cases cochées (R1 avis du CNOP, R4 hébergeur, R7 avis juridique, juriste loi 18-07, ANPDP) et un code ; la base revérifie les
        // cinq cases et la charte. La coupure a son action (motif obligatoire).
        g.MapPost("/patients/regler", async ([FromForm] string? active, [FromForm] string? r1, [FromForm] string? r4, [FromForm] string? r7,
            [FromForm] string? juriste, [FromForm] string? anpdp, [FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            bool? valeur = active == "oui" ? true : null;
            var statut = await depot.PatientsReglerAsync(ctx.EmpreinteJeton()!, valeur, r1 == "oui", r4 == "oui", r7 == "oui", juriste == "oui", anpdp == "oui",
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PatientsLibelles.Page}?ok=patient_active" : $"{PatientsLibelles.Page}?erreur={Cle("patient_", statut)}");
        }).RequireRateLimiting("code");

        // Coupure (décision du titulaire du 2026-12-05) : motif obligatoire, « maintenance » (les cinq cases restent) ou « conformite » (effacées), journalisé ;
        // refus : la fenêtre reste ouverte, motif gardé
        g.MapPost("/patients/couper", async ([FromForm] string? motif, [FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var m = motif is "maintenance" or "conformite" ? motif : null;
            var statut = await depot.PatientsCouperAsync(ctx.EmpreinteJeton()!, m, codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PatientsLibelles.Page}?ok={(m == "maintenance" ? "patient_desactive_maintenance" : "patient_desactive_conformite")}"
                : $"{PatientsLibelles.Page}?erreur={Cle("patientcoupure_", statut)}&fenetre=couper");
        }).RequireRateLimiting("code");

        // Délais et seuils : un champ par réglage de la liste fermée ; une valeur illisible part en « illisible » (la base refuse avec « format »)
        g.MapPost("/patients/delais", async (HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var formulaire = await ctx.Request.ReadFormAsync(ctx.RequestAborted);
            var valeurs = PatientsLibelles.Delais.ToDictionary(r => r.Cle, r => PatientsLibelles.Valeur(r, formulaire[PatientsLibelles.PrefixeChamp + r.Cle].ToString()), StringComparer.Ordinal);
            var statut = await depot.PatientsDelaisAsync(ctx.EmpreinteJeton()!, valeurs, codes.EmpreinteAction(ActionsCode.Editeur, formulaire["code"].ToString()), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PageDelais}?ok=patient_delais" : $"{PageDelais}?erreur={Cle("patientdelais_", statut)}");
        }).RequireRateLimiting("code");

        // Charte Qarib : trois textes de plusieurs paragraphes (les retours à la ligne sont gardés, seuls les CR sont retirés) ; refus : la fenêtre reste ouverte
        g.MapPost("/patients/charte", async ([FromForm(Name = "charte_fr")] string? fr, [FromForm(Name = "charte_ar")] string? ar, [FromForm(Name = "charte_en")] string? en,
            [FromForm(Name = "charte_obligation")] string? obligation, [FromForm] string? code, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var statut = await depot.PatientsCharteAsync(ctx.EmpreinteJeton()!, Paragraphes(fr), Paragraphes(ar), Paragraphes(en), obligation == "oui",
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{PageCharte}?ok=patient_charte" : $"{PageCharte}?erreur={Cle("patientcharte_", statut)}&fenetre=publier");
        }).RequireRateLimiting("code");

        // Décision sur un signalement ouvert : retour sur la page d'origine (état, page) ; refus : la fenêtre reste ouverte, texte gardé
        g.MapPost("/patients/signalements/decider", async ([FromForm] long? signalement, [FromForm] string? decision, [FromForm] string? texte, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var origine = RetourEcran.Origine(retour, PageSignalements, $"{PageSignalements}?page=1");
            var statut = await depot.PatientsSignalementDeciderAsync(ctx.EmpreinteJeton()!, signalement ?? 0, decision, TexteSaisi.UnParagraphe(texte),
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{origine}&ok={(decision == "confirme" ? "patient_signalement_confirme" : "patient_signalement_infirme")}"
                : $"{origine}&erreur={Cle("patientsignal_", statut)}&decider={signalement}&fenetre=decider");
        }).RequireRateLimiting("code");

        // Décision sur un recours ouvert : même principe
        g.MapPost("/patients/recours/decider", async ([FromForm] long? recours, [FromForm] string? decision, [FromForm] string? reponse, [FromForm] string? code,
            [FromForm] string? retour, HttpContext ctx, DepotEcrans depot, CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var origine = RetourEcran.Origine(retour, PageRecours, $"{PageRecours}?page=1");
            var statut = await depot.PatientsRecoursDeciderAsync(ctx.EmpreinteJeton()!, recours ?? 0, decision, TexteSaisi.UnParagraphe(reponse),
                codes.EmpreinteAction(ActionsCode.Editeur, code), ctx.RequestAborted);
            return Results.Redirect(statut == "ok" ? $"{origine}&ok={(decision == "accepte" ? "patient_recours_accepte" : "patient_recours_rejete")}"
                : $"{origine}&erreur={Cle("patientrecours_", statut)}&decider={recours}&fenetre=decider");
        }).RequireRateLimiting("code");
    }

    /// <summary>Texte de plusieurs paragraphes : retours chariot retirés (CR LF devient LF), bords retirés ; null reste null.</summary>
    public static string? Paragraphes(string? texte) => texte?.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\r', '\n').Trim();

    /// <summary>Statut de la base → clé du message : propre à l'action, sinon code de confirmation, sinon refus générique.</summary>
    public static string Cle(string prefixe, string? statut) =>
        Messages.Erreurs.ContainsKey(prefixe + statut) ? prefixe + statut : Messages.EstStatutCode(statut) ? statut! : prefixe + "refuse";
}
