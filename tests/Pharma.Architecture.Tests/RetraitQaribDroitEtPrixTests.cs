namespace Pharma.Architecture.Tests;

/// <summary>
/// Tracodex Qarib, retrait par code à la caisse (décisions du titulaire du 2026-12-05) : droit « patients.retirer » donné par défaut au vendeur et au stagiaire (script 214,
/// 213 réservé). Le prix annoncé a été retiré le 2026-12-13 (Qarib ne donne jamais de prix) : voir QaribSansPrixTests.
/// </summary>
public class RetraitQaribDroitEtPrixTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    [Fact]
    public void Le_script_214_donne_le_droit_une_seule_fois_et_a_son_retour_son_test_et_sa_place_dans_l_init()
    {
        var script = Lire("database", "migration", "officine", "214_droit_retrait_vendeur_stagiaire.sql");
        Assert.Contains("r.code IN ('vendeur', 'stagiaire')", script);
        Assert.Contains("libelle = ancien", script);   // marqueur : jamais rendu après un retrait par le titulaire
        Assert.Empty(Directory.GetFiles(Path.Combine(BaseJetableM4.RacineDepot(), "database", "migration", "officine"), "213_*"));   // 213 reste réservé
        Assert.Contains("DELETE FROM role_permission", Lire("database", "migration", "officine", "retour", "214_droit_retrait_vendeur_stagiaire_retour.sql"));
        Assert.Contains("Tests 214 : OK", Lire("database", "migration", "officine", "tests", "214_droit_retrait_vendeur_stagiaire_tests.sql"));
        var seed = Lire("database", "init", "officine", "03_seed_referentiel.sql");
        Assert.Contains("('vendeur', 'patients.retirer')", seed);
        Assert.Contains("('stagiaire', 'patients.retirer')", seed);
        Assert.Contains("001 à 259", Lire("database", "init", "officine", "01_schema.sql"));   // le 215 (stock réservé) est passé depuis
        Assert.Contains("001 à 259", seed);
    }
}
