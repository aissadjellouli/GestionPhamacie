namespace Pharma.Architecture.Tests;

/// <summary>
/// Corrections du 2026-12-11 après la relecture des lots 3 (vente en instance, reste d'ordonnance) et 5 : câblage du poste et ordre des
/// verrous du serveur. Les règles elles-mêmes sont testées dans Pharma.Application.Tests, Pharma.Domain.Tests et Pharma.Infrastructure.Sql.Tests.
/// </summary>
public class CorrectionsRelectureLots3Et5Tests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), "src", .. chemin]));

    [Fact]
    public void Prise_en_instance_d_une_vente_reprise_de_l_attente_transmise_au_serveur()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        var prise = caisse[caisse.IndexOf("private async Task PrendreEnInstanceAsync()", StringComparison.Ordinal)..];
        prise = prise[..prise.IndexOf("private async Task ImprimerBonInstanceAsync()", StringComparison.Ordinal)];
        Assert.Contains("RepriseAttenteId: repriseAttenteId));", prise);
        Assert.Contains("req.RepriseAttenteId, requete.Poste()", Lire("Pharma.Api", "Endpoints", "InstancesEndpoints.cs"));
        Assert.Contains("await VentesEcritureSql.TerminerRepriseAsync(cx, tx, reprise, p.Poste, ct);", Lire("Pharma.Infrastructure", "Caisse", "VentesEnInstanceSql.cs"));
    }

    [Fact]
    public void Restes_prescrits_et_ancienne_ordonnance_gardes_par_la_mise_en_attente_et_rendus_a_la_reprise()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        var garde = caisse[caisse.IndexOf("private PanierAttenteDto PanierActuel()", StringComparison.Ordinal)..];
        garde = garde[..garde.IndexOf("DebutVente: debutVente);", StringComparison.Ordinal)];
        Assert.Contains("AncienneOrdonnance: ancienneOrdonnance,", garde);
        Assert.Contains("RestesDelivres: restesDelivres.Count > 0", garde);
        Assert.Contains("Prescrits: prescrits.Count > 0", garde);
        var rendu = caisse[caisse.IndexOf("private async Task RestaurerEnteteAsync(PanierAttenteDto p)", StringComparison.Ordinal)..];
        rendu = rendu[..rendu.IndexOf("private async Task AbandonnerAsync(", StringComparison.Ordinal)];
        Assert.Contains("ancienneOrdonnance = p.AncienneOrdonnance;", rendu);
        Assert.Contains("restesDelivres = p.RestesDelivres is { } rd", rendu);
        Assert.Contains("prescrits = p.Prescrits is { } pr", rendu);
        // L'ordonnance part avec les boîtes prescrites dès le premier aperçu d'une vente reprise (sinon refus « saisissez l'ordonnance »)
        Assert.Contains("|| (medecin is not null && PrescritsEnvoyes is { Count: > 0 });", caisse);
    }

    [Fact]
    public void La_prise_en_instance_verrouille_comme_l_encaissement_produits_puis_lots_puis_patient()
    {
        var sql = Lire("Pharma.Infrastructure", "Caisse", "VentesEnInstanceSql.cs");
        var ecrire = sql[sql.IndexOf("public async Task<PriseEcrite> EcrirePriseAsync(", StringComparison.Ordinal)..];
        var produits = ecrire.IndexOf("SELECT id FROM produit WHERE id = ANY($1) ORDER BY id FOR UPDATE", StringComparison.Ordinal);
        var lots = ecrire.IndexOf("SELECT id FROM lot WHERE id = ANY($1) ORDER BY id FOR UPDATE", StringComparison.Ordinal);
        var patient = ecrire.IndexOf("SELECT 1 FROM patient WHERE id = $1 FOR UPDATE", StringComparison.Ordinal);
        var qarib = ecrire.IndexOf("qarib_stock_libre(p.id) < 0", StringComparison.Ordinal);
        Assert.True(produits >= 0 && produits < lots && lots < patient && patient < qarib, "ordre attendu : produits, lots, patient, puis qarib_stock_libre");
    }
}
