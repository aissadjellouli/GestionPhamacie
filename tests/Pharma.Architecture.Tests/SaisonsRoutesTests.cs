using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Commandes saisonnières (script 191, « go stock saisonnier » du 2026-11-29) : routes et droits. Commander (et voir la liste des produits à
/// renforcer, qui mène à la commande) exige « achats.commander » ; voir les saisons, les dates et les coefficients exige un droit de lecture
/// (« stock.consulter » ou « achats.commander ») ; régler (saisons, dates annoncées, coefficients, bornes) exige « admin.parametres ».
/// Analyse du code des endpoints, comme RoutesProtegeesTests : chaque route est le texte entre son Map… et la suivante.
/// </summary>
public partial class SaisonsRoutesTests
{
    private static string Racine()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([Racine(), .. chemin]));

    /// <summary>Routes de SaisonsEndpoints : « VERBE /chemin » → droits exigés (ExigerPermission).</summary>
    private static Dictionary<string, string[]> Routes()
    {
        var source = Lire("src", "Pharma.Api", "Endpoints", "SaisonsEndpoints.cs");
        var lignes = source.Split('\n');
        var debuts = lignes.Select((t, i) => (Match: Registration().Match(t), Ligne: i)).Where(x => x.Match.Success).ToList();
        var routes = new Dictionary<string, string[]>();
        for (var i = 0; i < debuts.Count; i++)
        {
            var fin = i + 1 < debuts.Count ? debuts[i + 1].Ligne : lignes.Length;
            var texte = string.Join('\n', lignes[debuts[i].Ligne..fin]);
            if (debuts[i].Match.Groups["verbe"].Value == "Group") continue;
            var droits = Droits().Match(texte);
            routes[$"{debuts[i].Match.Groups["verbe"].Value.ToUpperInvariant()} {debuts[i].Match.Groups["route"].Value}"] =
                droits.Success ? droits.Groups["droits"].Value.Split(',').Select(d => d.Trim()).ToArray() : [];
        }
        return routes;
    }

    [Fact]
    public void Chaque_route_de_saison_exige_un_droit()
    {
        var routes = Routes();
        Assert.NotEmpty(routes);
        Assert.All(routes, r => Assert.True(r.Value.Length > 0, $"{r.Key} sans ExigerPermission"));
    }

    [Fact]
    public void Voir_les_saisons_les_dates_et_les_coefficients_exige_un_droit_de_lecture_du_stock_ou_des_achats()
    {
        var routes = Routes();
        foreach (var lecture in new[] { "GET ", "GET /alertes", "GET /{code}/familles" })
            Assert.Equal(["Lecture"], routes[lecture]);
        Assert.Contains("Permissions.StockConsulter", Lire("src", "Pharma.Api", "Endpoints", "SaisonsEndpoints.cs"));
        Assert.Matches(@"Lecture\s*=\s*\[Permissions\.StockConsulter,\s*Permissions\.AchatsCommander\]", Lire("src", "Pharma.Api", "Endpoints", "SaisonsEndpoints.cs"));
    }

    [Fact]
    public void Regler_les_saisons_exige_admin_parametres_pour_chaque_ecriture()
    {
        var ecritures = Routes().Where(r => !r.Key.StartsWith("GET ", StringComparison.Ordinal)).ToList();
        Assert.NotEmpty(ecritures);
        Assert.All(ecritures, r => Assert.Equal(["Permissions.AdminParametres"], r.Value));
        Assert.Contains(ecritures, r => r.Key == "PUT /parametres");
        Assert.Contains(ecritures, r => r.Key == "PUT /{code}");
        Assert.Contains(ecritures, r => r.Key == "PUT /{code}/correction");
        Assert.Contains(ecritures, r => r.Key.StartsWith("DELETE /{code}/correction", StringComparison.Ordinal));
        Assert.Contains(ecritures, r => r.Key == "PUT /{code}/familles");
    }

    [Fact]
    public void La_liste_des_produits_a_renforcer_comme_les_suggestions_exigent_achats_commander()
    {
        Assert.Equal(["Permissions.AchatsCommander"], Routes()["GET /{code}/produits"]);
        var achats = Lire("src", "Pharma.Api", "Endpoints", "AchatsEndpoints.cs");
        foreach (var route in new[] { "\"/suggestions\"", "\"/suggestions/page\"" })
        {
            var debut = achats.IndexOf("achats.MapGet(" + route, StringComparison.Ordinal);
            Assert.True(debut >= 0, route);
            var fin = achats.IndexOf(".ExigerPermission(", debut, StringComparison.Ordinal);
            Assert.StartsWith(".ExigerPermission(Permissions.AchatsCommander)", achats[fin..]);
        }
    }

    [Fact]
    public void Les_routes_de_saison_sont_branchees_sous_achats()
    {
        Assert.Contains("achats.MapSaisons();", Lire("src", "Pharma.Api", "Endpoints", "AchatsEndpoints.cs"));
        Assert.Contains("MapGroup(\"/saisons\")", Lire("src", "Pharma.Api", "Endpoints", "SaisonsEndpoints.cs"));
    }

    [GeneratedRegex(@"^\s*(?:var\s+\w+\s*=\s*)?(?<cible>\w+)\.Map(?<verbe>Get|Post|Put|Delete|Group)\(""(?<route>[^""]*)""")]
    private static partial Regex Registration();

    [GeneratedRegex(@"\.ExigerPermission\((?<droits>[^)]*)\)")]
    private static partial Regex Droits();
}
