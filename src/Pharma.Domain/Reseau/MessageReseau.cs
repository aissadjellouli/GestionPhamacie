using System.Text.Json;
using System.Text.RegularExpressions;
using Pharma.Domain.Reglages;

namespace Pharma.Domain.Reseau;

/// <summary>
/// Réseau d'officines RS3c (script central 053) : notification du serveur central à une officine (ordre « reseau_message », format
/// reseau-message-v1) : rappel à l'ordre, suspension, vote ouvert contre l'officine, résultat d'un vote, exclusion, résultat d'une plainte,
/// dossier soumis à l'éditeur. Contrôlée par la base centrale (cloud_reseau_message_controle) puis par le poste avec les mêmes règles :
/// sujet dans une liste fermée, texte simple de 1 à 400 caractères, une ligne, sans balise, caractère invisible ni lien.
/// </summary>
public static partial class MessageReseau
{
    public const string TypeOrdre = "reseau_message";
    public const string Format = "reseau-message-v1";
    public const int LongueurMax = 400;

    /// <summary>Sujets (même liste que la base centrale) et libellés affichés au titulaire.</summary>
    public static readonly IReadOnlyDictionary<string, string> Sujets = new Dictionary<string, string>
    {
        ["rappel"] = "Rappel à l'ordre",
        ["suspension"] = "Recherches suspendues",
        ["vote"] = "Vote d'expulsion ouvert",
        ["resultat_vote"] = "Résultat d'un vote",
        ["exclusion"] = "Exclusion d'un réseau",
        ["plainte"] = "Résultat d'une plainte",
        ["dossier"] = "Dossier soumis à l'éditeur",
    };

    /// <summary>Lecture des données (poste, à la réception) : code null si valable, sinon format, texte ou lien.</summary>
    public static (string? Sujet, string? Texte, string? Code) Lire(string? donneesJson)
    {
        try
        {
            using var doc = JsonDocument.Parse(donneesJson ?? "");
            var d = doc.RootElement;
            if (d.ValueKind != JsonValueKind.Object
                || d.EnumerateObject().Any(p => p.Name is not ("format" or "sujet" or "texte"))
                || !d.TryGetProperty("format", out var f) || f.ValueKind != JsonValueKind.String || f.GetString() != Format
                || !d.TryGetProperty("sujet", out var s) || s.ValueKind != JsonValueKind.String || !Sujets.ContainsKey(s.GetString()!)
                || !d.TryGetProperty("texte", out var t) || t.ValueKind != JsonValueKind.String)
                return (null, null, "format");
            var texte = t.GetString()!;
            if (texte.Length == 0 || texte != texte.Trim() || texte.EnumerateRunes().Count() > LongueurMax || Interdits().IsMatch(texte))
                return (null, null, "texte");
            if (Lien().IsMatch(texte)) return (null, null, "lien");
            return (s.GetString(), texte, null);
        }
        catch (JsonException)
        {
            return (null, null, "format");
        }
    }

    [GeneratedRegex(MessagePostes.MotifInterdits)]
    private static partial Regex Interdits();

    [GeneratedRegex(MessagePostes.MotifLien, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Lien();
}
