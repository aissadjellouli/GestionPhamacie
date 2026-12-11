namespace Pharma.Architecture.Tests;

/// <summary>
/// « Mes réseaux » sur le poste (script central 061, proposition de design n° 9, 2026-11-29) : la LECTURE reste en lecture seule, droit de lecture des
/// réglages du réseau, pack G ; même chaîne que la confirmation du groupe ; vocabulaire commun avec le central (« Réseaux par défaut »). Depuis le « go
/// réseaux sur poste » (scripts 192 et central 066), le tableau porte aussi « Régler » (exception) et « Quitter » (mot de passe), testés dans ReseauxPosteExceptionsTests.
/// </summary>
public class MesReseauxPosteTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    [Fact]
    public void Route_locale_en_lecture_seule_avec_le_droit_des_reglages_du_reseau_sans_le_pack_G()
    {
        var source = Lire("src", "Pharma.Api", "Endpoints", "ReseauEndpoints.cs");
        var debut = source.IndexOf("g.MapGet(\"/mes-reseaux\"", StringComparison.Ordinal);
        Assert.True(debut > 0, "route GET /api/reseau/mes-reseaux introuvable");
        var bloc = source[debut..source.IndexOf("// Référentiel des communes", debut, StringComparison.Ordinal)];
        Assert.Contains("ExigerPermission(Permissions.ReseauRegler)", bloc);
        Assert.DoesNotContain("ExigerPack", bloc);   // pack G recentré (2026-12-11) : service de base
        Assert.DoesNotContain("MapPut(\"/mes-reseaux\"", source);
        Assert.DoesNotContain("MapPost(\"/mes-reseaux\"", source);
    }

    [Fact]
    public void Route_centrale_en_lecture_seule_officine_du_certificat_jamais_de_la_demande()
    {
        var source = Lire("src", "Pharma.Cloud.Api", "PointsEntree.cs");
        var debut = source.IndexOf("v1.MapGet(\"/reseau/mes-reseaux\"", StringComparison.Ordinal);
        Assert.True(debut > 0, "route GET /api/v1/reseau/mes-reseaux introuvable");
        var bloc = source[debut..source.IndexOf(".RequireRateLimiting(\"officine\");", debut, StringComparison.Ordinal)];
        Assert.Contains("await AppelantAsync(ctx, ct)", bloc);
        Assert.Contains("appelant.Officine, appelant.EmpreinteCertificat", bloc);
        Assert.Contains("no-store", bloc);
        Assert.DoesNotContain("MapPost(\"/reseau/mes-reseaux\"", source);
    }

    [Fact]
    public void Reponse_sans_identifiant_ni_nom_d_officine_ni_de_membre()
    {
        foreach (var t in new[] { typeof(Pharma.Shared.ReponseMesReseauxDto), typeof(Pharma.Shared.ReseauEntraidePosteDto), typeof(Pharma.Shared.ReseauDefautPosteDto), typeof(Pharma.Shared.MesReseauxDto) })
            Assert.DoesNotContain(t.GetProperties(), p => p.PropertyType == typeof(Guid) || p.Name.Contains("Officine", StringComparison.OrdinalIgnoreCase) && p.Name != "AutresOfficines"
                || p.Name.Contains("Membre", StringComparison.OrdinalIgnoreCase) && p.Name != "Membres" || p.Name.Contains("Nom", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Fonction_centrale_accordee_a_l_api_des_postes_seulement_officine_du_certificat()
    {
        var sql = Lire("database", "migration", "cloud", "061_reseau_poste_mes_reseaux.sql");
        Assert.Contains("SECURITY DEFINER SET search_path = public, pg_temp", sql);
        Assert.Contains("cloud_reseau_exiger_certificat(p_certificat)", sql);
        Assert.Contains("GRANT EXECUTE ON FUNCTION cloud_poste_reseau_mes_reseaux(text) TO pharma_cloud_api;", sql);
        Assert.DoesNotContain("pharma_cloud_ecrans", sql.Replace("-- ", ""), StringComparison.Ordinal);
        Assert.DoesNotContain("reseau_officine", sql);   // aucune lecture des noms ni coordonnées des officines
        Assert.True(File.Exists(Path.Combine(BaseJetableM4.RacineDepot(), "database", "migration", "cloud", "retour", "061_reseau_poste_mes_reseaux_retour.sql")));
    }

    [Fact]
    public void Poste_meme_vocabulaire_que_le_central_phrase_d_adhesion_et_message_central_injoignable()
    {
        var page = Lire("src", "Pharma.Desktop", "Composants", "Pages", "AdminReseau.razor");
        Assert.DoesNotContain("Zone géographique", page);
        Assert.Contains("Réseaux par défaut (national, région, wilaya, daïra, commune)", page);
        Assert.Contains("L’adhésion se fait au central par le titulaire (écrans du central › Réseaux).", page);
        Assert.Contains("État des réseaux indisponible (serveur central injoignable)", page);
        Assert.DoesNotContain("Zone géographique", Lire("src", "Pharma.Application", "Reseau", "ReglagesReseau.cs"));
        // Rejoindre reste au central : aucun bouton ni case d'adhésion dans le cadre (seulement Régler et Quitter)
        var cadre = page[page.IndexOf("data-zone=\"mes-reseaux\"", StringComparison.Ordinal)..page.IndexOf("@code {", StringComparison.Ordinal)];
        Assert.DoesNotContain("Rejoindre", cadre);
        Assert.DoesNotContain("Adhérer", cadre);
        Assert.DoesNotContain("type=\"checkbox\"", cadre);
    }
}
