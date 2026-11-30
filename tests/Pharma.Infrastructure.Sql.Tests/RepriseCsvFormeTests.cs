using Pharma.Domain.Commun;
using Pharma.Infrastructure.Reprise;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>Revue n° 72 : une ligne CSV mal formée fait refuser tout le fichier, avec la liste des lignes en erreur (aucune base).</summary>
public sealed class RepriseCsvFormeTests
{
    private static async Task<List<string?[]>> LireAsync(string contenu)
    {
        var dossier = Path.Combine(Path.GetTempPath(), "pharma_csv_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dossier);
        try
        {
            await File.WriteAllTextAsync(Path.Combine(dossier, "produits.csv"), contenu);
            var chaine = $"Driver={{{"Lecteur CSV intégré (Pharma Officine)"}}};Dbq={dossier};";
            var lignes = new List<string?[]>();
            await foreach (var l in new SourceOdbc().LireAsync(chaine, "produits.csv", ["ref", "nom", "prix_vente"])) lignes.Add(l);
            return lignes;
        }
        finally { Directory.Delete(dossier, true); }
    }

    [Fact]
    public async Task Une_ligne_au_mauvais_nombre_de_champs_fait_refuser_tout_le_fichier_avec_son_numero()
    {
        var e = await Assert.ThrowsAsync<RegleMetierException>(() =>
            LireAsync("ref,nom,prix_vente\r\nP1,DOLI,245\r\nP2,DOLI,245,50\r\nP3,ASPRO,120\r\nP4,X\r\n"));
        Assert.Contains("2 ligne(s) mal formée(s)", e.Message);
        Assert.Contains("ligne 3 : 4 champ(s) au lieu de 3", e.Message);
        Assert.Contains("ligne 5 : 2 champ(s) au lieu de 3", e.Message);
    }

    [Fact]
    public async Task Un_guillemet_jamais_referme_est_signale()
    {
        var e = await Assert.ThrowsAsync<RegleMetierException>(() => LireAsync("ref,nom,prix_vente\nP1,\"DOLI,245\nP2,ASPRO,120\n"));
        Assert.Contains("ligne 2 : guillemet ouvert jamais refermé", e.Message);
    }

    [Fact]
    public async Task Un_fichier_bien_forme_est_lu_entierement_champ_entre_guillemets_compris()
    {
        var lignes = await LireAsync("ref,nom,prix_vente\r\nP1,\"DOLI, 1 g\",245\r\n\r\nP2,\"ASPRO\r\n500\",120\r\nP3,X,1\r\n");
        Assert.Equal(["P1", "P2", "P3"], lignes.Select(l => l[0]));
        Assert.Equal("DOLI, 1 g", lignes[0][1]);
    }
}
