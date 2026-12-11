using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Question « boîtes vendues pendant le comptage » au téléphone (script 234, 2026-12-11) : essai réel sur la copie i1, une vente
/// d'une seule boîte affichait « Oui Non null » (le bouton « En partie » absent passait <c>null</c> à <c>replaceChildren</c>, qui
/// l'écrit en texte). Aucun appel à <c>replaceChildren</c> ne doit recevoir un enfant conditionnel « … : null ».
/// </summary>
public class TelephoneQuestionComptageTests
{
    private static string Lire(params string[] parties)
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return File.ReadAllText(Path.Combine([dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable."), .. parties]));
    }

    [Fact]
    public void ReplaceChildren_ne_recoit_jamais_null_en_dernier_enfant()
    {
        var js = Lire("src", "Pharma.Api", "wwwroot", "mobile", "mobile.js");
        var fautifs = Regex.Matches(js, @"replaceChildren\((?:(?!\);).)*?:\s*null\)\s*;", RegexOptions.Singleline)
            .Select(m => m.Value[..Math.Min(80, m.Value.Length)]).ToList();
        Assert.True(fautifs.Count == 0, "replaceChildren reçoit null : " + string.Join(" | ", fautifs));
    }

    [Fact]
    public void Question_au_telephone_bouton_en_partie_seulement_pour_deux_boites_ou_plus()
    {
        var js = Lire("src", "Pharma.Api", "wwwroot", "mobile", "mobile.js");
        var debut = js.IndexOf("async function questionsComptage", StringComparison.Ordinal);
        Assert.True(debut >= 0, "questionsComptage introuvable");
        var corps = js[debut..js.IndexOf("async function scannerInventaire", debut, StringComparison.Ordinal)];
        Assert.Contains("Math.abs(q.quantite) > 1", corps);
        Assert.Contains(".filter(Boolean)", corps);
    }
}
