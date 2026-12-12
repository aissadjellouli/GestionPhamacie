using System.Globalization;
using System.Text.Json;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// H2-5 (« go all H2 » du 2026-12-11, script central 126) : l'officine légère demande des produits à un confrère équipé relié. Les produits
/// viennent du référentiel du central (H2-0) : la page ne propose jamais de psychotrope, de stupéfiant ni de produit retiré, et la base
/// refuse tout produit inconnu, psychotrope, stupéfiant ou retiré (jamais de texte libre, S3). Sans code (Q2 : une demande n'engage pas le
/// solde). Le titulaire suit ses demandes envoyées, en annule une (raison) et marque « reçu » ce que le confrère a remis.
/// La demande en cours de saisie est portée par l'adresse (« l » : n° du référentiel et boîtes, 20 produits au plus).
/// </summary>
public static class ActionsDemandesEnvoyeesLegere
{
    /// <summary>Produits d'une demande, 20 au plus (limite du script 109).</summary>
    public const int ProduitsMax = 20;

    /// <summary>États proposés au filtre des demandes envoyées (liste fermée, identique à la base).</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Etats =
        [("envoyee", "En attente"), ("acceptee", "Acceptées"), ("remise", "Remises"), ("recue", "Reçues"), ("refusee", "Refusées"),
         ("annulee", "Annulées"), ("expiree", "Expirées")];

    public static string Libelle(string? etat) => etat switch
    {
        "envoyee" => "En attente",
        "acceptee" => "Acceptée",
        "remise" => "Remise",
        "recue" => "Reçue",
        "refusee" => "Refusée",
        "annulee" => "Annulée",
        "expiree" => "Expirée",
        _ => "—",
    };

    /// <summary>Pastille de l'état (couleur de la charte).</summary>
    public static string Pastille(string? etat) => etat switch
    {
        "remise" => "attention",
        "envoyee" => "info",
        "acceptee" or "recue" => "ok",
        "refusee" => "urgent",
        _ => "neutre",
    };

    public static string PageDemander(Guid officine) => $"/mes-officines/{officine:D}/demander";
    public static string PageEnvoyees(Guid officine) => $"/mes-officines/{officine:D}/demandes-envoyees";

