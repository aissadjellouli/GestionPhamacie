namespace Pharma.Architecture.Tests;

/// <summary>
/// Indications thérapeutiques pour le conseil au comptoir (lot C, 2026-12-01) : écran « Produits de l'indication » réservé au droit de
/// créer au catalogue, pastille-filtre de la caisse (indicationId) et mention « Indication : … » sur les lignes trouvées par indication.
/// </summary>
public class IndicationsComptoirTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), "src", .. chemin]));

    [Fact]
    public void Les_routes_de_l_ecran_exigent_le_droit_de_creer_au_catalogue_et_la_pastille_celui_de_vendre()
    {
        var routes = Lire("Pharma.Api", "Endpoints", "IndicationsEndpoints.cs");
        foreach (var route in new[] { "\"/indications/{id:long}/produits\"", "\"/indications/{id:long}/apercu-dci\"", "\"/indications/{id:long}/produits/retrait\"" })
        {
            var i = routes.IndexOf(route, StringComparison.Ordinal);
            Assert.True(i > 0, route);
            var suite = routes[i..];
            Assert.StartsWith(".ExigerPermission(Permissions.CatalogueCreer)", suite[suite.IndexOf(".ExigerPermission", StringComparison.Ordinal)..]);
        }
        var caisse = routes[routes.IndexOf("\"/caisse/indications\"", StringComparison.Ordinal)..];
        Assert.StartsWith(".ExigerPermission(Permissions.CaisseVendre, Permissions.StockConsulter)", caisse[caisse.IndexOf(".ExigerPermission", StringComparison.Ordinal)..]);
    }

    [Fact]
    public void La_caisse_propose_la_pastille_et_affiche_l_indication_trouvee()
    {
        var caisse = Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
        Assert.Contains("Api.RechercherAuComptoirAsync(TexteRecherche, SuggestionsMax + 1, filtreIndication)", caisse);
        Assert.Contains("aria-pressed=\"@(filtreIndication == ie.Id ? \"true\" : \"false\")\"", caisse);
        Assert.Contains("if (filtreIndication is { } f && exacte?.Id != f) filtreIndication = null;", caisse);   // le filtre tombe avec le texte
        // Mention sur les lignes en stock ET en rupture
        Assert.Equal(2, caisse.Split("<span class=\"mention-indication\"> · Indication : @ind</span>").Length - 1);
        var endpoint = Lire("Pharma.Api", "Endpoints", "CatalogueEndpoints.cs");
        Assert.Contains("c.MoinsCher?.VersDto(), c.Produit.Indication)", endpoint);
    }

    [Fact]
    public void L_ecran_des_produits_est_atteint_depuis_la_liste_des_indications()
    {
        var liste = Lire("Pharma.Desktop", "Composants", "Pages", "AdminIndications.razor");
        Assert.Contains("href=\"@($\"admin/indications/{i.Id}/produits\")\"", liste);
        var ecran = Lire("Pharma.Desktop", "Composants", "Pages", "AdminProduitsIndication.razor");
        Assert.Contains("@page \"/admin/indications/{IndicationId:long}/produits\"", ecran);
        Assert.Contains("<NavAdmin Actif=\"admin/indications\" />", ecran);
        Assert.Contains("<Pagination ", ecran);
    }
}
