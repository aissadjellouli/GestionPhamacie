namespace Pharma.Architecture.Tests;

/// <summary>
/// Calendrier maison partout (titulaire, 2026-12-17 : « il faut qu'il soit maison partout ») : les champs date, date et heure, mois et heure
/// du poste et du central ouvrent le calendrier (ou le sélecteur d'heure) de poste.js / ecrans.js, jamais la fenêtre de Windows ; aucun champ semaine (non pris
/// en charge par le calendrier maison).
/// </summary>
public class CalendrierMaisonTests
{
    private static readonly string Racine = BaseJetableM4.RacineDepot();
    public static TheoryData<string, string> Applications => new()
    {
        { "Pharma.Desktop", "poste.js" },
        { "Pharma.Cloud.Web", "ecrans.js" },
    };

    [Theory]
    [MemberData(nameof(Applications))]
    public void Champs_date_mois_et_heure_ouvrent_le_selecteur_maison(string application, string script)
    {
        var js = File.ReadAllText(Path.Combine(Racine, "src", application, "wwwroot", "js", script));
        Assert.Contains("c.matches('input[type=\"date\"], input[type=\"datetime-local\"], input[type=\"month\"], input[type=\"time\"]')", js, StringComparison.Ordinal);
        Assert.Contains("function dessinerMois()", js, StringComparison.Ordinal);
        Assert.Contains("function dessinerHeure()", js, StringComparison.Ordinal);
        var css = File.ReadAllText(Path.Combine(Racine, "src", application, "wwwroot", "css", "app.css"));
        Assert.Contains("input:is([type=date], [type=datetime-local], [type=month], [type=time])::-webkit-calendar-picker-indicator { display: none; }", css, StringComparison.Ordinal);
        Assert.Contains("input[type=date], input[type=month], input[type=time] {", css, StringComparison.Ordinal);
        Assert.Contains("html:root input[type=time] { background-image: var(--icone-heure);", css, StringComparison.Ordinal);
        foreach (var icone in new[] { "icone-heure-clair.svg", "icone-heure-sombre.svg" })
            Assert.True(File.Exists(Path.Combine(Racine, "src", application, "wwwroot", "img", icone)), icone);
    }

    [Fact]
    public void Aucun_champ_semaine()
    {
        var fautifs = new[] { "Pharma.Desktop", "Pharma.Cloud.Web", "Pharma.Vitrine" }
            .SelectMany(a => Directory.GetFiles(Path.Combine(Racine, "src", a), "*.*", SearchOption.AllDirectories))
            .Where(f => (f.EndsWith(".razor", StringComparison.Ordinal) || f.EndsWith(".html", StringComparison.Ordinal) || f.EndsWith(".js", StringComparison.Ordinal))
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && File.ReadAllText(f).Contains("type=\"week\"", StringComparison.Ordinal))
            .ToList();
        Assert.True(fautifs.Count == 0, "Champs semaine (fenêtre de Windows) : " + string.Join(", ", fautifs));
    }
}
