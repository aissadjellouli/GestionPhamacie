using Npgsql;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Test qui exige la base de développement (connexion de PHARMA_TEST_CNX ou de appsettings, scripts voulus passés) : la sonde SQL doit rendre
/// vrai. Sinon le test est IGNORÉ avec la raison (visible dans le résultat de la suite), jamais vert en silence. Avec PHARMA_EXIGER_BASE=1
/// il n'est pas ignoré : sans base, il ÉCHOUE (<c>Assert.NotNull(cx)</c> dans le test). Même principe que FactSql de Pharma.Infrastructure.Sql.Tests.
/// </summary>
internal sealed class FactBaseAttribute : FactAttribute
{
    public const string VariableExiger = "PHARMA_EXIGER_BASE";

    /// <summary>Script 111 passé (table d'essai de la chaîne d'intégrité).</summary>
    public const string SondeIntegrite = "SELECT to_regclass('integrite_essai') IS NOT NULL";

    /// <summary>Script du journal des ventes passé et base avec des lots.</summary>
    public const string SondeJournalVentes = "SELECT to_regclass('journal_vente') IS NOT NULL AND EXISTS (SELECT 1 FROM lot)";

    /// <summary>Script 117 passé et base avec des lots.</summary>
    public const string SondeRegistre = "SELECT to_regclass('journal_registre_psychotrope') IS NOT NULL AND EXISTS (SELECT 1 FROM lot)";

    private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, string?> Raisons = new();

    public FactBaseAttribute(string sonde)
    {
        if (Raisons.GetOrAdd(sonde, Indisponibilite) is { } raison && Environment.GetEnvironmentVariable(VariableExiger) != "1")
            Skip = "Base de test indisponible, test ignoré : " + raison;
    }

    /// <summary>Null si la base répond et que la sonde est vraie ; sinon la raison, en une phrase.</summary>
    private static string? Indisponibilite(string sonde)
    {
        try
        {
            using var cx = new NpgsqlConnection(new NpgsqlConnectionStringBuilder(BaseDeTest.ChaineConnexion()) { Timeout = 5 }.ConnectionString);
            cx.Open();
            using var cmd = new NpgsqlCommand(sonde, cx);
            return cmd.ExecuteScalar() is true ? null : "scripts de la base non passés sur cette base (ou base sans lot).";
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or IOException or KeyNotFoundException or System.Text.Json.JsonException or DirectoryNotFoundException)
        {
            return "base injoignable ou connexion introuvable (" + e.GetType().Name + ").";
        }
    }
}

/// <summary>Connexion à la base de développement des tests SQL de cette suite (même règle que les anciens OuvrirAsync des tests).</summary>
internal static class BaseDeTest
{
    public static string ChaineConnexion()
    {
        if (Environment.GetEnvironmentVariable("PHARMA_TEST_CNX") is { Length: > 0 } cnx) return cnx;
        // Le mot de passe de développement est dans appsettings.Development.json (ignoré par git), sinon appsettings.json
        var dossierApi = Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api");
        var appsettings = Path.Combine(dossierApi, "appsettings.Development.json");
        if (!File.Exists(appsettings)) appsettings = Path.Combine(dossierApi, "appsettings.json");
        using var doc = System.Text.Json.JsonDocument.Parse(File.ReadAllText(appsettings), new System.Text.Json.JsonDocumentOptions { CommentHandling = System.Text.Json.JsonCommentHandling.Skip });
        return doc.RootElement.GetProperty("ConnectionStrings").GetProperty("Pharmacie").GetString()!;
    }
}
