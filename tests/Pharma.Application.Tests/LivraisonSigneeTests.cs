using System.Security.Cryptography;
using Pharma.Application.Livraison;
using Pharma.Application.Offre;

namespace Pharma.Application.Tests;

/// <summary>
/// Lot S2 de la protection du code (2026-11-29) : manifeste de livraison signé par une clé de l'éditeur distincte de celle des codes d'offre ;
/// un fichier livré modifié, absent ou ajouté est un écart. Clés de test générées en mémoire : jamais de clé réelle.
/// </summary>
public class LivraisonSigneeTests : IDisposable
{
    private readonly string _racine = Path.Combine(Path.GetTempPath(), $"pharma_liv_{Guid.NewGuid():N}");
    private readonly ECDsa _cle = ECDsa.Create(ECCurve.NamedCurves.nistP256);

    public LivraisonSigneeTests()
    {
        Ecrire("Api/Tracodex.Api.dll", "assembly");
        Ecrire("Api/Pharma.Domain.dll", "domaine");
        Ecrire("Api/appsettings.json", "{}");
        Ecrire("Api/database/001_init.sql", "create table t();");
        Ecrire("scripts/mep/outil.ps1", "Write-Output 1");
        Ecrire("Poste/Tracodex.dll", "poste");
    }

    public void Dispose()
    {
        _cle.Dispose();
        try { Directory.Delete(_racine, recursive: true); } catch (IOException) { }
    }

