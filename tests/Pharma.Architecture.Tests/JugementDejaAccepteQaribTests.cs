using Pharma.Shared;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Revue du 2026-12-06 : un jugement conforme refait après un essai que le central avait déjà accepté ne doit jamais être rendu comme « n'est plus à juger »
/// (RegleMetierException, classée « certainement non reçu » : la mise de côté serait libérée alors que le patient est prévenu).
/// Le central répond « etat » (HTTP 200) avec l'état du dossier ; le client doit tenir pour fait les états qui suivent un jugement conforme accepté.
/// </summary>
public class JugementDejaAccepteQaribTests
{
    private static string Client => File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "Synchronisation", "ClientServeurCentralHttp.Qarib.cs"));

    [Fact]
    public void Le_client_tient_pour_fait_un_jugement_conforme_dont_les_lignes_sont_deja_designees()
    {
        var c = Client;
        var debut = c.IndexOf("var dejaFait", StringComparison.Ordinal);
        Assert.True(debut > 0);
        var instruction = c[debut..c.IndexOf("if (j.Statut != \"ok\" && !dejaFait)", debut, StringComparison.Ordinal)];
        foreach (var etat in new[] { "juge_conforme", "reserve", "reserve_partiel", "complement_en_proposition" })
            Assert.Contains($"\"{etat}\"", instruction);
        // jamais « conforme » tenu pour fait quand le dossier est clos ou refusé
        Assert.DoesNotContain("\"refuse_motif\"", instruction[..instruction.IndexOf(" : j.EtatDossier", StringComparison.Ordinal)]);
    }

    [Fact]
    public void Les_etats_tenus_pour_faits_existent_dans_la_contrainte_du_central()
    {
        var script = File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "database", "migration", "cloud", "091_patient_ordonnance_reservation.sql"));
        foreach (var etat in new[] { "juge_conforme", "reserve", "reserve_partiel", "complement_en_proposition" })
            Assert.Contains($"'{etat}'", script);
    }
}
