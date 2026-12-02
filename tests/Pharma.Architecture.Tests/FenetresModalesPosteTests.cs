namespace Pharma.Architecture.Tests;

/// <summary>
/// Fenêtres modales du poste (2026-12-02) : le poste s'est fermé (EmbeddedBrowserWebView.dll, 0x80000003) pendant que la fenêtre de
/// choix de fichier de l'ordonnance était ouverte : une fenêtre modale ouverte pendant un événement du moteur web (WebView2) lance une
/// boucle de messages imbriquée qu'il n'admet pas. Toute fenêtre modale du poste passe donc par Dialogues.ModaleAsync.
/// </summary>
public class FenetresModalesPosteTests
{
    [Fact]
    public void Toute_fenetre_modale_du_poste_passe_par_Dialogues_ModaleAsync()
    {
        var poste = Path.Combine(RacineDepot(), "src", "Pharma.Desktop");
        var fautes = new List<string>();
        foreach (var f in Directory.EnumerateFiles(poste, "*.*", SearchOption.AllDirectories)
                     .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".razor", StringComparison.Ordinal))
                     .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
                     .Where(f => Path.GetFileName(f) != "Dialogues.cs"))
        {
            var lignes = File.ReadAllLines(f);
            for (var i = 0; i < lignes.Length; i++)
                if ((lignes[i].Contains(".ShowDialog(", StringComparison.Ordinal) || lignes[i].Contains(".ShowAcquireImage(", StringComparison.Ordinal))
                    && !lignes[i].Contains("ModaleAsync", StringComparison.Ordinal))
                    fautes.Add($"{Path.GetRelativePath(poste, f)}:{i + 1}");
        }
        Assert.True(fautes.Count == 0, "Fenêtre modale ouverte hors de Dialogues.ModaleAsync : " + string.Join(", ", fautes));
        var dialogues = File.ReadAllText(Path.Combine(poste, "Services", "Dialogues.cs"));
        Assert.Contains("InvokeAsync(ouvrir, DispatcherPriority.Background)", dialogues);
    }

    private static string RacineDepot()
    {
        if (Environment.GetEnvironmentVariable("PHARMA_RACINE_DEPOT") is { Length: > 0 } racine) return racine;
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }
}
