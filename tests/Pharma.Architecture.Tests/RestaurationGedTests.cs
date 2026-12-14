using System.Security.Cryptography;
using Pharma.Application.Sauvegardes;
using Pharma.Domain.Commun;
using Pharma.Infrastructure.Sauvegardes;

namespace Pharma.Architecture.Tests;

/// <summary>Restauration de la GED sur disque : rien n'est supprimé, un document plus récent au serveur est gardé.</summary>
public sealed class RestaurationGedTests : IDisposable
{
    private readonly string racine = Path.Combine(Path.GetTempPath(), "restauration-ged-" + Guid.NewGuid().ToString("N"));
    private string Source => Path.Combine(racine, "externe", "GED");
    private string Serveur => Path.Combine(racine, "serveur");

    public void Dispose()
    {
        try { Directory.Delete(racine, recursive: true); } catch (IOException) { }
    }

    private static void Ecrire(string chemin, string contenu, DateTime date)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
        File.WriteAllText(chemin, contenu);
        File.SetLastWriteTimeUtc(chemin, date);
    }

    [Fact]
    public void Documents_manquants_ou_plus_anciens_recopies_jamais_les_plus_recents()
    {
        var hier = DateTime.UtcNow.AddDays(-1);
        Ecrire(Path.Combine(Source, "Factures", "F-1.pdf"), "sauvegarde", hier);               // absent au serveur
        Ecrire(Path.Combine(Source, "Factures", "F-2.pdf"), "sauvegarde", hier);               // plus récent au serveur
        Ecrire(Path.Combine(Source, "Rapports", "R-1.pdf"), "sauvegarde", hier);               // plus ancien au serveur
        Ecrire(Path.Combine(Source, "Sauvegardes", "pharmacie_1.dump"), "base", hier);          // jamais recopié
        Ecrire(Path.Combine(Serveur, "Factures", "F-2.pdf"), "serveur récent", DateTime.UtcNow);
        Ecrire(Path.Combine(Serveur, "Rapports", "R-1.pdf"), "serveur ancien", hier.AddDays(-5));
        Ecrire(Path.Combine(Serveur, "Retours", "seul-au-serveur.pdf"), "serveur", hier);

        var copies = new StockagePgDump("Host=localhost;Database=x;Username=x", null).RestaurerDocuments(Source, Serveur);

        Assert.Equal(2, copies);
        Assert.Equal("sauvegarde", File.ReadAllText(Path.Combine(Serveur, "Factures", "F-1.pdf")));
        Assert.Equal("serveur récent", File.ReadAllText(Path.Combine(Serveur, "Factures", "F-2.pdf")));
        Assert.Equal("sauvegarde", File.ReadAllText(Path.Combine(Serveur, "Rapports", "R-1.pdf")));
        Assert.True(File.Exists(Path.Combine(Serveur, "Retours", "seul-au-serveur.pdf")));
        Assert.False(Directory.Exists(Path.Combine(Serveur, "Sauvegardes")));
        Assert.Empty(Directory.GetFiles(Serveur, "*.partiel", SearchOption.AllDirectories));
    }

    // GED chiffrée (2026-12-14) : aller-retour réel sur disque, du chiffrement de la sauvegarde à la restauration de l'application
    private const string MotDePasseCle = "Sauvegardes-Officine-2026";
    private static readonly Lazy<CleRestaurationCreee> Cle = new(() => CleRestauration.Creer(MotDePasseCle, new DateTime(2026, 12, 14, 9, 0, 0, DateTimeKind.Utc), 100_000));
    private static StockagePgDump Stockage => new("Host=localhost;Database=x;Username=x", null);
    private string Ged => Path.Combine(racine, "ged-serveur");

    /// <summary>Documents de toutes tailles (vide, petit, plusieurs blocs) dans plusieurs dossiers, plus une sauvegarde de la base (jamais copiée).</summary>
    private Dictionary<string, byte[]> PreparerGed()
    {
        var documents = new Dictionary<string, byte[]>
        {
            [Path.Combine("Factures", "F-1.pdf")] = RandomNumberGenerator.GetBytes(1),
            [Path.Combine("Factures", "vide.pdf")] = [],
            [Path.Combine("Ordonnances", "2026", "O-1.jpg")] = RandomNumberGenerator.GetBytes(3 * 1024 * 1024 + 17),
            [Path.Combine("Registre", "R-1.pdf")] = RandomNumberGenerator.GetBytes(70_000),
        };
        var hier = DateTime.UtcNow.AddDays(-1);
        foreach (var (nom, octets) in documents)
        {
            var chemin = Path.Combine(Ged, nom);
            Directory.CreateDirectory(Path.GetDirectoryName(chemin)!);
            File.WriteAllBytes(chemin, octets);
            File.SetLastWriteTimeUtc(chemin, hier);
        }
        Ecrire(Path.Combine(Ged, "Sauvegardes", "pharmacie_1.dump"), "base", hier);
        return documents;
    }

    [Fact]
    public void GED_chiffree_sur_le_disque_puis_restauree_a_l_identique_avec_la_cle()
    {
        var documents = PreparerGed();

        Assert.Equal(documents.Count, Stockage.CopierDocumentsChiffres(Ged, Source, "Sauvegardes", Cle.Value.ClePublique));

        // Sur le disque externe : uniquement des fichiers chiffrés, aucun contenu en clair, jamais la sauvegarde de la base
        var surDisque = Directory.GetFiles(Source, "*", SearchOption.AllDirectories);
        Assert.Equal(documents.Count, surDisque.Length);
        Assert.All(surDisque, f => Assert.EndsWith(ChiffrementSauvegarde.Extension, f));
        var gros = File.ReadAllBytes(Path.Combine(Source, "Registre", "R-1.pdf" + ChiffrementSauvegarde.Extension));
        Assert.False(gros.AsSpan().IndexOf(documents[Path.Combine("Registre", "R-1.pdf")].AsSpan(0, 64)) >= 0);
        // Sauvegarde suivante sans changement : rien n'est rechiffré
        Assert.Equal(0, Stockage.CopierDocumentsChiffres(Ged, Source, "Sauvegardes", Cle.Value.ClePublique));

        // Restauration de l'application, avec le mot de passe puis avec le code de secours : documents identiques octet pour octet
        foreach (var secret in new[] { MotDePasseCle, Cle.Value.CodeSecours })
        {
            var serveur = Path.Combine(racine, "restaure-" + (secret == MotDePasseCle ? "mdp" : "secours"));
            using var cle = CleRestauration.Ouvrir(Cle.Value.FichierCle, secret);
            Assert.Equal(documents.Count, Stockage.RestaurerDocuments(Source, serveur, cle.ClePrivee));
            foreach (var (nom, octets) in documents)
                Assert.Equal(octets, File.ReadAllBytes(Path.Combine(serveur, nom)));
            Assert.Empty(Directory.GetFiles(serveur, "*" + ChiffrementSauvegarde.Extension, SearchOption.AllDirectories));
            Assert.Empty(Directory.GetFiles(serveur, "*.restaure", SearchOption.AllDirectories));
        }
    }

    [Fact]
    public void GED_chiffree_sans_cle_refusee_et_document_altere_jamais_recopie()
    {
        var documents = PreparerGed();
        Stockage.CopierDocumentsChiffres(Ged, Source, "Sauvegardes", Cle.Value.ClePublique);

        // Sans clé : refus avant toute copie
        var sansCle = Path.Combine(racine, "sans-cle");
        Assert.Throws<RegleMetierException>(() => Stockage.RestaurerDocuments(Source, sansCle));
        Assert.False(Directory.Exists(sansCle) && Directory.EnumerateFiles(sansCle, "*", SearchOption.AllDirectories).Any());

        // Mauvais secret : la clé ne s'ouvre pas
        Assert.Throws<RegleMetierException>(() => CleRestauration.Ouvrir(Cle.Value.FichierCle, "mauvais-secret"));

        // Un octet changé dans un document : ce document n'est pas écrit, les autres sont restaurés, l'erreur le nomme
        var altere = Path.Combine(Source, "Ordonnances", "2026", "O-1.jpg" + ChiffrementSauvegarde.Extension);
        var octetsAlteres = File.ReadAllBytes(altere);
        octetsAlteres[octetsAlteres.Length / 2] ^= 1;
        File.WriteAllBytes(altere, octetsAlteres);
        var serveur = Path.Combine(racine, "restaure-altere");
        using var cle = CleRestauration.Ouvrir(Cle.Value.FichierCle, MotDePasseCle);
        var refus = Assert.Throws<RegleMetierException>(() => Stockage.RestaurerDocuments(Source, serveur, cle.ClePrivee));
        Assert.Contains("O-1.jpg", refus.Message);
        Assert.False(File.Exists(Path.Combine(serveur, "Ordonnances", "2026", "O-1.jpg")));
        Assert.Empty(Directory.GetFiles(serveur, "*.restaure", SearchOption.AllDirectories));
        Assert.Equal(documents[Path.Combine("Factures", "F-1.pdf")], File.ReadAllBytes(Path.Combine(serveur, "Factures", "F-1.pdf")));

        // Clé d'une autre officine : rien n'est écrit
        var autre = CleRestauration.Creer(MotDePasseCle, DateTime.UtcNow, 100_000);
        using var autreCle = CleRestauration.Ouvrir(autre.FichierCle, MotDePasseCle);
        var serveurAutre = Path.Combine(racine, "restaure-autre-cle");
        Assert.Throws<RegleMetierException>(() => Stockage.RestaurerDocuments(Source, serveurAutre, autreCle.ClePrivee));
        Assert.Empty(Directory.Exists(serveurAutre) ? Directory.GetFiles(serveurAutre, "*", SearchOption.AllDirectories) : []);
    }

    [Fact]
    public void Copie_de_securite_avant_restauration_jamais_supprimee_par_la_retention()
    {
        var dossier = Path.Combine(racine, "Sauvegardes");
        var ancien = DateTime.UtcNow.AddDays(-30);
        Ecrire(Path.Combine(dossier, "pharmacie_20261001_220000.dump"), "x", ancien);
        Ecrire(Path.Combine(dossier, "pharmacie_avant_restauration_20261001_120000.dump"), "x", ancien);

        var supprimes = new StockagePgDump("Host=localhost;Database=x;Username=x", null).SupprimerAvant(dossier, DateTime.Now.AddDays(-7));

        Assert.Equal(1, supprimes);
        Assert.True(File.Exists(Path.Combine(dossier, "pharmacie_avant_restauration_20261001_120000.dump")));
    }
}
