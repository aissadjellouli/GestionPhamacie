using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Donnees;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Revue de code (2026-11-30), constats restants côté écrans du central : n° 105 (heure d'Algérie quel que soit le fuseau du serveur)
/// et n° 108 (rôle revérifié et limite de débit sur les actions de l'éditeur confirmées par code).
/// </summary>
public class RevueConstatsCentralTests
{
    private static string Fichier(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), .. chemin]));

    [Fact]
    public void Revue_105_un_instant_UTC_s_affiche_a_l_heure_d_Alger()
    {
        var utc = new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new DateTime(2026, 11, 30, 10, 0, 0), HeureAlger.Ecran(utc));
        Assert.Equal("30/11/2026 10:00", Rubriques.Afficher("journal_le", utc));
        Assert.Equal("provisoire (expire le 30/11/2026 10:00)", EtatMotDePasse.Texte(EtatMotDePasse.Provisoire, utc));
    }

    [Fact]
    public void Revue_105_une_heure_sans_fuseau_reste_telle_quelle()
    {
        var sansFuseau = new DateTime(2026, 11, 30, 9, 0, 0, DateTimeKind.Unspecified);
        Assert.Equal(sansFuseau, HeureAlger.Ecran(sansFuseau));
        Assert.Equal("30/11/2026", Rubriques.Afficher("jour", sansFuseau));
    }

    [Fact]
    public void Revue_105_les_ecrans_du_central_ne_suivent_plus_le_fuseau_de_l_hote()
    {
        var racine = Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web");
        var fautifs = Directory.EnumerateFiles(racine, "*.*", SearchOption.AllDirectories)
            .Where(f => f.EndsWith(".cs", StringComparison.Ordinal) || f.EndsWith(".razor", StringComparison.Ordinal))
            .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}", StringComparison.Ordinal)
                && !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}", StringComparison.Ordinal))
            .Where(f => Regex.IsMatch(File.ReadAllText(f), @"ToLocalTime\(\)|DateTime\.Now\b"))
            .Select(Path.GetFileName)
            .ToList();
        Assert.Empty(fautifs);
    }

    [Theory]
    [InlineData("/creer-officine")]
    [InlineData("/officines/{officine:guid}/nouveau-code")]
    [InlineData("/officines/{officine:guid}/revoquer-certificat")]
    [InlineData("/officines/{officine:guid}/revoquer-serveur")]
    public void Revue_108_action_de_l_editeur_revérifie_le_role_et_limite_le_debit(string route)
    {
        var source = Fichier("src", "Pharma.Cloud.Web", "Points", "ActionsEcrans.cs");
        var debut = source.IndexOf($"g.MapPost(\"{route}\"", StringComparison.Ordinal);
        Assert.True(debut >= 0, route);
        var suivant = source.IndexOf("g.MapPost(", debut + 10, StringComparison.Ordinal);
        var bloc = suivant < 0 ? source[debut..] : source[debut..suivant];
        Assert.Contains("ctx.Session() is not { Editeur: true }", bloc, StringComparison.Ordinal);
        Assert.Contains(".RequireRateLimiting(\"code\")", bloc, StringComparison.Ordinal);
    }
}
