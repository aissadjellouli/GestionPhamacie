using System.Text.Json;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// H2-2 (« go all H2 » du 2026-12-11, script central 122) : le titulaire d'une officine légère répond aux demandes de produits des confrères
/// équipés reliés : accepter tout ou partie (boîtes accordées par ligne) ou refuser avec une raison de la liste fixe. SANS code (Q2 : la
/// session a son code à la connexion, la réponse doit être rapide). La base vérifie le rattachement, le service « echanges », la relation,
/// l'état, les quantités et la raison, et journalise chaque réponse. Compteur des demandes à traiter (bandeau, onglet et son du portail) :
/// lu hors du contrôle d'accès pour ne PAS prolonger la session (l'inactivité la ferme toujours) ; la base revérifie la session.
/// </summary>
public static class ActionsDemandesRecues
{
    /// <summary>États proposés au filtre de la page (liste fermée, identique à la base).</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Etats =
        [("envoyee", "À traiter"), ("acceptee", "Acceptées"), ("remise", "Remises"), ("recue", "Reçues par le confrère"), ("refusee", "Refusées"),
         ("annulee", "Annulées"), ("expiree", "Expirées")];

    /// <summary>Raisons de refus (Q7) : même liste fixe que cloud_legere_raisons_refus du script 122 (test de comparaison) ; la base contrôle
    /// la clé reçue. Le serveur web ne lit que des fonctions cloud_ecran_* : la liste est tenue ici.</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> RaisonsRefus =
        [("indisponible", "Produit indisponible"), ("quantite", "Quantité insuffisante"), ("peremption", "Péremption trop courte"),
         ("horaires", "Hors horaires"), ("autre", "Autre")];

    public static string Libelle(string? etat) => etat switch
    {
        "envoyee" => "À traiter",
        "acceptee" => "Acceptée",
        "remise" => "Remise",
        "recue" => "Reçue par le confrère",
        "refusee" => "Refusée",
        "annulee" => "Annulée",
        "expiree" => "Expirée",
        _ => "—",
    };

    public static string Page(Guid officine) => $"/mes-officines/{officine:D}/demandes-recues";

    /// <summary>Adresse du compteur (GET, JSON) : quatre segments, hors des écrans du titulaire.</summary>
    public static string Compteur(Guid officine) => $"/mes-officines/{officine:D}/demandes-recues/compteur";

