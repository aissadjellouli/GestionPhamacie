namespace Pharma.Architecture.Tests;

/// <summary>
/// Revue du 2026-12-17 (paie et avances du personnel) : les copies des reçus d'avance et des états des salaires ouvertes au poste sont
/// effacées au lancement et à chaque fermeture de session ; le panneau « Verser une avance » n'est proposé que sur le mois en cours.
/// </summary>
public class PersonnelConfidentialiteTests
{
    private static string Lire(params string[] chemin) =>
        File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", .. chemin]));

    [Fact]
    public void Copies_des_salaires_effacees_au_lancement_et_a_la_fermeture_de_session()
    {
        var documents = Lire("Services", "Documents.cs");
        Assert.Contains("TypesConfidentiels = [\"Personnel\"]", documents, StringComparison.Ordinal);
        Assert.Contains("Documents.EffacerCopiesConfidentielles();", Lire("App.xaml.cs"), StringComparison.Ordinal);
        var api = Lire("Services", "ApiClient.cs");
        var fermer = api[api.IndexOf("public void Fermer(string? motif = null", StringComparison.Ordinal)..];
        fermer = fermer[..fermer.IndexOf("Changee?.Invoke();", StringComparison.Ordinal)];
        Assert.Contains("Documents.EffacerCopiesConfidentielles();", fermer, StringComparison.Ordinal);
    }

    [Fact]
    public void Avance_proposee_seulement_sur_le_mois_en_cours()
    {
        var page = Lire("Composants", "Pages", "Personnel.razor");
        var panneau = page[page.IndexOf("<h2 id=\"t-avance\">", StringComparison.Ordinal)..page.IndexOf("@onclick=\"AvancerAsync\"", StringComparison.Ordinal)];
        Assert.Contains("@if (!MoisCourantAffiche)", panneau, StringComparison.Ordinal);
        Assert.Contains("donnees.Mois == mc", page, StringComparison.Ordinal);
    }
}
