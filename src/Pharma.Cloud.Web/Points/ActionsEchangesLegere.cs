using System.Globalization;
using System.Text.Json;

namespace Pharma.Cloud.Web.Points;

/// <summary>
/// H2-3 (« go all H2 » du 2026-12-11, script central 123) : règles d'affichage du registre des échanges d'une officine légère (balance,
/// historique, page imprimable). Montants en dinars (deux décimales) ; solde positif : le confrère doit à la légère ; négatif : la légère
/// doit au confrère ; échanges contestés hors du solde. Lecture seule : aucune écriture ici (la remise est dans ActionsDemandesRecues).
/// </summary>
public static class ActionsEchangesLegere
{
    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    /// <summary>Sens vu de la légère (liste fermée, identique à la base).</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Sens = [("donne", "Donné"), ("recu", "Reçu"), ("reglement", "Règlements")];

    public static string LibelleSens(string? sens) => sens switch { "donne" => "Donné", "recu" => "Reçu", "verse" => "Versé", _ => "—" };

    /// <summary>H2-4 (script 124) : sens d'une ligne de l'historique ; un règlement est « Règlement reçu » ou « Règlement versé ».</summary>
    public static string LibelleLigne(string? nature, string? sens) =>
        nature == "reglement" ? sens == "recu" ? "Règlement reçu" : "Règlement versé" : LibelleSens(sens);

    /// <summary>« 1 250,50 DA » ; « — » si la valeur manque.</summary>
    public static string Montant(object? valeur) => valeur is decimal d ? d.ToString("N2", Fr) + " DA" : "—";

    /// <summary>Solde avec un confrère : « X vous doit … », « Vous devez … à X » ou « Soldé ».</summary>
    public static string Solde(object? valeur, string? confrere) => valeur switch
    {
        decimal d when d > 0 => $"{confrere ?? "Le confrère"} vous doit {Montant(d)}",
        decimal d when d < 0 => $"Vous devez {Montant(-d)} à {confrere ?? "ce confrère"}",
        decimal => "Soldé",
        _ => "—",
    };

    /// <summary>Jour saisi (AAAA-MM-JJ) ; null s'il est vide ou illisible.</summary>
    public static DateOnly? Jour(string? texte) =>
        DateOnly.TryParseExact((texte ?? "").Trim(), "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var j) ? j : null;

    /// <summary>Ligne du registre (jsonb de la base) : produit, n° d'enregistrement, lot, péremption, boîtes, prix par boîte.</summary>
    public sealed record Ligne(string Produit, string? NumEnregistrement, string Lot, string Peremption, int Quantite, decimal Prix)
    {
        public decimal Montant => Quantite * Prix;
    }

    public static IReadOnlyList<Ligne> Lignes(object? json)
    {
        if (json is not string texte) return [];
        try
        {
            using var doc = JsonDocument.Parse(texte);
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return [];
            return doc.RootElement.EnumerateArray().Select(e => new Ligne(
                e.TryGetProperty("produit", out var p) ? p.GetString() ?? "" : "",
                e.TryGetProperty("num_enregistrement", out var n) && n.ValueKind == JsonValueKind.String ? n.GetString() : null,
                e.TryGetProperty("lot", out var l) ? l.GetString() ?? "" : "",
                e.TryGetProperty("peremption", out var d) && DateOnly.TryParse(d.GetString(), CultureInfo.InvariantCulture, out var j) ? j.ToString("dd/MM/yyyy", Fr) : "—",
                e.TryGetProperty("quantite", out var q) && q.TryGetInt32(out var quantite) ? quantite : 0,
                e.TryGetProperty("prix", out var x) && x.TryGetDecimal(out var prix) ? prix : 0m)).ToList();
        }
        catch (JsonException) { return []; }
    }
}
