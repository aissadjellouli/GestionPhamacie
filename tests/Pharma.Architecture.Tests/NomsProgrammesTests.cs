using System.Diagnostics;
using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Programmes renommés (2026-11-29) : le fichier produit porte le nom de l'AssemblyName du projet (Pharma.Api → Tracodex.Api.exe,
/// Pharma.Desktop → Tracodex.exe, Pharma.Editeur → Tracodex.Editeur.dll), plus celui du projet. Constaté le 2026-12-18 : la fabrication de la
/// livraison de production cherchait encore Pharma.Editeur.dll et s'arrêtait à la signature du manifeste. Aucun fichier suivi (scripts, code,
/// documentation) ne nomme un programme par l'ancien nom de fichier.
/// </summary>
public class NomsProgrammesTests
{
    private static string Racine()
    {
        if (Environment.GetEnvironmentVariable("PHARMA_RACINE_DEPOT") is { Length: > 0 } racine) return racine;
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    [Fact]
    public void Aucun_ancien_nom_de_fichier_de_programme()
    {
        var racine = Racine();
        var projets = Directory.GetFiles(Path.Combine(racine, "src"), "*.csproj", SearchOption.AllDirectories)
            .Select(c => (Projet: Path.GetFileNameWithoutExtension(c), Nom: Regex.Match(File.ReadAllText(c), "<AssemblyName>([^<]+)</AssemblyName>").Groups[1].Value))
            .Where(p => p.Nom.Length > 0 && p.Nom != p.Projet)
            .ToList();
        Assert.NotEmpty(projets);
        var ancien = new Regex(@"(?<![\w.])(" + string.Join('|', projets.Select(p => Regex.Escape(p.Projet))) + @")\.(exe|dll)\b");

        var git = Process.Start(new ProcessStartInfo("git", "ls-files") { WorkingDirectory = racine, RedirectStandardOutput = true, UseShellExecute = false });
        if (git is null) return;
        var fichiers = git.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        git.WaitForExit();
        if (git.ExitCode != 0) return;

        string[] extensions = [".ps1", ".cs", ".md", ".json", ".bat", ".cmd", ".razor", ".xml"];
        var trouves = new List<string>();
        foreach (var f in fichiers.Where(f => extensions.Contains(Path.GetExtension(f)) && !f.StartsWith("docs/taches/", StringComparison.Ordinal)
                                              && !f.EndsWith("NomsProgrammesTests.cs", StringComparison.Ordinal)))
        {
            var chemin = Path.Combine(racine, f);
            if (!File.Exists(chemin)) continue;
            var lignes = File.ReadAllLines(chemin);
            for (var i = 0; i < lignes.Length; i++)
                if (ancien.Match(lignes[i]) is { Success: true } m) trouves.Add($"{f}:{i + 1} : {m.Value}");
        }
        Assert.True(trouves.Count == 0, "Ancien nom de fichier de programme (nom du projet au lieu de son AssemblyName) :\n" + string.Join('\n', trouves));
    }
}
