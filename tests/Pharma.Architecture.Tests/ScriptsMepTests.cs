using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Scripts de mise en production scripts/mep (base neuve d'officine, mise à jour, serveur central) : garde-fous vérifiés
/// sur le contenu des scripts, sans jamais les exécuter (docs/scripts-base-de-donnees.md).
/// </summary>
public partial class ScriptsMepTests
{
    private static readonly string[] Scripts = ["00_creer_base_officine.ps1", "mettre_a_jour_base_officine.ps1", "00_creer_base_centrale.ps1"];

    private static string RacineDepot()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([RacineDepot(), .. chemin]));

    private static readonly string[] RangesAvecInit = ["00_creer_base_officine.ps1", "mettre_a_jour_base_officine.ps1", "00_creer_base_centrale.ps1"];

    private static string DossierInit(string nom) => nom == "00_creer_base_centrale.ps1" ? "cloud" : "officine";

    /// <summary>Les deux scripts de l'init officine sont rangés avec leur init (database/init/officine), les autres dans scripts/mep.</summary>
    private static string Mep(string nom) => RangesAvecInit.Contains(nom) ? Lire("database", "init", DossierInit(nom), nom) : Lire("scripts", "mep", nom);

    /// <summary>Logique des scripts livrés en officine (décision du 2026-11-29, « scripts illisibles ») : elle vit dans le projet Pharma.Outils, le .ps1 n'est qu'un appel.</summary>
    private static string Outil(string nom) => Lire("src", "Pharma.Outils", nom);

    private static IEnumerable<string> TousLesFichiersMep() => Directory.GetFiles(Path.Combine(RacineDepot(), "scripts", "mep"), "*.ps1")
        .Concat(RangesAvecInit.Select(n => Path.Combine(RacineDepot(), "database", "init", DossierInit(n), n)));

    /// <summary>Code sans l'aide en bloc (&lt;# … #&gt;) ni les lignes de commentaire.</summary>
    private static string Code(string texte) =>
        string.Join('\n', BlocAide().Replace(texte, "").Split('\n').Where(l => !l.TrimStart().StartsWith('#')));

    [GeneratedRegex(@"<#.*?#>", RegexOptions.Singleline)]
    private static partial Regex BlocAide();

    [Fact]
    public void Les_trois_scripts_et_les_outils_existent_avec_une_aide_complete()
    {
        foreach (var nom in Scripts)
        {
            var texte = Mep(nom);
            Assert.StartsWith("<#", texte.TrimStart('\uFEFF'));
            foreach (var rubrique in new[] { ".SYNOPSIS", ".DESCRIPTION", ".PARAMETER Base", ".EXAMPLE" })
                Assert.True(texte.Contains(rubrique), $"{nom} : l'aide doit contenir {rubrique}.");
        }
        Assert.True(File.Exists(Path.Combine(RacineDepot(), "scripts", "mep", "outils_mep.ps1")));
    }

    [Fact]
    public void Aucun_mot_de_passe_en_parametre_ni_en_clair()
    {
        foreach (var fichier in TousLesFichiersMep())
        {
            var texte = File.ReadAllText(fichier);
            var nom = Path.GetFileName(fichier);
            // Aucun paramètre dont le nom évoque un mot de passe
            Assert.DoesNotMatch(@"(?im)^\s*(\[Parameter[^\]]*\]\s*)?\[(string|securestring)\]\s*\$\w*(MotDePasse|Password|Passwd|Mdp|Pwd|Secret)\w*\s*[,=)]?", Code(texte).Split("Invoke-Principal")[0]);
            // Aucune valeur de mot de passe écrite dans le script
            Assert.DoesNotMatch(@"PGPASSWORD\s*=\s*[""'][^""'$]", texte);
            Assert.DoesNotContain("pharma_dev", texte);
            Assert.DoesNotContain("PGPASSFILE=", texte);
            Assert.DoesNotMatch(@"(?i)Out-File|Set-Content|Add-Content|>\s*\S*\.(txt|pgpass|conf)", Code(texte));
        }
        var outils = Mep("outils_mep.ps1");
        Assert.Contains("Read-Host $Invite -AsSecureString", outils);
        Assert.Contains("$env:PGPASSWORD = $script:MotsDePasse[$Compte]", outils);   // PGPASSWORD seulement dans le processus
        Assert.Contains("\"-w\", \"-X\"", outils);                                    // jamais d'invite interactive de psql
    }

    [Fact]
    public void Jamais_de_suppression_de_base()
    {
        foreach (var fichier in TousLesFichiersMep())
        {
            var texte = File.ReadAllText(fichier);
            Assert.DoesNotMatch(@"(?i)DROP\s+DATABASE", texte);
            Assert.DoesNotMatch(@"(?i)dropdb", texte);
            Assert.DoesNotMatch(@"(?i)\bclean\.sql\b", Code(texte));
            Assert.DoesNotMatch(@"(?i)Remove-Item[^\n]*\.(dump|sql)", Code(texte));
        }
        // Une base existante est refusée
        Assert.Contains("existe déjà", Mep("00_creer_base_officine.ps1"));
        Assert.Contains("contient déjà des tables centrales", Mep("00_creer_base_centrale.ps1"));
    }

    [Fact]
    public void Le_script_101b_n_est_jamais_execute_par_les_scripts_mep()
    {
        foreach (var fichier in TousLesFichiersMep())
        {
            var texte = File.ReadAllText(fichier);
            Assert.DoesNotContain("101b_", texte);
            Assert.DoesNotContain("suppression_num_facture", texte);
            foreach (var ligne in Code(texte).Split('\n').Where(l => l.Contains("101b")))
                Assert.DoesNotMatch(@"Invoke-Psql|-f\b|Join-Path|FullName|Get-ChildItem", ligne);
        }
        Assert.Contains("101b", Mep("mettre_a_jour_base_officine.ps1"));   // documenté : « jamais lancé »
    }

    [Fact]
    public void Le_motif_de_selection_couvre_001_a_la_derniere_et_exclut_les_scripts_b()
    {
        var outils = Mep("outils_mep.ps1");
        Assert.Contains(@"-match '^\d{3}_'", outils);
        var motif = new Regex(@"^\d{3}_");

        foreach (var dossier in new[] { "officine", "cloud" })
        {
            var tous = Directory.GetFiles(Path.Combine(RacineDepot(), "database", "migration", dossier), "*.sql").Select(Path.GetFileName).OfType<string>().ToList();
            var choisis = tous.Where(n => motif.IsMatch(n)).Order(StringComparer.Ordinal).ToList();
            Assert.DoesNotContain(choisis, n => Regex.IsMatch(n, @"^\d{3}b"));
            Assert.Equal(tous.Where(n => Regex.IsMatch(n, @"^\d{3}[^_]")).Count(), tous.Count - choisis.Count);   // seuls les « b » sont exclus
            Assert.Equal("001", choisis[0][..3]);
            if (dossier == "officine")
            {
                Assert.Contains(choisis, n => n.StartsWith("100_"));       // au-delà de 099
                Assert.Contains(choisis, n => n.StartsWith("139_"));
                Assert.DoesNotContain(choisis, n => n.StartsWith("101b") || n.StartsWith("111b"));
                Assert.DoesNotContain(choisis, n => n.StartsWith("163b") || n.StartsWith("166b") || n.StartsWith("245b"));
                Assert.Contains(tous, n => n.StartsWith("101b_"));          // le seul script « b » de la suite existe bien et est exclu
                var init = Directory.GetFiles(Path.Combine(RacineDepot(), "database", "init", "officine"), "*.sql").Select(Path.GetFileName).OfType<string>().ToList();
                Assert.Contains(init, n => n.StartsWith("04_111b_"));          // scripts « b » de mise en production : dans database/init/officine
                Assert.Contains(init, n => n.StartsWith("05_163b_"));
                Assert.Contains(init, n => n.StartsWith("06_166b_"));
                Assert.Contains(init, n => n.StartsWith("07_245b_"));
            }
        }

        // Outil de développement : même motif, plus l'ancien « ^0\d{2}_ » qui s'arrêtait à 099
        var dev = Lire("scripts", "initialiser_base_locale.ps1");
        Assert.Contains(@"-match ""^\d{3}_""", dev);
        Assert.DoesNotContain(@"^0\d{2}_", dev);
        Assert.DoesNotContain(@"-Filter ""0*.sql""", dev);
    }

    [Fact]
    public void Le_script_033_est_hors_transaction()
    {
        // 033 contient CREATE INDEX CONCURRENTLY : interdit dans une transaction ; c'est le seul script concerné
        var scriptsIndexEnLigne = Directory.GetFiles(Path.Combine(RacineDepot(), "database", "migration", "officine"), "*.sql")
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"(?im)^\s*CREATE\s+(UNIQUE\s+)?INDEX\s+CONCURRENTLY"))
            .Select(Path.GetFileName).ToList();
        Assert.Equal(["033_index_performance.sql"], scriptsIndexEnLigne);

        foreach (var fichier in TousLesFichiersMep())
        {
            var code = Code(File.ReadAllText(fichier));
            Assert.DoesNotContain("--single-transaction", code);
            Assert.DoesNotMatch(@"""-1""", code);
            Assert.DoesNotMatch(@"\\i\s", code);
        }
        // Un appel psql par script, avec -f, jamais un fichier regroupé dans BEGIN … COMMIT
        var maj = Outil("MettreAJourBaseOfficine.cs");
        Assert.Contains("[\"-f\", s.FullName]", maj);
        Assert.DoesNotMatch(@"(?i)BEGIN;\s*""\s*\+|\bCOMMIT;", maj);
        Assert.DoesNotContain("--single-transaction", maj);
    }

    [Fact]
    public void Chaque_script_accepte_WhatIf()
    {
        foreach (var nom in Scripts)
        {
            var texte = Mep(nom);
            Assert.Matches(@"\[CmdletBinding\([^)]*SupportsShouldProcess\s*=\s*\$true", texte);
            if (nom == "00_creer_base_centrale.ps1")
            {
                Assert.Contains("$PSCmdlet.ShouldProcess(", texte);
                Assert.Contains("-Simulation $WhatIfPreference", texte);
            }
        }
        // Scripts d'officine : le .ps1 transmet -WhatIf, la commande de l'outil s'exécute alors en simulation (rien n'est créé ni joué)
        foreach (var commande in new[] { "CreerBaseOfficine.cs", "MettreAJourBaseOfficine.cs" })
        {
            Assert.Contains("\"WhatIf\"", Outil(commande));
            Assert.Contains("pg.Initialiser(a.Texte(\"PgBin\"), hote, port, simulation)", Outil(commande));
        }
    }

    [Fact]
    public void L_entete_d_init_est_controle_avant_toute_creation()
    {
        var outils = Mep("outils_mep.ps1");
        Assert.Contains("function Test-EnteteInit", outils);
        Assert.Contains(@"""001 \u00e0 """, outils);

        var neuve = Outil("CreerBaseOfficine.cs");
        var posControle = neuve.IndexOf("ControlerEnteteInit(schema", StringComparison.Ordinal);
        Assert.True(posControle > 0);
        Assert.Contains("ControlerEnteteInit(seed", neuve);
        Assert.True(posControle < neuve.IndexOf("CREATE DATABASE", StringComparison.Ordinal), "Le contrôle de l'en-tête doit précéder la création de la base.");
        Assert.True(posControle < neuve.IndexOf("DemanderMotDePasse", StringComparison.Ordinal), "Le contrôle de l'en-tête ne doit demander aucun mot de passe.");
        Assert.Contains("\"001 à \"", Outil("Postgres.cs"));

        // Les en-têtes réels du dépôt sont à jour (le test ScriptsInitTests le vérifie aussi côté SQL)
        var dernier = Directory.GetFiles(Path.Combine(RacineDepot(), "database", "migration", "officine"), "*.sql")
            .Select(f => Path.GetFileName(f)).Where(n => Regex.IsMatch(n, @"^\d{3}_")).Order(StringComparer.Ordinal).Last()[..3];
        Assert.Contains($"001 à {dernier}", Lire("database", "init", "officine", "01_schema.sql"));
        Assert.Contains($"001 à {dernier}", Lire("database", "init", "officine", "03_seed_referentiel.sql"));
    }

    [Fact]
    public void Arret_sur_erreur_partout_et_code_de_sortie_non_nul()
    {
        var outils = Mep("outils_mep.ps1");   // utilisé par le serveur central (non livré)
        Assert.Contains("ON_ERROR_STOP=1", outils);
        Assert.Contains("exit 1", outils);
        var central = Mep("00_creer_base_centrale.ps1");
        Assert.Contains("$ErrorActionPreference = \"Stop\"", central);
        Assert.Contains("Invoke-Principal", central);
        Assert.DoesNotMatch(@"&\s*\$(script:)?Psql\b", Code(central));
        // Scripts d'officine (outil compilé) : ON_ERROR_STOP partout, code de retour 1 en cas d'échec, aucun psql lancé hors de PsqlAsync
        var pg = Outil("Postgres.cs");
        Assert.Contains("ON_ERROR_STOP=1", pg);
        Assert.Contains("return 1;", pg);
        foreach (var commande in new[] { "CreerBaseOfficine.cs", "MettreAJourBaseOfficine.cs" })
        {
            Assert.Contains("PrincipalAsync", Outil(commande));
            Assert.DoesNotContain("pg.Psql,", Outil(commande));
        }
    }

    [Fact]
    public void Mise_a_jour_sauvegarde_controle_service_et_conflits_chifa_avant_101()
    {
        var maj = Outil("MettreAJourBaseOfficine.cs");
        Assert.Contains("\"-Fc\"", maj);
        Assert.Contains("--list", maj);
        Assert.Contains("Tracodex API", maj);
        Assert.Contains("ContinuerMalgreConflitsChifa", maj);
        var posDump = maj.IndexOf("\"-Fc\", \"-f\"", StringComparison.Ordinal);
        Assert.True(posDump > 0 && posDump < maj.IndexOf("Rejeu des scripts numérotés", StringComparison.Ordinal), "La sauvegarde précède le rejeu.");
        Assert.True(maj.IndexOf("LireConflitsChifaAsync(pg, baseNom", StringComparison.Ordinal) < maj.IndexOf("[\"-f\", s.FullName], ct, RoleProprietaire)", StringComparison.Ordinal));
        Assert.Contains("SET ROLE", Outil("Postgres.cs"));
        Assert.Contains("[À VÉRIFIER]", maj);   // méthode SET ROLE non validée par un essai avec le superutilisateur
    }

    [Fact]
    public void Mise_a_jour_rejoue_toujours_depuis_001_sans_depart_automatique()
    {
        var script = Mep("mettre_a_jour_base_officine.ps1");
        var maj = Outil("MettreAJourBaseOfficine.cs");
        // Départ à 101 supprimé : toute la suite se rejoue sur une base à jour (scripts rejouables, ScriptsRejouablesTests)
        Assert.DoesNotContain("depart = 101", maj);
        Assert.DoesNotContain("marqueur101", maj);
        Assert.Contains("var depart = scriptDepart > 0 ? scriptDepart : 1;", maj);
        // Le paramètre manuel reste, documenté comme réservé aux incidents
        Assert.Contains("[int]$ScriptDepart = 0", Code(script));
        Assert.Contains("n'utiliser qu'en cas d'incident", script);
    }

    [Fact]
    public void Le_central_passe_les_scripts_cloud_dans_l_ordre_et_les_tests_en_option()
    {
        var central = Mep("00_creer_base_centrale.ps1");
        Assert.Contains(@"database\migration\cloud", central);
        Assert.Contains("[switch]$AvecTests", central);
        Assert.Contains("Suite des scripts cloud interrompue", central);   // contrôle de continuité 001 à NNN
        var cloud = Directory.GetFiles(Path.Combine(RacineDepot(), "database", "migration", "cloud"), "*.sql").Select(f => Path.GetFileName(f)).Order(StringComparer.Ordinal).ToList();
        for (var i = 0; i < cloud.Count; i++) Assert.StartsWith($"{i + 1:000}_", cloud[i]);   // sans trou, sinon le script refuse
    }

    /// <summary>
    /// Mode -AvecTests de 00_creer_base_centrale.ps1 : chaque test SQL du central annonce sa réussite par un dernier \echo contenant
    /// « tous réussis » (format commun : « Tests NNN : tous réussis (transaction annulée) »), placé après tous ses contrôles (rien
    /// d'autre ne suit que le ROLLBACK) ; le script exige ce texte sur la dernière ligne de la sortie, psql terminé sans erreur.
    /// </summary>
    [Fact]
    public void Chaque_test_sql_du_central_annonce_tous_reussis_en_dernier()
    {
        var central = Mep("00_creer_base_centrale.ps1");
        Assert.Contains("tous r\\u00e9ussis", central);
        Assert.Contains("$derniere", central);   // contrôle sur la dernière ligne de la sortie
        var tests = Directory.GetFiles(Path.Combine(RacineDepot(), "database", "migration", "cloud", "tests"), "*_tests.sql").Order(StringComparer.Ordinal).ToList();
        Assert.NotEmpty(tests);
        foreach (var f in tests)
        {
            var lignes = File.ReadAllLines(f).Select(l => l.Trim()).Where(l => l.Length > 0).ToList();
            var dernierEcho = lignes.FindLastIndex(l => l.StartsWith(@"\echo", StringComparison.Ordinal));
            Assert.True(dernierEcho >= 0, $"{Path.GetFileName(f)} : aucun \\echo final");
            Assert.Contains("tous réussis", lignes[dernierEcho]);
            Assert.All(lignes.Skip(dernierEcho + 1), l => Assert.Equal("ROLLBACK;", l));
            Assert.Contains("ROLLBACK;", lignes);
        }
    }

    [Fact]
    public void La_documentation_est_reliee()
    {
        Assert.True(File.Exists(Path.Combine(RacineDepot(), "docs", "scripts-base-de-donnees.md")));
        Assert.Contains("scripts-base-de-donnees.md", Lire("docs", "mise-en-production.md"));
        Assert.Contains("scripts-base-de-donnees.md", Lire("docs", "base-de-donnees.md"));
        foreach (var nom in Scripts) Assert.Contains(nom, Lire("docs", "scripts-base-de-donnees.md"));
    }
}
