namespace Pharma.Architecture.Tests;

/// <summary>
/// Pilotage › Rapports : « affiche toujours Pertes et dons » (décision du titulaire du 2026-12-14). Le groupe « Pertes et dons »
/// (Récapitulatif, Détail des sorties) est toujours dans la liste des rubriques, même sur une période sans sortie ; l'API renvoie une
/// liste vide au lieu de rien ; la valeur d'achat reste réservée au droit « rapports.marges » ; « TVA à reverser » garde sa condition.
/// </summary>
public class RapportsPertesEtDonsToujoursTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin])).Replace("\r\n", "\n");

    [Fact]
    public void Rubriques_pertes_et_dons_toujours_presentes_et_message_vide()
    {
        var razor = Lire("src", "Pharma.Desktop", "Composants", "Pages", "Rapports.razor");
        Assert.DoesNotContain("rapport?.Sorties is null", razor);
        Assert.Contains("        new(\"\", \"\", \"Pertes et dons\"),\n        new(\"pertes\", \"Récapitulatif\"),\n        new(\"pertes-detail\", \"Détail des sorties\"),", razor);
        Assert.Contains("rapport?.ApresSorties is not null && rapport.Tva is not null ? [new RubriqueRapport(\"tva\", \"TVA à reverser\")]", razor);
        Assert.Contains("<p class=\"vide\">Aucune perte ni don sur la période.</p>", razor);
        Assert.Contains("class=\"vide\">Aucune perte ni don sur la période.</td>", razor);
    }

    [Fact]
    public void Api_renvoie_une_liste_vide_et_cache_la_valeur_sans_le_droit_marge()
    {
        var api = Lire("src", "Pharma.Api", "Endpoints", "RapportsEndpoints.cs");
        Assert.Contains("VersDto(r.Sorties ?? [], valeurVisible: r.Marge is not null),", api);
        Assert.DoesNotContain("r.Sorties is { Count: > 0 } sorties ? VersDto(sorties) : null", api);
        Assert.Contains("valeurVisible ? t.Valeur : null", api);
    }
}
