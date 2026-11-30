using System.Text;
using Pharma.Api.Securite;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Revue : le serveur 1 déjà retiré répond 409 signé avec l'extension lsnFinal ; le client du 2e serveur doit la lire, sinon un premier tour
/// de bascule raté empêche à jamais la promotion (plus aucun serveur n'écrit).
/// </summary>
public class RetraitServeur1ClientTests
{
    [Fact]
    public void Le_lsn_final_d_un_409_deja_ecarte_est_lu()
    {
        var corps = Encoding.UTF8.GetBytes("""{"type":"urn:pharmaofficine:erreur:deja_ecarte","title":"Déjà écarté","status":409,"code":"deja_ecarte","lsnFinal":"0/16B3748"}""");
        Assert.Equal("0/16B3748", ClientRetraitServeur1Signe.LsnDuConflit(corps));
    }

    [Theory]
    [InlineData("""{"status":409,"code":"deja_ecarte"}""")]
    [InlineData("""{"lsnFinal":""}""")]
    [InlineData("""{"lsnFinal":12}""")]
    [InlineData("pas du json")]
    [InlineData("")]
    public void Sans_lsn_lisible_aucun_lsn(string json) =>
        Assert.Null(ClientRetraitServeur1Signe.LsnDuConflit(Encoding.UTF8.GetBytes(json)));

    [Fact]
    public void Une_tache_de_fond_en_echec_n_arrete_pas_l_api()
    {
        // Revue : délai dépassé du serveur central (TaskCanceledException) dans une tâche de fond = arrêt de tout l'hôte par défaut
        var program = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "Program.cs"));
        Assert.Contains("BackgroundServiceExceptionBehavior.Ignore", program);
        var empreintes = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "Taches", "EmpreintesReferentiels.cs"));
        Assert.Contains("!stoppingToken.IsCancellationRequested)", empreintes);
    }
}
