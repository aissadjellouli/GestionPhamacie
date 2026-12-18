using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Décision du titulaire du 2026-11-24 : database/init/officine contient TOUS les scripts de mise en production (base neuve), y compris les scripts
/// d'administrateur, et il est livré avec l'API. Une installation se fait avec le seul contenu livré, sans dépôt ni copie manuelle.
/// </summary>
public class InitCompletMepTests
{
    private static string Racine => ScriptsRejouablesTests.RacineDepot();
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([Racine, .. chemin]));

    /// <summary>Scripts de mise en production attendus dans database/init/officine.</summary>
    public static readonly string[] ScriptsMep =
    [
        "01_schema.sql", "02_fuseau_horaire.sql", "03_seed_referentiel.sql",
        "04_111b_roles_integrite.sql", "05_163b_droit_identifiant_base.sql", "06_166b_droit_promotion_base.sql",
        "07_245b_connexions_visibles_sonde.sql"
    ];

    [Fact]
    public void Les_scripts_de_mise_en_production_sont_tous_dans_database_init()
    {
        var init = Directory.GetFiles(Path.Combine(Racine, "database", "init", "officine"), "*.sql").Select(Path.GetFileName).ToList();
        foreach (var s in ScriptsMep) Assert.Contains(s, init);
        // Aucun script d'administrateur de mise en production ne reste dans la suite numérotée : seul 101b (irréversible, jamais automatique)
        var horsInit = Directory.GetFiles(Path.Combine(Racine, "database", "migration", "officine"), "*.sql").Select(Path.GetFileName)
            .Where(n => Regex.IsMatch(n!, @"^\d{3}b_")).ToList();   // numéro suivi de « b_ » (« qarib_ » n'est pas un script d'administrateur)
        Assert.Equal(["101b_suppression_num_facture_chifa.sql"], horsInit);
        // Tout script « b » de l'init est attendu (un nouveau script d'administrateur doit être ajouté à la liste et aux outils de mise en production)
        Assert.All(init.Where(n => Regex.IsMatch(n!, @"^\d{3}b_")), n => Assert.Contains(n, ScriptsMep));
    }

    [Fact]
    public void Le_fuseau_de_l_init_est_identique_au_script_083()
    {
        var migration = Directory.GetFiles(Path.Combine(Racine, "database", "migration", "officine"), "083_*.sql").Single();
        Assert.Equal(CorpsSql(File.ReadAllText(migration)), CorpsSql(Lire("database", "init", "officine", "02_fuseau_horaire.sql")));
    }

    [Fact]
    public void L_api_publie_database_init_sans_clean_sql()
    {
        var projet = Lire("src", "Pharma.Api", "Pharma.Api.csproj");
        var ligne = projet.Split('\n').Single(l => l.Contains(@"database\init\officine\*.sql"));
        Assert.Contains(@"Exclude=""..\..\database\init\officine\clean.sql""", ligne);
        Assert.Contains(@"Link=""database\init\officine\%(Filename)%(Extension)""", ligne);
        Assert.Contains(@"CopyToPublishDirectory=""PreserveNewest""", ligne);
        // 101b reste exclu de la publication (irréversible) ; le filtre ne vise que « <3 chiffres>b_ » : « *b_* » retirait aussi
        // les scripts dont le nom contient « b_ » (215_qarib_…), et la livraison avait des trous dans la suite
        Assert.Contains(@"Exclude=""..\..\database\migration\officine\???b_*.sql""", projet);
    }

    [Fact]
    public void Le_filtre_de_publication_n_ecarte_que_les_scripts_administrateur_numerotes()
    {
        var dossier = Path.Combine(Racine, "database", "migration", "officine");
        var ecartes = Directory.GetFiles(dossier, "*.sql").Select(Path.GetFileName)
            .Where(n => System.Text.RegularExpressions.Regex.IsMatch(n!, @"^...b_.*\.sql$")).ToList();
        Assert.All(ecartes, n => Assert.Matches(@"^\d{3}b_", n!));
        Assert.Contains(Directory.GetFiles(dossier, "215_*.sql"), f => !System.Text.RegularExpressions.Regex.IsMatch(Path.GetFileName(f), @"^...b_"));
    }

    [Fact]
    public void Les_outils_de_mise_en_production_prennent_les_scripts_dans_database_init()
    {
        var creer = Lire("src", "Pharma.Outils", "CreerBaseOfficine.cs");
        foreach (var s in new[] { "02_fuseau_horaire.sql", "04_111b_roles_integrite.sql", "05_163b_droit_identifiant_base.sql", "06_166b_droit_promotion_base.sql", "07_245b_connexions_visibles_sonde.sql" })
            Assert.Contains($"Path.Combine(dossierInit, \"{s}\")", creer);
        Assert.DoesNotContain("083_*", creer);

        var majour = Lire("src", "Pharma.Outils", "MettreAJourBaseOfficine.cs");
        foreach (var s in new[] { "04_111b_roles_integrite.sql", "05_163b_droit_identifiant_base.sql", "06_166b_droit_promotion_base.sql", "07_245b_connexions_visibles_sonde.sql" })
            Assert.Contains($"\"{s}\")", majour);
        Assert.Contains("Path.Combine(dossierMigration, \"init\", \"officine\", nomFichier)", majour);
        Assert.Contains("Path.Combine(depot, \"database\", \"init\", \"officine\", nomFichier)", majour);

        var bascule = Lire("src", "Pharma.Outils", "BasculerPcSecours.cs");
        foreach (var s in new[] { "04_111b_roles_integrite.sql", "05_163b_droit_identifiant_base.sql", "06_166b_droit_promotion_base.sql", "07_245b_connexions_visibles_sonde.sql" })
        {
            Assert.Contains($"\"{s}\"", bascule);
            Assert.DoesNotContain($@"database\migration\officine\{s}", bascule);
        }
        Assert.Contains("Path.Combine(dossierApi, \"database\", \"init\", \"officine\", nomFichier)", bascule);
    }

    /// <summary>Corps SQL sans commentaires ni lignes vides (les en-têtes diffèrent : copie de mise en production).</summary>
    private static string CorpsSql(string texte) =>
        string.Join("\n", texte.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Length > 0 && !l.TrimStart().StartsWith("--")));
}
