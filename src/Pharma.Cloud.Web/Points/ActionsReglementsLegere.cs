using System.Globalization;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// H2-4 (« go all H2 » du 2026-12-11, script central 124) : règlements et échanges hors demande entre une officine légère et ses confrères
/// équipés reliés (Q4 : déclaré par l'un, confirmé par l'autre ; seuls les mouvements confirmés entrent dans le solde). Le titulaire léger
/// déclare un règlement (code de l'action « echange », Q2), confirme (code) ou conteste (raison, sans code) ce qu'un confrère a annoncé, et
/// annule (sans code) un règlement qu'il a déclaré tant que le confrère n'a pas répondu. La base vérifie le rattachement, le service
/// « echanges », la relation, la forme et l'état, et journalise chaque geste.
/// </summary>
public static class ActionsReglementsLegere
{
    /// <summary>Sens d'un règlement vu de la légère (liste fermée, identique à la base).</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Sens = [("recu", "Reçu du confrère"), ("verse", "Versé au confrère")];

    /// <summary>Modes de paiement (liste fermée, identique à la base et au poste).</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Modes =
        [("especes", "Espèces"), ("cheque", "Chèque"), ("virement", "Virement"), ("autre", "Autre")];

    /// <summary>États d'un règlement proposés au filtre (liste fermée, identique à la base).</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Etats =
        [("annonce", "À confirmer"), ("confirme", "Confirmés"), ("conteste", "Contestés"), ("annule", "Annulés")];

    public static string LibelleSens(string? sens) => sens switch { "recu" => "Reçu", "verse" => "Versé", _ => "—" };

    public static string LibelleMode(string? mode) => Modes.FirstOrDefault(m => m.Cle == mode).Libelle ?? "—";

    public static string LibelleEtat(string? etat) => etat switch
    {
        "annonce" => "À confirmer",
        "confirme" or "valide" => "Confirmé",
        "conteste" or "contestee" => "Contesté",
        "annule" => "Annulé",
        _ => "—",
    };

    /// <summary>Pastille de l'état (couleur de la charte).</summary>
    public static string Pastille(string? etat) => etat switch
    {
        "annonce" => "info",
        "confirme" or "valide" => "ok",
        "conteste" or "contestee" => "attention",
        _ => "neutre",
    };

    /// <summary>Qui a déclaré, vu de la légère.</summary>
    public static string LibelleDeclarePar(string? par) => par switch { "legere" => "Vous", "equipee" => "Le confrère", _ => "—" };

    /// <summary>Montant saisi en dinars (« 1500 », « 1 500,50 », « 1500.5 ») ; null hors de 0,01 à 100 000 000 ou avec plus de 2 décimales.</summary>
    public static decimal? Montant(string? saisi)
    {
        var t = (saisi ?? "").Replace(" ", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal).Replace(',', '.');
        if (t.Length is 0 or > 13 || !decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) return null;
        return v is >= 0.01m and <= 100_000_000m && decimal.Round(v, 2) == v ? v : null;
    }

    public static string Page(Guid officine) => $"/mes-officines/{officine:D}/reglements";

    /// <summary>Clé du message : « reglement_legere_… » connue, statut du code tel quel, sinon refus générique.</summary>
    public static string Cle(string? statut) =>
        Messages.Erreurs.ContainsKey("reglement_legere_" + statut) ? "reglement_legere_" + statut : Messages.EstStatutCode(statut) ? statut! : "reglement_legere_refuse";

    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/mes-officines/{id:guid}/reglement-declarer", async (Guid id, IFormCollection f, HttpContext ctx, DepotEcrans depot, Codes.CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: false }) return Results.Redirect("/acces-refuse");
            var confrere = Guid.TryParse(f["confrere"], out var c) ? c : (Guid?)null;
            var montant = Montant(f["montant"]);
            var statut = montant is null
                ? "montant"
                : await depot.TitulaireLegereReglementDeclarerAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(Codes.ActionsCode.Echange, f["code"]), id, confrere,
                    f["sens"].ToString(), f["mode"].ToString(), montant, TexteSaisi.UnParagraphe(f["reference"].ToString()), ctx.RequestAborted);
            var liste = RetourEcran.Origine(f["liste"], Page(id), Page(id) + "?page=1");
            return Results.Redirect(statut == "ok" ? $"{liste}&ok=reglement_legere_declare" : $"{liste}&declarer=1&erreur={Cle(statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/mes-officines/{id:guid}/mouvement-traiter", async (Guid id, IFormCollection f, HttpContext ctx, DepotEcrans depot, Codes.CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: false }) return Results.Redirect("/acces-refuse");
            var mouvement = Guid.TryParse(f["mouvement"], out var m) ? m : Guid.Empty;
            var nature = f["nature"].ToString() is "reglement" or "echange" ? f["nature"].ToString() : "reglement";
            var decision = f["decision"].ToString();
            var statut = await depot.TitulaireLegereMouvementTraiterAsync(ctx.EmpreinteJeton()!,
                decision == "confirmer" ? codes.EmpreinteAction(Codes.ActionsCode.Echange, f["code"]) : null, id, nature, mouvement, decision,
                decision == "contester" ? TexteSaisi.UnParagraphe(f["raison"].ToString()) : null, ctx.RequestAborted);
            var liste = RetourEcran.Origine(f["liste"], Page(id), Page(id) + "?page=1");
            return Results.Redirect(statut == "ok"
                ? $"{liste}&ok=mouvement_legere_{decision switch { "confirmer" => "confirme", "contester" => "conteste", _ => "annule" }}"
                : $"{liste}&nature={nature}&mouvement={mouvement:D}&erreur={Cle(statut)}");
        }).RequireRateLimiting("code");
    }
}