    /// <summary>Demande en cours : « l=12-3.45-1 » (n° du référentiel, boîtes de 1 à 999), sans doublon, 20 produits au plus ; le reste est ignoré.</summary>
    public static IReadOnlyList<(long Produit, int Quantite)> Panier(string? l)
    {
        var resultat = new List<(long, int)>();
        foreach (var morceau in (l ?? "").Split('.', StringSplitOptions.RemoveEmptyEntries))
        {
            var p = morceau.Split('-');
            if (p.Length != 2 || !long.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0
                || !int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out var q) || q is < 1 or > 999
                || resultat.Any(x => x.Item1 == id)) continue;
            resultat.Add((id, q));
            if (resultat.Count == ProduitsMax) break;
        }
        return resultat;
    }

    /// <summary>Paramètre « l » de la demande en cours.</summary>
    public static string Texte(IEnumerable<(long Produit, int Quantite)> panier) =>
        string.Join('.', panier.Select(x => x.Produit.ToString(CultureInfo.InvariantCulture) + "-" + x.Quantite.ToString(CultureInfo.InvariantCulture)));

    /// <summary>Lignes envoyées par le formulaire (champs « p » : n° du référentiel ; « q{n°} » : boîtes) ; null si une quantité est absente ou
    /// hors de 1 à 999, si un n° est illisible ou en double, ou si aucun produit.</summary>
    public static IReadOnlyList<(long Produit, int Quantite)>? LignesSaisies(IFormCollection f)
    {
        var lignes = new List<(long, int)>();
        foreach (var brut in f["p"])
        {
            if (!long.TryParse(brut, NumberStyles.None, CultureInfo.InvariantCulture, out var id) || id <= 0 || lignes.Any(x => x.Item1 == id)) return null;
            if (!int.TryParse(f[$"q{id}"].ToString().Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var q) || q is < 1 or > 999) return null;
            lignes.Add((id, q));
        }
        return lignes.Count is 0 or > ProduitsMax ? null : lignes;
    }

    /// <summary>Lignes au format de la base : [{produit, quantite}] (n° du référentiel seulement, aucun texte).</summary>
    public static string Json(IEnumerable<(long Produit, int Quantite)> lignes) =>
        JsonSerializer.Serialize(lignes.Select(x => new { produit = x.Produit, quantite = x.Quantite }));

    /// <summary>Lot remis par le confrère (remise du script 109) : rang de la ligne, n° de lot, péremption (jj/mm/aaaa), boîtes.</summary>
    public sealed record LotRemis(int Rang, string Lot, string? Peremption, int Quantite);

    public static IReadOnlyList<LotRemis> Remise(object? json)
    {
        if (json is not string texte) return [];
        try
        {
            using var doc = JsonDocument.Parse(texte);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            return doc.RootElement.EnumerateArray().Select(e => new LotRemis(
                e.TryGetProperty("rang", out var r) && r.TryGetInt32(out var rang) ? rang : 0,
                e.TryGetProperty("lot", out var l) && l.ValueKind == JsonValueKind.String ? l.GetString() ?? "" : "",
                e.TryGetProperty("peremption", out var d) && d.ValueKind == JsonValueKind.String
                    && DateOnly.TryParse(d.GetString(), CultureInfo.InvariantCulture, out var j) ? j.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : null,
                e.TryGetProperty("quantite", out var q) && q.TryGetInt32(out var quantite) ? quantite : 0)).ToList();
        }
        catch (JsonException) { return []; }
    }

    /// <summary>Clé du message : « demande_envoyee_… » connue, sinon refus générique.</summary>
    public static string Cle(string? statut) =>
        Messages.Erreurs.ContainsKey("demande_envoyee_" + statut) ? "demande_envoyee_" + statut : "demande_envoyee_refuse";

    public static void Mapper(RouteGroupBuilder g)
    {
        g.MapPost("/mes-officines/{id:guid}/demande-envoyer", async (Guid id, IFormCollection f, HttpContext ctx, DepotEcrans depot) =>
        {
            if (ctx.Session() is not { Editeur: false }) return Results.Redirect("/acces-refuse");
            var confrere = Guid.TryParse(f["confrere"], out var c) ? c : (Guid?)null;
            bool? attend = f["patient"].ToString() switch { "attend" => true, "revient" => false, _ => null };
            var lignes = LignesSaisies(f);
            var (statut, _) = lignes is null
                ? ("quantites", null)
                : await depot.TitulaireLegereDemandeEnvoyerAsync(ctx.EmpreinteJeton()!, id, confrere, attend, Json(lignes), ctx.RequestAborted);
            if (statut == "ok") return Results.Redirect($"{PageEnvoyees(id)}?page=1&ok=demande_envoyee");
            // Refus : la demande en cours revient (produits et boîtes saisis dans l'adresse ; confrère et patient par la saisie gardée)
            var panier = lignes ?? Panier(f["l"].ToString());
            return Results.Redirect($"{PageDemander(id)}?l={Texte(panier)}&erreur={Cle(statut)}");
        });

        g.MapPost("/mes-officines/{id:guid}/demande-envoyee-annuler", async (Guid id, IFormCollection f, HttpContext ctx, DepotEcrans depot) =>
        {
            if (ctx.Session() is not { Editeur: false }) return Results.Redirect("/acces-refuse");
            var demande = Guid.TryParse(f["demande"], out var d) ? d : Guid.Empty;
            var statut = await depot.TitulaireLegereDemandeAnnulerAsync(ctx.EmpreinteJeton()!, id, demande, TexteSaisi.UnParagraphe(f["raison"].ToString()), ctx.RequestAborted);
            var liste = RetourEcran.Origine(f["liste"], PageEnvoyees(id), PageEnvoyees(id) + "?page=1");
            return Results.Redirect(statut == "ok" ? $"{liste}&ok=demande_envoyee_annulee" : $"{liste}&demande={demande:D}&erreur={Cle(statut)}");
        });

        g.MapPost("/mes-officines/{id:guid}/demande-envoyee-recue", async (Guid id, IFormCollection f, HttpContext ctx, DepotEcrans depot) =>
        {
            if (ctx.Session() is not { Editeur: false }) return Results.Redirect("/acces-refuse");
            var demande = Guid.TryParse(f["demande"], out var d) ? d : Guid.Empty;
            var statut = await depot.TitulaireLegereDemandeRecueAsync(ctx.EmpreinteJeton()!, id, demande, ctx.RequestAborted);
            var liste = RetourEcran.Origine(f["liste"], PageEnvoyees(id), PageEnvoyees(id) + "?page=1");
            return Results.Redirect(statut == "ok" ? $"{liste}&ok=demande_envoyee_recue" : $"{liste}&demande={demande:D}&erreur={Cle(statut)}");
        });
    }
}
