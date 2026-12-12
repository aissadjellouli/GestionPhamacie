using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// Lot 6 H2-7 (script central 128, Q9) : invitations de pharmacies hors Tracodex envoyées par les postes des officines équipées, ÉDITEUR
/// seulement. L'éditeur marque l'invitation prise en charge (« traitée ») ou l'écarte avec une raison ; une seule fois, journal des accès.
/// Sans code de confirmation (rien n'est créé ni ouvert : l'officine légère se crée par l'écran existant, avec son code).
/// </summary>
public static class ActionsInvitationsLegere
{
    public const string Page = "/legeres/invitations";
    public static readonly string[] Etats = ["nouvelle", "traitee", "ecartee"];

    public static string Cle(string? statut) =>
        Messages.Erreurs.ContainsKey("invitation_" + statut) ? "invitation_" + statut : "invitation_refuse";

    public static string Etat(string? etat) => etat switch
    {
        "nouvelle" => "Nouvelle",
        "traitee" => "Prise en charge",
        "ecartee" => "Écartée",
        _ => "—",
    };

    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/legeres/invitations/traiter", async (IFormCollection f, HttpContext ctx, DepotEcrans depot) =>
        {
            if (ctx.Session() is not { Editeur: true }) return Results.Redirect("/acces-refuse");
            var id = Guid.TryParse(f["invitation"], out var i) ? i : Guid.Empty;
            var etat = f["etat"].ToString();
            var statut = await depot.LegereInvitationTraiterAsync(ctx.EmpreinteJeton()!, id, etat, TexteSaisi.UnParagraphe(f["raison"].ToString()),
                ctx.RequestAborted);
            var liste = RetourEcran.Origine(f["liste"], Page, Page + "?page=1");
            return Results.Redirect(statut == "ok" ? $"{liste}&ok=invitation_{(etat == "ecartee" ? "ecartee" : "traitee")}" : $"{liste}&invitation={id:D}&erreur={Cle(statut)}");
        });
    }
}
