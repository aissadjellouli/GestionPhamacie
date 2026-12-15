using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Une instruction Razor (@if, @foreach…) collée à un mot de texte brut (« patient@if ») est lue comme une adresse e-mail : Razor
/// l'affiche telle quelle au lieu de l'exécuter (titre de la fiche patient, défaut trouvé à l'essai du 2026-12-15). Après une
/// expression (« @v.Numero@if »), elle reste exécutée : seul le texte brut est refusé.
/// </summary>
public class RazorInstructionColleeTests
{
    private static readonly Regex Instruction = new(@"(\S*)@(if|foreach|for|while|switch|using|lock)\s*\(", RegexOptions.Compiled);

    internal static IEnumerable<string> Collees(string ligne) =>
        Instruction.Matches(ligne).Select(m => m.Groups[1].Value)
            .Where(mot => mot.Length > 0 && (char.IsLetterOrDigit(mot[^1]) || mot[^1] == '_') && !mot.Contains('@'));

    [Fact]
    public void Aucune_instruction_razor_collee_a_un_mot()
    {
        var racine = Path.Combine(BaseJetableM4.RacineDepot(), "src");
        var fautes = Directory.EnumerateFiles(racine, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}"))
            .SelectMany(f => File.ReadLines(f).Select((l, i) => (f, i, l)))
            .Where(x => Collees(x.l).Any())
            .Select(x => $"{Path.GetRelativePath(racine, x.f)}:{x.i + 1}")
            .ToList();
        Assert.True(fautes.Count == 0, "Instruction Razor collée à un mot (ajouter une espace avant @) : " + string.Join(", ", fautes));
    }

    [Theory]
    [InlineData("<h3>Modifier la fiche du patient@if (patient.PlusDe75Ans) { <span>+75 ans</span> }</h3>", true)]
    [InlineData("<h3>Modifier la fiche du patient @if (patient.PlusDe75Ans) { <span>+75 ans</span> }</h3>", false)]
    [InlineData("<td>@v.Numero@if (v.Facture is { } fac) { <span>@fac</span> }</td>", false)]
    [InlineData("Texte@foreach (var x in liste) { }", true)]
    public void Detection(string ligne, bool collee) => Assert.Equal(collee, Collees(ligne).Any());
}