    /// <summary>Chemin du compteur : /mes-officines/{uuid}/demandes-recues/compteur (règle pure, testée).</summary>
    public static bool EstCompteur(string? chemin, out Guid officine)
    {
        officine = Guid.Empty;
        var m = (chemin ?? "").Split('/', StringSplitOptions.RemoveEmptyEntries);
        return m.Length == 4 && string.Equals(m[0], "mes-officines", StringComparison.OrdinalIgnoreCase)
               && Guid.TryParseExact(m[1], "D", out officine)
               && string.Equals(m[2], "demandes-recues", StringComparison.OrdinalIgnoreCase) && string.Equals(m[3], "compteur", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Lignes de la demande (jsonb de la base) : rang, produit, n° d'enregistrement, code-barres, quantité demandée.</summary>
    public sealed record Ligne(int Rang, string Produit, string? NumEnregistrement, string? CodeBarre, int Quantite);

    public static IReadOnlyList<Ligne> Lignes(object? json)
    {
        if (json is not string texte) return [];
        try
        {
            using var doc = JsonDocument.Parse(texte);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            return doc.RootElement.EnumerateArray().Select(e => new Ligne(
                e.TryGetProperty("rang", out var r) && r.TryGetInt32(out var rang) ? rang : 0,
                e.TryGetProperty("produit", out var p) ? p.GetString() ?? "" : "",
                e.TryGetProperty("num_enregistrement", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null,
                e.TryGetProperty("code_barre", out var c) && c.ValueKind == JsonValueKind.String ? c.GetString() : null,
                e.TryGetProperty("quantite", out var q) && q.TryGetInt32(out var quantite) ? quantite : 0)).ToList();
        }
        catch (JsonException) { return []; }
    }

    /// <summary>Boîtes accordées par rang (réponse de la base) ; vide si aucune réponse.</summary>
    public static IReadOnlyDictionary<int, int> Accordees(object? json) =>
        Lignes(json).GroupBy(l => l.Rang).ToDictionary(g => g.Key, g => g.First().Quantite);

    /// <summary>Quantités saisies (champs « q{rang} », 0 à 999) mises en forme pour la base ; null si un champ manque ou est illisible.</summary>
    public static string? Quantites(IFormCollection f, int lignes)
    {
        if (lignes is < 1 or > 20) return null;
        var liste = new List<object>();
        for (var rang = 1; rang <= lignes; rang++)
        {
            var v = f[$"q{rang}"].ToString().Trim();
            if (v.Length is 0 or > 3 || !v.All(char.IsAsciiDigit)) return null;
            liste.Add(new { rang, quantite = int.Parse(v, System.Globalization.CultureInfo.InvariantCulture) });
        }
        return JsonSerializer.Serialize(liste);
    }

    /// <summary>H2-3 : lots remis (un lot par ligne accordée : champs « lot{rang} » et « per{rang} », AAAA-MM-JJ), boîtes = quantité accordée ;
    /// null si un champ manque ou est illisible (la base contrôle la péremption future et le reste).</summary>
    public static string? LotsRemise(IFormCollection f, IReadOnlyDictionary<int, int> accordees)
    {
        var liste = new List<object>();
        foreach (var (rang, quantite) in accordees.Where(a => a.Value > 0).OrderBy(a => a.Key))
        {
            var lot = f[$"lot{rang}"].ToString().Trim();
            if (lot.Length is 0 or > 40 || !DateOnly.TryParseExact(f[$"per{rang}"].ToString().Trim(), "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.None, out var peremption)) return null;
            liste.Add(new { rang, lot, peremption = peremption.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), quantite });
        }
        return liste.Count == 0 ? null : JsonSerializer.Serialize(liste);
    }

    /// <summary>H2-3 : prix par boîte de chaque ligne accordée (champ « prix{rang} », DA, virgule ou point, 2 décimales au plus, 0,01 à
    /// 999 999,99) ; null si un prix manque ou est illisible.</summary>
    public static string? PrixRemise(IFormCollection f, IReadOnlyDictionary<int, int> accordees)
    {
        var liste = new List<object>();
        foreach (var rang in accordees.Where(a => a.Value > 0).Select(a => a.Key).Order())
        {
            if (Prix(f[$"prix{rang}"].ToString()) is not { } prix) return null;
            liste.Add(new { rang, prix });
        }
        return liste.Count == 0 ? null : JsonSerializer.Serialize(liste);
    }

    /// <summary>Prix saisi en dinars (« 150 », « 150,5 », « 1 250.75 ») ; null hors de 0,01 à 999 999,99 ou avec plus de 2 décimales.</summary>
    public static decimal? Prix(string? saisi)
    {
        var t = (saisi ?? "").Replace(" ", "", StringComparison.Ordinal).Replace("\u00a0", "", StringComparison.Ordinal).Replace(',', '.');
        if (t.Length is 0 or > 12 || !decimal.TryParse(t, System.Globalization.NumberStyles.AllowDecimalPoint, System.Globalization.CultureInfo.InvariantCulture, out var v))
            return null;
        return v is >= 0.01m and <= 999_999.99m && decimal.Round(v, 2) == v ? v : null;
    }

    public static void Mapper(RouteGroupBuilder g)
    {
        // H2-3 (script central 123) : remise des boîtes accordées (lots, péremptions, prix par boîte), code de l'action « echange » (Q2)
        g.MapPost("/mes-officines/{id:guid}/demande-remettre", async (Guid id, IFormCollection f, HttpContext ctx, DepotEcrans depot, Codes.CodesSecondFacteur codes) =>
        {
            if (ctx.Session() is not { Editeur: false }) return Results.Redirect("/acces-refuse");
            var demande = Guid.TryParse(f["demande"], out var d) ? d : Guid.Empty;
            var accordees = Accordees(f["accordees"].ToString());
            var lots = LotsRemise(f, accordees);
            var prix = PrixRemise(f, accordees);
            var statut = lots is null ? "lots" : prix is null ? "prix"
                : await depot.TitulaireLegereDemandeRemettreAsync(ctx.EmpreinteJeton()!, codes.EmpreinteAction(Codes.ActionsCode.Echange, f["code"]), id, demande,
                    lots, prix, ctx.RequestAborted);
            var liste = ActionsPassage.ListeSansDemande(RetourEcran.Origine(f["retour"], Page(id), Page(id) + "?page=1"));
            return Results.Redirect(statut == "ok" ? $"{liste}&ok=demande_recue_remise" : $"{liste}&demande={demande:D}&erreur={Cle(statut)}");
        }).RequireRateLimiting("code");

        g.MapPost("/mes-officines/{id:guid}/demande-repondre", async (Guid id, IFormCollection f, HttpContext ctx, DepotEcrans depot) =>
        {
            if (ctx.Session() is not { Editeur: false }) return Results.Redirect("/acces-refuse");
            var demande = Guid.TryParse(f["demande"], out var d) ? d : Guid.Empty;
            bool? accepte = f["decision"].ToString() switch { "accepter" => true, "refuser" => false, _ => null };
            var lignes = int.TryParse(f["lignes"], out var n) ? n : 0;
            var quantites = accepte == true ? Quantites(f, lignes) : null;
            var statut = accepte == true && quantites is null
                ? "quantites"
                : await depot.TitulaireLegereDemandeRepondreAsync(ctx.EmpreinteJeton()!, id, demande, accepte,
                    accepte == false ? f["raison"].ToString() : null, accepte == false ? TexteSaisi.UnParagraphe(f["autre"].ToString()) : null, quantites,
                    ctx.RequestAborted);
            var liste = ActionsPassage.ListeSansDemande(RetourEcran.Origine(f["retour"], Page(id), Page(id) + "?page=1"));
            return Results.Redirect(statut == "ok"
                ? $"{liste}&ok={(accepte == true ? "demande_recue_acceptee" : "demande_recue_refusee")}"
                : $"{liste}&demande={demande:D}&erreur={Cle(statut)}");
        });
    }

    /// <summary>Compteur (GET) : {"n": nombre} ; 401 sans session de titulaire de cette officine. Jamais de cache.</summary>
    public static void MapperCompteur(WebApplication app) =>
        app.MapGet("/mes-officines/{id:guid}/demandes-recues/compteur", async (Guid id, HttpContext ctx, DepotEcrans depot) =>
        {
            ctx.Response.Headers.CacheControl = "no-store";
            if (ctx.Request.Cookies[Jetons.Cookie] is not { Length: > 20 and < 100 } jeton) return Results.Unauthorized();
            return await depot.TitulaireLegereDemandesCompteurAsync(Jetons.Empreinte(jeton), id, ctx.RequestAborted) is { } n
                ? Results.Json(new { n })
                : Results.Unauthorized();
        }).RequireRateLimiting("compteur");

    public static string Cle(string? statut) =>
        Messages.Erreurs.ContainsKey("demande_recue_" + statut) ? "demande_recue_" + statut : Messages.EstStatutCode(statut) ? statut! : "demande_recue_refuse";
}
