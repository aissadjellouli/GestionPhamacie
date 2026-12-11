namespace Pharma.Cloud.Tests;

/// <summary>
/// Lot MN2 (2026-12-10, script central 118) : passage d'une officine légère au logiciel complet. Une base installée sans l'identifiant du
/// central est refusée AVANT toute signature de certificat ; un seul message de refus, qui ne dit pas lequel des cas s'applique ; la fiche
/// de la version légère est jointe à la réponse d'activation.
/// </summary>
public class ActivationPassageLegereTests
{
    private static string Racine()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "PharmaOfficine.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("racine du dépôt introuvable");
    }

    private static string Source => File.ReadAllText(Path.Combine(Racine(), "src", "Pharma.Cloud.Api", "PointsEntree.cs"));

    [Fact]
    public void Base_sans_l_identifiant_du_central_refusee_avant_la_signature()
    {
        var s = Source;
        var controle = s.IndexOf("await depot.CodePassageLegereAsync(empreinteCode, ct)", StringComparison.Ordinal);
        var signature = s.IndexOf("ac.SignerDemande(", StringComparison.Ordinal);
        Assert.True(controle > 0 && controle < signature, "le contrôle du code de passage précède la signature");
        Assert.Contains("valable.Officine != d.OfficineId && await depot.CodePassageLegereAsync", s, StringComparison.Ordinal);
        Assert.Contains("\"legere_mise_a_niveau_refusee\"", s, StringComparison.Ordinal);
    }

    [Fact]
    public void Un_seul_message_de_refus_sans_raison_devoilee()
    {
        var s = Source;
        Assert.Equal(2, s.Split("Results.Problem(RefusActivation, statusCode: 409)").Length - 1);
        Assert.DoesNotContain("code officine déjà inscrit ailleurs).\"", s, StringComparison.Ordinal);
        // Le message énumère les causes possibles sans désigner celle qui s'applique
        Assert.Contains("code déjà utilisé", Pharma.Cloud.Api.PointsEntree.RefusActivation, StringComparison.Ordinal);
        Assert.Contains("passage non préparé ou base installée sans le code d'officine", Pharma.Cloud.Api.PointsEntree.RefusActivation, StringComparison.Ordinal);
    }

    [Fact]
    public void Fiche_de_la_version_legere_jointe_a_la_reponse()
    {
        Assert.Contains("var fiche = await depot.FicheLegerePassageAsync(d.OfficineId, CancellationToken.None);", Source, StringComparison.Ordinal);
        var dto = new Pharma.Shared.ReponseActivationDto(Guid.NewGuid(), "principal", "C", "A", DateTimeOffset.UtcNow);
        Assert.Null(dto.FicheLegere);   // poste ou central plus ancien : champ absent, rien ne change
    }

    [Fact]
    public void Lecture_de_la_fiche_apres_activation_sans_exception_de_la_base()
    {
        // Revue du 2026-12-11 : le code est consommé par cloud_activer ; un incident de base ou une annulation pendant la lecture de la fiche
        // ne doit pas priver le poste de son certificat (le même code serait ensuite refusé)
        var s = Source;
        Assert.True(s.IndexOf("depot.ActiverAsync(", StringComparison.Ordinal) < s.IndexOf("depot.FicheLegerePassageAsync(", StringComparison.Ordinal));
        var depot = File.ReadAllText(Path.Combine(Racine(), "src", "Pharma.Cloud.Api", "Reception", "DepotCentral.cs"));
        var debut = depot.IndexOf("public async Task<FicheLegereDto?> FicheLegerePassageAsync", StringComparison.Ordinal);
        var fin = depot.IndexOf("public async Task<bool> ActiverAsync", debut, StringComparison.Ordinal);
        Assert.Contains("catch (NpgsqlException", depot[debut..fin], StringComparison.Ordinal);
    }
}
