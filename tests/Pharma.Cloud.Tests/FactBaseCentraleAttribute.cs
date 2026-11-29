using Npgsql;

namespace Pharma.Cloud.Tests;

/// <summary>
/// Test qui exige une base centrale jetable (psql trouvé, serveur joignable, compte avec CREATEDB). Sinon le test est IGNORÉ avec la raison
/// (visible dans le résultat de la suite), jamais vert en silence. Avec PHARMA_EXIGER_BASE=1 il n'est pas ignoré : sans base, il ÉCHOUE
/// (<c>Assert.NotNull(base)</c> dans le test). Même principe que FactSql de Pharma.Infrastructure.Sql.Tests.
/// </summary>
internal sealed class FactBaseCentraleAttribute : FactAttribute
{
    public const string VariableExiger = "PHARMA_EXIGER_BASE";
    private static readonly Lazy<string?> Raison = new(() => DescendantsMutuV1Tests.BaseCentraleJetable.Indisponibilite());

    public FactBaseCentraleAttribute()
    {
        if (Raison.Value is { } raison && Environment.GetEnvironmentVariable(VariableExiger) != "1")
            Skip = "PostgreSQL indisponible, test ignoré : " + raison;
    }
}
