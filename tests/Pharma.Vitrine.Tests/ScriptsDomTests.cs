using System.Text.RegularExpressions;
using Xunit;

namespace Pharma.Vitrine.Tests;

/// <summary>
/// Pièges du DOM dans les scripts du site public. replaceChildren n'aplatit pas les tableaux (contrairement au h() de util.js) : un tableau
/// passé tel quel devient un nœud de texte « [object HTMLOptionElement],… », ignoré par un select (liste des communes vide de 1f, 2026-12-10).
/// </summary>
public sealed partial class ScriptsDomTests
{
    [Fact]
    public void ReplaceChildren_recoit_les_tableaux_etales()
    {
        var fautes = Directory.GetFiles(Path.Combine(ApplicationWeb.Racine(), "js"), "*.js")
            .SelectMany(f => File.ReadLines(f).Select((ligne, n) => (Fichier: Path.GetFileName(f), Ligne: n + 1, Texte: ligne)))
            .Where(l => TableauNonEtale().IsMatch(l.Texte))
            .Select(l => $"{l.Fichier}:{l.Ligne}")
            .ToList();
        Assert.True(fautes.Count == 0, "replaceChildren(…, x.map(…)) sans « ... » : " + string.Join(", ", fautes));
    }

    // Un argument de replaceChildren (le premier ou un suivant) qui commence par « x.map( » sans être précédé de « ... »
    [GeneratedRegex(@"replaceChildren\((?:[^;]*?,\s*)?(?<!\.\.\.)\b[\w.]+\.map\(")]
    private static partial Regex TableauNonEtale();
}
