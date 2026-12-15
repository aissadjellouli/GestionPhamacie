namespace Pharma.Architecture.Tests;

/// <summary>
/// Formulaires « Nouveau patient » de la caisse et du fichier des patients : une étiquette visible au-dessus de chaque champ
/// (décision du titulaire du 2026-12-15). Le texte grisé seul disparaissait dès qu'une valeur était là : le plafond pré-rempli
/// « 0,00 » ne disait plus ce qu'il était.
/// </summary>
public class NouveauPatientEtiquettesTests
{
    private static string RacineDepot()
    {
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }

    [Theory]
    [InlineData("Caisse.razor", "np")]
    [InlineData("FichierPatients.razor", "nf")]
    public void Chaque_champ_du_nouveau_patient_a_son_etiquette_visible(string fichier, string prefixe)
    {
        var source = File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Desktop", "Composants", "Pages", fichier));
        var debut = source.IndexOf("aria-label=\"Nouveau patient\"", StringComparison.Ordinal);
        Assert.True(debut > 0, "Formulaire « Nouveau patient » introuvable.");
        var fin = source.IndexOf("<div class=\"actions\">", debut, StringComparison.Ordinal);
        var bloc = source[debut..fin];

        foreach (var (id, libelle) in new[] { ("nom", "Nom"), ("prenom", "Prénom"), ("tel", "Téléphone"), ("mail", "E-mail"),
                     ("assure", "N° d’assuré"), ("org", "Organisme"), ("plafond", "Plafond de crédit (DA)") })
        {
            Assert.Contains($"for=\"{prefixe}-{id}\"", bloc);
            Assert.Contains($">{libelle}</label>", bloc);
            Assert.Contains($"id=\"{prefixe}-{id}\"", bloc);
        }
        // Plus de texte grisé à la place de l'étiquette
        Assert.DoesNotContain("placeholder=", bloc);
    }
}
