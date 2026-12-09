using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Service matériel, lot 5 (script central 108, « go lot 5 » du 2026-12-08) : écran « Matériel et service » du poste réservé au titulaire, sans
/// pack ; l'officine vient toujours du certificat (jamais de la demande) ; fonctions du poste accordées à l'API des postes seulement, fonctions de
/// l'éditeur aux écrans seulement, contrôles internes jamais accordés ; écritures de l'éditeur avec le code de confirmation ; retour arrière et
/// tests du script présents ; réponses au poste sans identifiant d'officine.
/// </summary>
public class MaterielPosteTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));
    private static string Script => Lire("database", "migration", "cloud", "108_materiel_demandes_poste.sql");

    private static string Corps(string sql, string fonction)
    {
        var debut = sql.IndexOf($"CREATE OR REPLACE FUNCTION {fonction}(", StringComparison.Ordinal);
        Assert.True(debut >= 0, fonction);
        return sql[debut..sql.IndexOf("END $$;", debut, StringComparison.Ordinal)];
    }

    [Fact]
    public void Routes_du_poste_reservees_au_titulaire_sans_pack()
    {
        var source = Lire("src", "Pharma.Api", "Endpoints", "MaterielEndpoints.cs");
        Assert.Contains("api.MapGroup(\"/materiel\").ExigerTitulaire();", source);
        Assert.Equal(2, Regex.Matches(source, @"g\.MapGet\(").Count);
        Assert.Equal(2, Regex.Matches(source, @"g\.MapPost\(").Count);
        Assert.DoesNotContain("MapPut", source);
        Assert.DoesNotContain("MapDelete", source);
        Assert.DoesNotContain("ExigerPack", source);
        Assert.Contains("api.MapMateriel();", Lire("src", "Pharma.Api", "Endpoints", "PharmaEndpoints.cs"));
        // L'écran lui-même : titulaire seulement, au menu de l'administration
        Assert.Contains("Session.A(\"role.titulaire\")", Lire("src", "Pharma.Desktop", "Composants", "Pages", "AdminMateriel.razor"));
        Assert.Contains("(\"admin/materiel\", \"role.titulaire\")", Lire("src", "Pharma.Desktop", "Composants", "Mise", "NavAdmin.razor"));
    }

    [Fact]
    public void Routes_centrales_officine_du_certificat_jamais_de_la_demande()
    {
        var routes = Lire("src", "Pharma.Cloud.Api", "Materiel", "MaterielRoutes.cs");
        Assert.Equal(5, Regex.Matches(routes, @"v1\.Map(Get|Post)\(""/materiel").Count);
        Assert.Equal(5, Regex.Matches(routes, @"\.RequireRateLimiting\(""officine""\)").Count);
        Assert.Equal(5, Regex.Matches(routes, @"a\.Officine, a\.EmpreinteCertificat").Count);
        Assert.Contains("no-store", routes);
        Assert.Contains("Materiel.MaterielRoutes.Mapper(v1, AppelantAsync);", Lire("src", "Pharma.Cloud.Api", "PointsEntree.cs"));
        // Les corps envoyés par le poste ne portent pas l'officine
        foreach (var t in new[] { typeof(Pharma.Shared.DemandeDevisMaterielCentralDto), typeof(Pharma.Shared.SignalementMaterielCentralDto),
                     typeof(Pharma.Shared.EcranMaterielDto), typeof(Pharma.Shared.EtatMaterielDto), typeof(Pharma.Shared.ElementSuiviMaterielDto),
                     typeof(Pharma.Shared.MaterielPoseDto), typeof(Pharma.Shared.ElementOffreMaterielDto) })
            Assert.DoesNotContain(t.GetProperties(), p => p.PropertyType == typeof(Guid) || p.Name.Contains("Officine", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Fonctions_du_poste_par_le_certificat_et_fonctions_de_l_editeur_par_la_session()
    {
        var sql = Script;
        var poste = Regex.Matches(sql, @"CREATE OR REPLACE FUNCTION (cloud_poste_materiel_[a-z_]+)\(").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Equal(7, poste.Count);
        foreach (var f in poste)
        {
            var corps = Corps(sql, f);
            Assert.Contains("SECURITY DEFINER SET search_path = public, pg_temp", corps);
            Assert.Contains("cloud_reseau_exiger_certificat(p_certificat)", corps);
        }
        var ecrans = Regex.Matches(sql, @"CREATE OR REPLACE FUNCTION (cloud_ecran_matdemande_[a-z_]+)\(").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Equal(6, ecrans.Count);
        foreach (var f in ecrans)
        {
            var corps = Corps(sql, f);
            Assert.Contains("SECURITY DEFINER SET search_path = public, pg_temp", corps);
            Assert.Contains("cloud_ecran_editeur(p_empreinte_jeton)", corps);
        }
        foreach (var f in new[] { "cloud_ecran_matdemande_devis", "cloud_ecran_matdemande_classer" })
            Assert.Contains("cloud_ecran_controler_code(", Corps(sql, f));
    }

    [Fact]
    public void Droits_accordes_par_famille_contrôles_internes_jamais_accordes_retour_et_tests_presents()
    {
        var sql = Script;
        Assert.Contains("GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api", sql);
        Assert.Contains("GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans", sql);
        Assert.DoesNotContain("GRANT SELECT", sql);
        Assert.DoesNotContain("GRANT INSERT", sql);
        Assert.DoesNotContain("GRANT UPDATE", sql);
        Assert.Contains("ENABLE ROW LEVEL SECURITY", sql);
        // Droits par préfixe : poste à l'API des postes, éditeur aux écrans ; contrôles internes (cloud_materiel_…) seulement retirés à PUBLIC
        Assert.Contains(@"p.proname LIKE 'cloud\_poste\_materiel\_%' LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_api', f);", sql.Replace("\r\n", "\n"));
        Assert.Contains(@"p.proname LIKE 'cloud\_ecran\_matdemande\_%' LOOP
        EXECUTE format('REVOKE ALL ON FUNCTION %s FROM PUBLIC', f);
        EXECUTE format('GRANT EXECUTE ON FUNCTION %s TO pharma_cloud_ecrans', f);", sql.Replace("\r\n", "\n"));
        Assert.Equal(2, Regex.Matches(sql, "GRANT EXECUTE").Count);
        var internes = Regex.Matches(sql, @"CREATE OR REPLACE FUNCTION (cloud_materiel_[a-z_]+)\(").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Equal(3, internes.Count);
        foreach (var i in internes) Assert.Contains($"'{i}'", sql[sql.IndexOf("DO $droits_fonctions$", StringComparison.Ordinal)..]);
        foreach (var nom in new[] { Path.Combine("retour", "108_materiel_demandes_poste_retour.sql"), Path.Combine("tests", "108_materiel_demandes_poste_tests.sql") })
            Assert.True(File.Exists(Path.Combine(BaseJetableM4.RacineDepot(), "database", "migration", "cloud", nom)), nom);
    }
}
