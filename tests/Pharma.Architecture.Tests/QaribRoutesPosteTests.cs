namespace Pharma.Architecture.Tests;

/// <summary>
/// API locale Qarib du poste : routes de proposition d'officine, de compléments et d'activation. Chaque route exige son droit « patients.* » ; les DTO
/// vivent dans Pharma.Shared (pas dans le poste) ; la lecture du QR ne laisse ni le jeton ni le téléphone dans les journaux ou les traces.
/// </summary>
public class QaribRoutesPosteTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));
    private static string Endpoints() => Lire("src", "Pharma.Api", "Endpoints", "PatientsQaribEndpoints.cs");

    [Theory]
    [InlineData("g.MapGet($\"/demandes/{IdDossier}/officines-proposables\"", "PatientsJuger")]
    [InlineData("g.MapPost($\"/demandes/{IdDossier}/proposer\"", "PatientsJuger")]
    [InlineData("g.MapGet(\"/complements\"", "PatientsCompleter")]
    [InlineData("g.MapPost($\"/complements/{IdComplement}/repondre\"", "PatientsCompleter")]
    [InlineData("g.MapPost(\"/activation/lire\"", "PatientsActiver")]
    [InlineData("g.MapPost(\"/activation/decider\"", "PatientsActiver")]
    public void Chaque_route_du_complement_et_de_l_activation_exige_son_droit(string route, string droit)
    {
        var source = Endpoints();
        var debut = source.IndexOf(route, StringComparison.Ordinal);
        Assert.True(debut > 0, $"Route absente : {route}");
        var fin = source.IndexOf(".ExigerPermission(", debut, StringComparison.Ordinal);
        var suivante = source.IndexOf("        g.Map", debut + route.Length, StringComparison.Ordinal);
        Assert.True(fin > 0 && (suivante < 0 || fin < suivante), $"Route sans droit : {route}");
        Assert.StartsWith($".ExigerPermission(Permissions.{droit})", source[fin..], StringComparison.Ordinal);
    }

    [Fact]
    public void Les_dto_du_complement_et_de_l_activation_sont_dans_Pharma_Shared_et_plus_dans_le_poste()
    {
        var shared = Lire("src", "Pharma.Shared", "DtosQarib.cs");
        var poste = Lire("src", "Pharma.Desktop", "Services", "QaribComplements.cs");
        foreach (var dto in new[] { "OfficineProposableQaribDto", "PropositionsQaribDto", "ProposerQaribRequete", "LigneComplementQaribDto", "ComplementQaribDto",
                     "ReponseComplementQaribRequete", "LireActivationQaribRequete", "ActivationQaribLueDto", "DeciderActivationQaribRequete" })
        {
            Assert.Contains($"public sealed record {dto}(", shared);
            Assert.DoesNotContain($"record {dto}(", poste);
        }
    }

    [Fact]
    public void Le_client_du_central_porte_les_six_operations_et_l_implementation_absente_les_refuse()
    {
        var ports = Lire("src", "Pharma.Application", "Patients", "Qarib", "PortsQarib.cs");
        var absent = Lire("src", "Pharma.Infrastructure", "Patients", "Qarib", "CleQaribFichier.cs");
        foreach (var operation in new[] { "OfficinesProposablesAsync", "ProposerAsync", "ComplementsAsync", "RepondreComplementAsync", "LireActivationAsync", "ConfirmerActivationAsync" })
        {
            Assert.Contains(operation, ports);
            Assert.Contains($"{operation}(", absent);
        }
        // Les 6 opérations de la relève et du jugement (L1), les 6 de ce volet et les 4 du retrait par code et de l'accusé d'effacement (E3) : toutes répondent « service absent » (404 du central)
        // + les 2 des réservations (ticket de préparation et annulation sans encaissement, 2026-12-05) : 18
        // + la lecture des réservations terminées (statistiques, script central 101, 2026-12-06)
        Assert.Equal(20, absent.Split("=> throw Absent();").Length - 1);
    }
}
