using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Constaté le 2026-12-18 sur la livraison de production (obfusquée) installée en machine virtuelle : l'API refusait de démarrer
/// (« An item with the same key has already been added », RequestDelegateFactory). Cause : une route branchée sur une méthode privée
/// nommée (FluxPostes.OuvrirAsync) ; l'obfuscation renomme les paramètres des méthodes non publiques, et ASP.NET Core relie les
/// paramètres d'une route par leur nom. Les lambdas gardent les leurs (essai du 2026-11-27 : 115 routes identiques au témoin).
/// Règle figée ici : dans l'API, une route (Map, MapGet, MapPost, MapPut, MapDelete, MapPatch, MapMethods) a toujours une lambda pour
/// traitement, jamais un nom de méthode. Voir docs/protection-du-code.md § 9.7.
/// </summary>
public class RoutesObfuscationTests
{
    private static readonly Regex AppelMap = new(@"\.Map(Get|Post|Put|Delete|Patch|Methods)?\s*\(", RegexOptions.Compiled);
    private static readonly Regex NomDeMethode = new(@"^[A-Za-z_][\w.]*$", RegexOptions.Compiled);

    /// <summary>Arguments de premier niveau d'un appel dont la parenthèse ouvrante est à <paramref name="ouvrante"/> (chaînes et caractères sautés).</summary>
    internal static List<string> Arguments(string texte, int ouvrante)
    {
        var args = new List<string>();
        var profondeur = 0;
        var debut = ouvrante + 1;
        for (var i = ouvrante; i < texte.Length; i++)
        {
            var c = texte[i];
            if (c == '/' && i + 1 < texte.Length && texte[i + 1] == '/') { while (i < texte.Length && texte[i] != '\n') i++; continue; }
            if (c == '/' && i + 1 < texte.Length && texte[i + 1] == '*') { i = texte.IndexOf("*/", i + 2, StringComparison.Ordinal); if (i < 0) break; i++; continue; }
            if (c == '"' || c == '\'')
            {
                var verbatim = c == '"' && i > 0 && texte[i - 1] == '@';
                for (i++; i < texte.Length && texte[i] != c; i++) if (texte[i] == '\\' && !verbatim) i++;
                continue;
            }
            if (c is '(' or '[' or '{') profondeur++;
            else if (c is ')' or ']' or '}')
            {
                profondeur--;
                if (profondeur == 0) { args.Add(texte[debut..i].Trim()); return args; }
            }
            else if (c == ',' && profondeur == 1) { args.Add(texte[debut..i].Trim()); debut = i + 1; }
        }
        return args;
    }

    /// <summary>Routes d'un texte source dont le traitement (dernier argument) est un nom de méthode : (ligne, traitement).</summary>
    internal static IEnumerable<(int Ligne, string Traitement)> RoutesSurMethode(string texte)
    {
        foreach (Match m in AppelMap.Matches(texte))
        {
            var args = Arguments(texte, m.Index + m.Length - 1);
            if (args.Count < 2) continue;                       // Map(groupe) ou appel sans traitement : hors règle
            var traitement = args[^1];
            if (NomDeMethode.IsMatch(traitement)) yield return (texte[..m.Index].Count(ch => ch == '\n') + 1, traitement);
        }
    }

    [Theory]
    [InlineData("g.MapGet(\"/x\", OuvrirAsync).ExigerConnexion();", true)]
    [InlineData("g.MapPost(\"/x\", Outils.Lire);", true)]
    [InlineData("g.MapGet(\"/x\", (HttpContext c, Svc s) => Ouvrir(c, s));", false)]
    [InlineData("g.MapGet(\"/x/{id}\", async (long id, Svc s, CancellationToken ct) => Results.Ok(await s.Lire(id, ct)));", false)]
    [InlineData("g.MapMethods(\"/x\", [\"GET\", \"HEAD\"], () => Results.Ok());", false)]
    [InlineData("var g = app.MapGroup(\"/api/x\");", false)]
    [InlineData("g.MapPost(\"/x\", (Svc s) =>\n{\n    // l'offre du titulaire (apostrophe)\n    return s.Lire(v.Cheque);\n});", false)]
    public void Detection_des_routes_sur_une_methode(string source, bool attendue)
        => Assert.Equal(attendue, RoutesSurMethode(source).Any());

    [Fact]
    public void Aucune_route_de_l_api_sur_un_nom_de_methode()
    {
        var api = Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api");
        var trouvees = ObjetsJsonObfuscationTests.SourcesLivrees()
            .Where(f => f.StartsWith(api, StringComparison.OrdinalIgnoreCase) && f.EndsWith(".cs", StringComparison.OrdinalIgnoreCase))
            .SelectMany(f => RoutesSurMethode(File.ReadAllText(f)).Select(r => $"{Path.GetRelativePath(api, f)}:{r.Ligne} : {r.Traitement}"))
            .ToList();
        Assert.True(trouvees.Count == 0,
            "Route branchée sur un nom de méthode (paramètres renommés par l'obfuscation : l'API ne démarre plus) ; écrire une lambda :\n"
            + string.Join('\n', trouvees));
    }
}
