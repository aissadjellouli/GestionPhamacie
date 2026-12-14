using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Conformité fiscale (F4, lot « export », 2026-12-13) : chaque livraison produit un dossier technique rangé HORS du paquet livré, jamais effacé ni écrasé
/// (scripts/mep/dossier_technique_livraison.ps1, appelé par creer_livraison.ps1). Le script est lancé sur une fausse livraison dans un dossier temporaire.
/// </summary>
public sealed class DossierTechniqueLivraisonTests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "dossier_technique_" + Guid.NewGuid().ToString("N"));

    public DossierTechniqueLivraisonTests() => Directory.CreateDirectory(_tmp);

    public void Dispose()
    {
        try
        {
            foreach (var f in Directory.GetFiles(_tmp, "*", SearchOption.AllDirectories)) File.SetAttributes(f, FileAttributes.Normal);
            Directory.Delete(_tmp, recursive: true);
        }
        catch (IOException) { }
    }

    private static string Racine => BaseJetableM4.RacineDepot();
    private static string Script => Path.Combine(Racine, "scripts", "mep", "dossier_technique_livraison.ps1");
    private static string Powershell => Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe");

    private static (int Code, string Sortie) Lancer(string livraison, string destination, bool essai = false)
    {
        var info = new ProcessStartInfo(Powershell)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
        };
        foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", Script, "-Livraison", livraison, "-Destination", destination, "-Racine", Racine })
            info.ArgumentList.Add(a);
        if (essai) info.ArgumentList.Add("-Essai");
        using var p = Process.Start(info)!;
        var erreur = p.StandardError.ReadToEndAsync();
        var sortie = p.StandardOutput.ReadToEnd();
        p.WaitForExit();
        return (p.ExitCode, sortie + erreur.GetAwaiter().GetResult());
    }

    private string FausseLivraison()
    {
        var livraison = Path.Combine(_tmp, "livraison");
        Directory.CreateDirectory(Path.Combine(livraison, "Api", "database", "init", "officine"));
        File.WriteAllText(Path.Combine(livraison, "Api", "Tracodex.Api.dll"), "x");
        File.WriteAllText(Path.Combine(livraison, "Api", "database", "001_schema.sql"), "SELECT 1;");
        File.WriteAllText(Path.Combine(livraison, "Api", "database", "002_suite.sql"), "SELECT 2;");
        File.WriteAllText(Path.Combine(livraison, "Api", "database", "init", "officine", "01_schema.sql"), "SELECT 3;");
        File.WriteAllText(Path.Combine(livraison, "manifeste-livraison.json"), "{}");
        File.WriteAllText(Path.Combine(livraison, "manifeste-livraison.sig"), "sig");
        return livraison;
    }

    [Fact]
    public void Le_dossier_technique_range_hors_livraison_les_traitements_fiscaux_les_scripts_sql_avec_leur_sha256_et_le_manifeste()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(Powershell)) return;
        var livraison = FausseLivraison();
        var destination = Path.Combine(_tmp, "editeur");
        var (code, sortie) = Lancer(livraison, destination);
        Assert.True(code == 0, sortie);

        var dossier = Assert.Single(Directory.GetDirectories(destination));
        Assert.StartsWith(Path.Combine(destination, ""), dossier);
        Assert.DoesNotContain(livraison, dossier, StringComparison.OrdinalIgnoreCase);   // hors du paquet livré
        Assert.Matches(@"^\d{4}\.\d+\.\d+_script-002_\d{8}-\d{6}$", Path.GetFileName(dossier));

        foreach (var f in new[] { "LISEZMOI-dossier-technique.md", "conformite-fiscale.md", "regles-metier-extraits.md", "base-de-donnees.md", "scripts-sql-sha256.txt",
                     "manifeste-livraison.json", "manifeste-livraison.sig", "empreintes-dossier-technique.txt" })
            Assert.True(File.Exists(Path.Combine(dossier, f)), f);

        // Scripts SQL de la livraison avec leur empreinte réelle
        var sql = File.ReadAllLines(Path.Combine(dossier, "scripts-sql-sha256.txt"));
        Assert.Equal(3, sql.Length);
        var attendu = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(livraison, "Api", "database", "001_schema.sql")))).ToLowerInvariant();
        Assert.Contains($"{attendu}  Api\\database\\001_schema.sql", sql);

        // Extraits des règles métier : domaines fiscaux, caisse, journaux
        var extraits = File.ReadAllText(Path.Combine(dossier, "regles-metier-extraits.md"));
        foreach (var titre in new[] { "## Caisse et ventes", "## Journal et audit", "## Intégrité des journaux", "## Journal fiscal des ventes", "## Sauvegardes et restauration" })
            Assert.Contains(titre, extraits);
        Assert.DoesNotContain("## Fournisseurs", extraits);
        Assert.Contains("Dossier technique de la version", File.ReadAllText(Path.Combine(dossier, "LISEZMOI-dossier-technique.md")));

        // Lecture seule, empreintes de chaque fichier
        Assert.All(Directory.GetFiles(dossier), f => Assert.True(new FileInfo(f).IsReadOnly, f));
        var empreintes = File.ReadAllLines(Path.Combine(dossier, "empreintes-dossier-technique.txt"));
        Assert.Equal(7, empreintes.Length);
        var conformite = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(Path.Combine(dossier, "conformite-fiscale.md")))).ToLowerInvariant();
        Assert.Contains($"{conformite}  conformite-fiscale.md", empreintes);
    }

    [Fact]
    public void Un_dossier_technique_n_est_jamais_efface_ni_ecrase_et_le_dossier_dans_la_livraison_est_refuse()
    {
        if (!OperatingSystem.IsWindows() || !File.Exists(Powershell)) return;
        var livraison = FausseLivraison();
        var destination = Path.Combine(_tmp, "editeur");
        Assert.Equal(0, Lancer(livraison, destination, essai: true).Code);
        var premier = Assert.Single(Directory.GetDirectories(destination));
        Assert.EndsWith("-essai", premier);
        var avant = File.ReadAllText(Path.Combine(premier, "empreintes-dossier-technique.txt"));

        // Une seconde fabrication ajoute un dossier (ou, dans la même seconde, s'arrête) : le premier reste intact
        Lancer(livraison, destination, essai: true);
        Assert.Equal(avant, File.ReadAllText(Path.Combine(premier, "empreintes-dossier-technique.txt")));
        Assert.True(Directory.Exists(premier));

        // Destination dans la livraison : refusée, rien n'est écrit
        var (code, sortie) = Lancer(livraison, Path.Combine(livraison, "dossier-technique"));
        Assert.NotEqual(0, code);
        Assert.Contains("Le dossier technique", sortie);
        Assert.False(Directory.Exists(Path.Combine(livraison, "dossier-technique")));

        // Destination dans le dépôt des sources : refusée
        Assert.NotEqual(0, Lancer(livraison, Path.Combine(Racine, "dossier-technique-essai")).Code);
        Assert.False(Directory.Exists(Path.Combine(Racine, "dossier-technique-essai")));
    }

    [Fact]
    public void La_fabrication_de_la_livraison_range_le_dossier_technique_hors_du_paquet_et_ne_le_supprime_jamais()
    {
        var texte = File.ReadAllText(Path.Combine(Racine, "scripts", "mep", "creer_livraison.ps1"));
        Assert.Contains("[string]$DossierTechnique", texte);
        Assert.Contains("$DossierTechnique = \"$Finale-dossier-technique\"", texte);
        Assert.Contains("dossier_technique_livraison.ps1", texte);
        Assert.DoesNotContain("Remove-Item -LiteralPath $DossierTechnique", texte);
        var script = File.ReadAllText(Script);
        Assert.DoesNotContain("Remove-Item", script);   // jamais effacé par le script
        Assert.Contains("n'est jamais écrasé ni effacé", script);
    }
}
