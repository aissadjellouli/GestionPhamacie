using Pharma.Api.Securite;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Revue : en mode relais, une requête partie vers le serveur 1 dont la réponse est perdue ne doit jamais être présentée au poste comme
/// « rien n'est parti » (503) : le poste pourrait encaisser une seconde fois. Seule une connexion jamais établie vaut « rien n'est parti ».
/// </summary>
public class RelaisIssueInconnueTests
{
    [Theory]
    [InlineData(HttpRequestError.ConnectionError)]
    [InlineData(HttpRequestError.NameResolutionError)]
    [InlineData(HttpRequestError.SecureConnectionError)]
    public void Connexion_jamais_etablie_rien_n_est_parti(HttpRequestError erreur) =>
        Assert.True(RelaisVeille.RienParti(new HttpRequestException(erreur, "essai")));

    [Fact]
    public void Connexion_coupee_apres_l_envoi_issue_inconnue()
    {
        Assert.False(RelaisVeille.RienParti(new HttpRequestException(HttpRequestError.ResponseEnded, "essai")));
        Assert.False(RelaisVeille.RienParti(new IOException("coupure")));
        Assert.False(RelaisVeille.RienParti(new HttpRequestException("sans détail")));
    }

    [Fact]
    public void Le_poste_reconnait_le_code_du_relais()
    {
        var api = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", "Services", "ApiClient.cs"));
        Assert.Contains($"CodeIssueInconnue = \"{RelaisVeille.CodeIssueInconnue}\"", api);
    }
}
