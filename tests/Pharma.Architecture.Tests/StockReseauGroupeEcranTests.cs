using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// « Go stock réseau » (décision du titulaire du 2026-12-12, scripts 239 et central 130) : routes du poste protégées (droit et pack G),
/// rubrique « Stock du groupe » paginée par le serveur sans style en ligne, réponses « Oui » / « Majorité » hors groupe sans quantité,
/// case du groupe dans les réglages, routes du central avec l'officine du certificat.
/// </summary>
public class StockReseauGroupeEcranTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    [Fact]
    public void Routes_du_poste_exigent_le_droit_de_consulter_et_le_pack_G()
    {
        var routes = Lire("src", "Pharma.Api", "Endpoints", "ReseauEndpoints.cs");
        foreach (var route in new[] { "\"/groupe/stock/officines\"", "\"/groupe/stock\"", "\"/groupe/stock/vues\"" })
        {
            var debut = routes.IndexOf("g.MapGet(" + route, StringComparison.Ordinal);
            Assert.True(debut > 0, route);
            var bloc = routes[debut..routes.IndexOf(';', routes.IndexOf(".ExigerPack(", debut, StringComparison.Ordinal))];
            Assert.Contains(".ExigerPermission(Permissions.ReseauConsulter)", bloc);
            Assert.Contains(".ExigerPack(PacksOffre.MultiOfficines)", bloc);
        }
    }

    [Fact]
    public void Rubrique_stock_du_groupe_paginee_par_le_serveur_sans_style_en_ligne()
    {
        var ecran = Lire("src", "Pharma.Desktop", "Composants", "Pages", "ReseauStock.razor");
        var debut = ecran.IndexOf("else if (rubrique == \"stock\")", StringComparison.Ordinal);
        var fin = ecran.IndexOf("Qui a consulté mon stock <span", debut, StringComparison.Ordinal);
        Assert.True(debut > 0 && fin > debut);
        var rubrique = ecran[debut..fin];
        Assert.DoesNotContain("style=", rubrique);
        Assert.Contains("<Pagination Total=\"ps.Total\"", rubrique);
        Assert.Contains("Api.ListeStockGroupeAsync(o, filtreStock?.Trim(), page, taille)", ecran);
        // Pages vues de mon stock : même écran « Qui a consulté mon stock », paginé, sans style en ligne
        var vues = ecran[ecran.IndexOf("@if (voirVues)", StringComparison.Ordinal)..ecran.IndexOf("<Pagination Total=\"totalVues\"", StringComparison.Ordinal)];
        Assert.DoesNotContain("style=", vues);
        // Aucun prix, fournisseur, patient ni médecin dans la liste
        Assert.DoesNotMatch(new Regex("Prix|Fournisseur|Patient|Médecin"), rubrique);
    }

    [Fact]
    public void Hors_groupe_oui_ou_majorite_jamais_la_quantite()
    {
        var ecran = Lire("src", "Pharma.Desktop", "Composants", "Pages", "ReseauStock.razor");
        Assert.Contains("\"majorite\" => $\"Majorité (au moins la moitié de {demande} boîte(s))\"", ecran);
        Assert.Contains("<td>@ReponseZone(o.Resultat, z.Quantite)</td>", ecran);
        Assert.Contains("\"majorite\" => \"Majorité (au moins la moitié)\"", ecran);
        var poste = Lire("src", "Pharma.Cloud.Api", "Reseau", "ReseauPoste.cs");
        Assert.Contains("SELECT statut, nom, telephone, adresse, wilaya_code, commune, zone, distance_km, maj_le, resultat", poste);
    }

    [Fact]
    public void Case_du_groupe_dans_les_reglages_et_routes_du_central_avec_l_officine_du_certificat()
    {
        var reglages = Lire("src", "Pharma.Desktop", "Composants", "Pages", "AdminReseau.razor");
        Assert.Contains("data-champ=\"groupe_voir_tout_stock\" @bind=\"k.VoirToutStock\" /><span>Les officines du groupe peuvent voir tout mon stock</span>", reglages);
        Assert.Contains("c.Cercle == \"groupe\" && c.VoirToutStock", reglages);
        var central = Lire("src", "Pharma.Cloud.Api", "PointsEntree.cs");
        foreach (var route in new[] { "\"/reseau/groupe/stock/officines\"", "\"/reseau/groupe/stock\"", "\"/reseau/groupe/stock/vues\"" })
        {
            var debut = central.IndexOf(route, StringComparison.Ordinal);
            Assert.True(debut > 0, route);
            var bloc = central[debut..central.IndexOf(".RequireRateLimiting(\"officine\")", debut, StringComparison.Ordinal)];
            Assert.Contains("await AppelantAsync(ctx, ct)", bloc);
            Assert.Contains("appelant.Officine, appelant.EmpreinteCertificat", bloc);
            Assert.Contains("CacheControl = \"no-store\"", bloc);
        }
    }
}
