using System.Text.RegularExpressions;
using Pharma.Shared.Qr;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Revue du 2026-12-05 : double clic, styles en ligne (charte graphique), minuterie de l'avis Qarib, horloge de l'officine,
/// code QR d'une adresse piégée.
/// </summary>
public partial class ProtectionsEcransTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    [Fact]
    public void Le_QR_ne_recopie_jamais_telle_quelle_une_adresse_contenant_une_balise_script()
    {
        const string piege = "https://qarib.dz/#/officine/<script>alert(1)</script>";
        var svg = CodeQr.Svg(piege);
        Assert.DoesNotContain("<script", svg, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("alert", svg, StringComparison.OrdinalIgnoreCase);
        Assert.StartsWith("<svg ", svg, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("Pharma.Api/Endpoints/PilotageFinancierEndpoints.cs")]
    [InlineData("Pharma.Api/Endpoints/RapportsEndpoints.cs")]
    [InlineData("Pharma.Api/Endpoints/CatalogueEndpoints.cs")]
    [InlineData("Pharma.Api/Endpoints/NotificationsEndpoints.cs")]
    [InlineData("Pharma.Api/Taches/AlertesQuotidiennes.cs")]
    [InlineData("Pharma.Api/Taches/NotificationsEtSauvegardes.cs")]
    public void La_journee_de_l_officine_vient_de_l_horloge_et_non_de_DateTime_Now(string fichier)
    {
        var source = Lire(["src", .. fichier.Split('/')]);
        Assert.DoesNotContain("DateTime.Now", source, StringComparison.Ordinal);
        Assert.DoesNotContain("DateTime.Today", source, StringComparison.Ordinal);
    }

    [Fact]
    public void L_avis_Qarib_n_a_plus_de_minuterie_lancee_sans_annulation()
    {
        var source = Lire("src", "Pharma.Desktop", "Composants", "Qarib", "AvisQarib.razor");
        Assert.DoesNotContain("ContinueWith", source, StringComparison.Ordinal);
        Assert.DoesNotContain("Task.Delay", source, StringComparison.Ordinal);
        Assert.Contains("DelaiAnnulable", source, StringComparison.Ordinal);
        Assert.Contains("delaiMiseEnAvant.Dispose()", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Le_bouton_Enregistrer_le_client_est_protege_contre_le_double_clic()
    {
        var source = Lire("src", "Pharma.Desktop", "Composants", "Factures", "EditeurFacture.razor");
        Assert.Matches(@"disabled=""@creationEnCours""[^>]*@onclick=""CreerClientAsync""", source);
        Assert.Contains("finally { creationEnCours = false; }", source, StringComparison.Ordinal);
    }

    [Fact]
    public void Les_ecrans_n_ont_aucun_style_en_ligne_de_police_ni_de_couleur()
    {
        var motif = StyleEnLigne();
        var fautes = new List<string>();
        var racine = Path.Combine(BaseJetableM4.RacineDepot(), "src");
        foreach (var dossier in new[] { "Pharma.Desktop", "Pharma.Cloud.Web" })
            foreach (var fichier in Directory.EnumerateFiles(Path.Combine(racine, dossier), "*.razor", SearchOption.AllDirectories))
            {
                if (fichier.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}") || fichier.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}")) continue;
                var ligne = 0;
                foreach (var texte in File.ReadLines(fichier))
                {
                    ligne++;
                    if (motif.IsMatch(texte)) fautes.Add($"{Path.GetRelativePath(racine, fichier)}:{ligne}");
                }
            }
        Assert.True(fautes.Count == 0, "Style en ligne (font-size ou color) interdit par la charte graphique : " + string.Join(", ", fautes));
    }

    // style="…" contenant font-size ou color (pas background-color, border-color ni max-height : seuls la police et la couleur du texte)
    [GeneratedRegex(@"style=""[^""]*(?<![-\w])(font-size|color)\s*:")]
    private static partial Regex StyleEnLigne();
}
