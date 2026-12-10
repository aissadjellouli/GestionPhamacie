using Pharma.Desktop.Services;

namespace Pharma.Architecture.Tests;

/// <summary>
/// « go avertissement windows 10 » (2026-12-10) : avertissement non bloquant au poste sous Windows 10, une fois par lancement, jamais sous
/// Windows 11 (version 10.0, build 22000 ou plus).
/// </summary>
public class AvertissementWindows10Tests
{
    [Theory]
    [InlineData(10, 0, 19041, true)]    // Windows 10 version 2004 (minimum accepté)
    [InlineData(10, 0, 19045, true)]    // Windows 10 22H2
    [InlineData(10, 0, 21999, true)]
    [InlineData(10, 0, 22000, false)]   // Windows 11 21H2
    [InlineData(10, 0, 26100, false)]   // Windows 11 24H2
    [InlineData(6, 3, 9600, false)]     // autre version : pas cet avertissement
    public void Windows_10_reconnu_par_le_numero_de_build(int majeur, int mineur, int build, bool attendu)
    {
        Assert.Equal(attendu, SystemeWindows.EstWindows10(new Version(majeur, mineur, build)));
        Assert.Equal(attendu, SystemeWindows.AvertissementPour(new Version(majeur, mineur, build)) is not null);
    }

    [Fact]
    public void Texte_rassurant_et_non_bloquant()
    {
        Assert.Contains("octobre 2025", SystemeWindows.Avertissement, StringComparison.Ordinal);
        Assert.Contains("continue de fonctionner", SystemeWindows.Avertissement, StringComparison.Ordinal);
        Assert.Contains("Windows 11", SystemeWindows.Avertissement, StringComparison.Ordinal);
    }

    [Fact]
    public void Bandeau_dans_la_mise_en_page_ferme_par_j_ai_compris_sans_rien_bloquer()
    {
        var page = File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Desktop", "Composants", "Mise", "MiseEnPage.razor"));
        Assert.Contains("@if (!SystemeWindows.Compris && SystemeWindows.AvertissementPour(Environment.OSVersion.Version) is { } windows10)", page, StringComparison.Ordinal);
        Assert.Contains("@onclick=\"() => SystemeWindows.Compris = true\">J’ai compris</button>", page, StringComparison.Ordinal);
        Assert.DoesNotContain("SystemeWindows.Compris = false", page, StringComparison.Ordinal);
    }

    private static string RacineDepot()
    {
        var d = new DirectoryInfo(AppContext.BaseDirectory);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "PharmaOfficine.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("racine du dépôt introuvable");
    }
}
