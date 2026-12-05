using System.Text.Json;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Journaux (décision du titulaire du 2026-12-05, « les logs de Qarib doivent être gérés comme les autres ») : toutes les applications serveur
/// écrivent sous C:\Logs\Tracodex (API officine par défaut du code), 50 Mo par fichier, 3 mois de conservation, niveau Information ; aucun
/// profil de lancement n'impose de dossier personnel.
/// </summary>
public class JournauxApplicationsTests
{
    private static string Racine => BaseJetableM4.RacineDepot();

    private static JsonElement Journaux(string projet) =>
        JsonDocument.Parse(File.ReadAllText(Path.Combine(Racine, "src", projet, "appsettings.json")),
            new JsonDocumentOptions { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true }).RootElement.GetProperty("Journaux");

    [Theory]
    [InlineData("Pharma.Api", "pharma-api-", null)]
    [InlineData("Pharma.Cloud.Api", "central-api-", @"C:\Logs\Tracodex\Central")]
    [InlineData("Pharma.Cloud.Web", "central-ecrans-", @"C:\Logs\Tracodex\Central")]
    [InlineData("Pharma.Vitrine", "vitrine-", @"C:\Logs\Tracodex\Qarib")]
    [InlineData("Pharma.Patient", "patient-", @"C:\Logs\Tracodex\Qarib")]
    public void Chaque_application_a_les_memes_reglages_de_journaux(string projet, string prefixe, string? dossier)
    {
        var j = Journaux(projet);
        Assert.Equal(prefixe, j.GetProperty("Prefixe").GetString());
        Assert.Equal(50, j.GetProperty("TailleMaxMo").GetInt32());
        Assert.Equal(3, j.GetProperty("RetentionMois").GetInt32());
        Assert.Equal("Information", j.GetProperty("Niveau").GetString());
        if (dossier is null) Assert.False(j.TryGetProperty("Dossier", out _));   // API officine : C:\Logs\Tracodex\Api, défaut du code
        else Assert.Equal(dossier, j.GetProperty("Dossier").GetString());
    }

    [Fact]
    public void Aucun_profil_de_lancement_n_impose_un_dossier_de_journaux()
    {
        foreach (var f in Directory.GetFiles(Path.Combine(Racine, "src"), "launchSettings.json", SearchOption.AllDirectories)
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")))
            Assert.DoesNotContain("Journaux__Dossier", File.ReadAllText(f));
    }
}
