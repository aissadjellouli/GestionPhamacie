using Pharma.Shared.Vitrine;

namespace Pharma.Vitrine.Tests;

/// <summary>Disque (plan P0 § 4.3) : écriture atomique, 5 derniers gardés, redémarrage sur le plus grand numéro valide.</summary>
public sealed class StockTests : IDisposable
{
    private readonly ContexteIngestion c = new();

    public void Dispose() => c.Dispose();

    private string DossierInstantanes => Path.Combine(c.Dossier, "instantanes");

    [Fact]
    public async Task Ecriture_atomique_json_et_signature_sans_fichier_temporaire()
    {
        Assert.Equal(200, (await c.EnvoyerAsync(Jeu.Instantane(12))).Statut);
        var fichiers = Directory.GetFiles(DossierInstantanes).Select(f => Path.GetFileName(f)!).Order().ToArray();
        Assert.Equal(["vitrine-12.json", "vitrine-12.sig"], fichiers);
        // Le fichier gardé est exactement le corps décompressé reçu (octets signés)
        Assert.Equal(FormatVitrineV1.Serialiser(Jeu.Instantane(12)), File.ReadAllBytes(Path.Combine(DossierInstantanes, "vitrine-12.json")));
    }

    [Fact]
    public async Task Cinq_derniers_gardes()
    {
        for (var n = 1; n <= 8; n++) Assert.Equal(200, (await c.EnvoyerAsync(Jeu.Instantane(n))).Statut);
        var numeros = Directory.GetFiles(DossierInstantanes, "*.json").Select(f => Path.GetFileNameWithoutExtension(f)["vitrine-".Length..]).Select(long.Parse).Order();
        Assert.Equal([4L, 5, 6, 7, 8], numeros);
    }

    [Fact]
    public async Task Redemarrage_charge_le_dernier_et_refuse_ensuite_un_rejeu()
    {
        Assert.Equal(200, (await c.EnvoyerAsync(Jeu.Instantane(20))).Statut);
        Assert.Equal(200, (await c.EnvoyerAsync(Jeu.Instantane(21))).Statut);
        c.Redemarrer();
        Assert.Equal(21, c.Etat.Index!.Numero);
        Assert.Equal(409, (await c.EnvoyerAsync(Jeu.Instantane(20))).Statut);
        Assert.Equal("deja_recu", (await c.EnvoyerAsync(Jeu.Instantane(21))).Code);
    }

    [Fact]
    public async Task Redemarrage_ignore_un_fichier_altere_et_prend_le_precedent()
    {
        Assert.Equal(200, (await c.EnvoyerAsync(Jeu.Instantane(30))).Statut);
        Assert.Equal(200, (await c.EnvoyerAsync(Jeu.Instantane(31))).Statut);
        var chemin = Path.Combine(DossierInstantanes, "vitrine-31.json");
        var octets = File.ReadAllBytes(chemin);
        octets[^5] ^= 1;
        File.WriteAllBytes(chemin, octets);
        c.Redemarrer();
        Assert.Equal(30, c.Etat.Index!.Numero);
    }

    [Fact]
    public async Task Redemarrage_sans_signature_ou_sans_fichier_valide_indisponible()
    {
        Assert.Equal(200, (await c.EnvoyerAsync(Jeu.Instantane(40))).Statut);
        File.Delete(Path.Combine(DossierInstantanes, "vitrine-40.sig"));
        File.WriteAllText(Path.Combine(DossierInstantanes, "vitrine-41.json"), "{}");
        c.Redemarrer();
        Assert.Null(c.Etat.Index);
    }

    [Fact]
    public async Task Fichier_temporaire_abandonne_ignore_au_chargement()
    {
        Assert.Equal(200, (await c.EnvoyerAsync(Jeu.Instantane(50))).Statut);
        File.WriteAllText(Path.Combine(DossierInstantanes, "vitrine-51.json.abc.tmp"), "incomplet");
        c.Redemarrer();
        Assert.Equal(50, c.Etat.Index!.Numero);
    }
}