    private void Ecrire(string relatif, string contenu)
    {
        var chemin = Path.Combine(_racine, relatif.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllText(chemin, contenu);
    }

    private Task Signer(ECDsa? cle = null, bool essai = false) => Pharma.Editeur.Program.SignerLivraisonAsync(_racine, cle ?? _cle, essai, new DateTime(2026, 11, 29, 10, 0, 0, DateTimeKind.Utc));

    private byte[][] Cles => [_cle.ExportSubjectPublicKeyInfo()];

    private Task<ResultatControleLivraison> Controler(params string[] dossiers) => ControleLivraison.ControlerAsync(_racine, dossiers, Cles);

    [Fact]
    public async Task Une_livraison_intacte_est_conforme()
    {
        await Signer();
        var r = await Controler("Api", "scripts", "Poste");
        Assert.True(r.Conforme, r.Resume());
        Assert.Equal(6, r.FichiersVerifies);
        Assert.False(r.Essai);
    }

    [Fact]
    public async Task Un_manifeste_d_essai_est_signale()
    {
        await Signer(essai: true);
        Assert.True((await Controler("Api")).Essai);
    }

    [Fact]
    public async Task Une_dll_modifiee_est_refusee_et_nommee()
    {
        await Signer();
        File.WriteAllText(Path.Combine(_racine, "Api", "Pharma.Domain.dll"), "domainX");
        var r = await Controler("Api");
        Assert.False(r.Conforme);
        Assert.Contains(r.Ecarts, e => e == "Api/Pharma.Domain.dll : contenu modifié");
    }

    [Fact]
    public async Task Un_script_modifie_est_refuse()
    {
        await Signer();
        File.AppendAllText(Path.Combine(_racine, "scripts", "mep", "outil.ps1"), "\nWrite-Output 'x'");
        var r = await Controler("Api", "scripts");
        Assert.False(r.Conforme);
        Assert.Contains(r.Ecarts, e => e.StartsWith("scripts/mep/outil.ps1 :"));
    }

    [Fact]
    public async Task Un_fichier_supprime_est_refuse()
    {
        await Signer();
        File.Delete(Path.Combine(_racine, "Api", "database", "001_init.sql"));
        Assert.Contains((await Controler("Api")).Ecarts, e => e == "Api/database/001_init.sql : fichier absent");
    }

    [Theory]
    [InlineData("Api/pirate.dll")]
    [InlineData("Api/sous/dossier/pirate.exe")]
    [InlineData("scripts/nouveau.ps1")]
    public async Task Un_programme_ou_script_ajoute_est_refuse(string relatif)
    {
        await Signer();
        Ecrire(relatif, "x");
        var r = await Controler("Api", "scripts");
        Assert.False(r.Conforme);
        Assert.Contains(r.Ecarts, e => e.EndsWith("absent du manifeste") && e.StartsWith(relatif));
    }

    [Fact]
    public async Task Une_configuration_ecrite_sur_le_pc_n_est_pas_un_ecart()
    {
        await Signer();
        Ecrire("Api/appsettings.Https.json", "{\"Urls\":\"https://0.0.0.0:5443\"}");
        Ecrire("Api/appsettings.Production.json", "{}");
        Assert.True((await Controler("Api")).Conforme);
    }

    [Fact]
    public async Task Un_manifeste_modifie_ou_signe_par_une_autre_cle_est_refuse()
    {
        await Signer();
        var chemin = Path.Combine(_racine, ManifesteLivraison.NomManifeste);
        var contenu = File.ReadAllText(chemin);
        // Un pirate recalcule l'empreinte de sa dll et remplace le manifeste : la signature ne correspond plus
        File.WriteAllText(chemin, contenu.Replace("Tracodex.Api.dll", "Tracodex.Api.dlx"));
        var modifie = await Controler("Api");
        Assert.False(modifie.Conforme);
        Assert.Contains("signature", modifie.Resume());

        await Signer();
        using var autre = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        await Signer(autre);
        Assert.False((await Controler("Api")).Conforme);
    }

    [Fact]
    public async Task Sans_manifeste_ou_sans_cle_publique_la_livraison_est_refusee()
    {
        var absent = await Controler("Api");
        Assert.False(absent.Conforme);
        Assert.Contains("manifeste de livraison absent", absent.Resume());

        await Signer();
        var sansCle = await ControleLivraison.ControlerAsync(_racine, ["Api"], []);
        Assert.False(sansCle.Conforme);
        Assert.Contains("aucune clé publique", sansCle.Resume());
    }

    [Fact]
    public async Task Les_noms_de_dossiers_se_comparent_sans_casse()
    {
        await Signer();
        Assert.True((await ControleLivraison.ControlerAsync(_racine, ["api", "SCRIPTS"], Cles)).Conforme);
    }

    [Fact]
    public async Task Un_dossier_sans_entree_au_manifeste_est_refuse()
    {
        await Signer();
        var r = await Controler("Api_ancien");
        Assert.False(r.Conforme);
    }

    [Fact]
    public void La_cle_des_livraisons_est_distincte_de_celle_des_codes_d_offre()
    {
        var offre = new[] { CleEditeur.PrincipaleBase64, CleEditeur.SecoursBase64 }.Where(c => c.Length > 0).ToList();
        var livraison = new[] { CleLivraison.PrincipaleBase64, CleLivraison.SecoursBase64 }.Where(c => c.Length > 0).ToList();
        Assert.Empty(livraison.Intersect(offre));
        // Une clé publique de livraison, si elle est écrite, est bien une clé ECDSA P-256 lisible
        foreach (var c in livraison) { using var e = ECDsa.Create(); e.ImportSubjectPublicKeyInfo(Convert.FromBase64String(c), out _); }
    }

    [Fact]
    public void Aucune_cle_privee_n_est_dans_les_sources_de_la_livraison()
    {
        // Le code ne contient que des clés publiques (SubjectPublicKeyInfo) : jamais un bloc de clé privée
        var source = File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Application", "Livraison", "ManifesteLivraison.cs"));
        Assert.DoesNotContain("PRIVATE KEY", source);
    }

    private static string RacineDepot([System.Runtime.CompilerServices.CallerFilePath] string fichier = "")
    {
        var d = new DirectoryInfo(Path.GetDirectoryName(fichier)!);
        while (d is not null && !File.Exists(Path.Combine(d.FullName, "PharmaOfficine.slnx"))) d = d.Parent;
        return d?.FullName ?? throw new InvalidOperationException("Racine du dépôt introuvable.");
    }
}
