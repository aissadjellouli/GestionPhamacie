using Pharma.Cloud.Web.Composants;

namespace Pharma.Cloud.Web.Tests;

/// <summary>Wilaya affichée avec son nom au central (décision du titulaire du 2026-12-04, script central 090).</summary>
public class WilayasAfficheesTests
{
    private static readonly Dictionary<string, string> Noms = new() { ["16"] = "Alger", ["25"] = "Constantine" };

    [Theory]
    [InlineData("16", "16 · Alger")]
    [InlineData("16, 25", "16 · Alger, 25 · Constantine")]
    [InlineData("16,99", "16 · Alger, 99")]   // code absent du référentiel : tel quel
    [InlineData("Alger", "Alger")]            // texte qui n'est pas un code : jamais modifié
    public void Code_suivi_de_son_nom(string valeur, string attendu) =>
        Assert.Equal(attendu, WilayasAffichees.Afficher(valeur, Noms));

    [Fact]
    public void Referentiel_non_lu_ou_valeur_vide()
    {
        Assert.Equal("16", WilayasAffichees.Afficher("16", new Dictionary<string, string>()));
        Assert.Null(WilayasAffichees.Afficher(null, Noms));
        Assert.Equal("", WilayasAffichees.Afficher("", Noms));
    }
}
