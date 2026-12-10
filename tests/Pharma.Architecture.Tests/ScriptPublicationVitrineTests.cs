using System.Diagnostics;

namespace Pharma.Architecture.Tests;

/// <summary>
/// « go script publication dev » (2026-12-10) : scripts\dev\preparer_publication_vitrine.ps1 prépare la publication du central vers le
/// site public en dev et en test seulement, sans écrire dans une configuration réelle ni toucher l'interrupteur de l'éditeur.
/// </summary>
public class ScriptPublicationVitrineTests
{
    private static string Racine()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "PharmaOfficine.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("racine du dépôt introuvable");
    }

    private static string Script => Path.Combine(Racine(), "scripts", "dev", "preparer_publication_vitrine.ps1");

    [Fact]
    public void Seules_les_bases_de_dev_de_test_ou_d_essai_sont_permises()
    {
        var commande = $". '{Script}'; " + string.Join("; ", new[] { "pharmacie_cloud_dev", "pharmacie_cloud_test", "pharmacie_cloud_legere_essai",
            "pharmacie_cloud", "pharmacie_cloud_prod", "Pharmacie_cloud_dev", "pharmacie_cloud_dev;x" }.Select(b => $"Test-BaseAutorisee '{b}'"));
        var info = new ProcessStartInfo("pwsh", ["-NoProfile", "-NonInteractive", "-Command", commande])
            { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
        using var p = Process.Start(info)!;
        var sortie = p.StandardOutput.ReadToEnd().Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        p.WaitForExit(60_000);
        Assert.Equal(["True", "True", "True", "False", "False", "False", "False"], sortie);
    }

    [Fact]
    public void Aucune_configuration_reelle_ni_interrupteur_touche()
    {
        var s = File.ReadAllText(Script);
        Assert.DoesNotMatch(@"SetEnvironmentVariable\([^)]*'User'", s);               // aucune variable d'utilisateur écrite
        // Seule écriture de fichier : le fichier de réglages sans secret (aucun appsettings ni launchSettings réécrit)
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(s, @"Set-Content|Out-File|WriteAllText|Add-Content"));
        Assert.Contains("| Set-Content -Encoding utf8 $fichier", s, StringComparison.Ordinal);
        Assert.DoesNotContain("cloud_vitrine_interrupteur", s, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("ASPNETCORE_ENVIRONMENT = Production", s, StringComparison.Ordinal);
        Assert.Contains("WaitForExit(120000)", s, StringComparison.Ordinal);           // outil trop ancien : jamais bloqué
        Assert.Contains("[Environment]::SetEnvironmentVariable($k, $avant[$k], 'Process')", s, StringComparison.Ordinal);
    }
}
