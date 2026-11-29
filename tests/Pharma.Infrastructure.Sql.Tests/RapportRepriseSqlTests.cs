using System.Security.Cryptography;
using Npgsql;
using Pharma.Application.Commun;
using Pharma.Application.Reprise;
using Pharma.Domain.Reprise;
using Pharma.Infrastructure.Reprise;

namespace Pharma.Infrastructure.Sql.Tests;

/// <summary>
/// Rapport de reprise (script 190) sur une copie jetable : lignes lues, rejetées (n° de ligne, raison) et ignorées en double, chargement,
/// fusionnées, totaux de contrôle, inscription en ajout seul et chaîne vérifiable, aucun nom de patient. Les empreintes SHA-256 de vrais fichiers
/// sont vérifiées sans base.
/// </summary>
[Trait("Categorie", "Sql")]
public sealed class RapportRepriseSqlTests(CopieSql copie) : IClassFixture<CopieSql>
{
    private static async IAsyncEnumerable<string?[]> Lignes(params string?[][] lignes)
    {
        foreach (var l in lignes) yield return l;
        await Task.CompletedTask;
    }

    [FactSql]
    public async Task Reprise_chargee_donne_un_rapport_exact_scelle_et_sans_nom_de_patient()
    {
        var reprise = new RepriseSql(copie.Source);
        var rapports = new RapportsRepriseSql(copie.Source);
        var session = await reprise.CreerSessionAsync("Ancien Essai 9.1", "super admin essai");

        // Produits : 4 lignes lues, le doublon de P1 (ligne 2) et la ligne sans désignation (ligne 3) sont rejetés
        var produits = await reprise.InsererAsync(session, CibleReprise.Produits, ["ref_source", "nom"],
            Lignes(["P1", "ESSAI PRODUIT UN"], ["P1", "ESSAI PRODUIT UN"], ["P3", ""], ["P2", "ESSAI PRODUIT DEUX"]));
        Assert.Equal((2, 1), produits);   // 3 lignes retenues, 2 insérées : un doublon ignoré

        // Stock : la ligne sans produit (ligne 3) est rejetée ; les deux lignes de P1 / L1 forment un seul lot ; P2 a une quantité nulle
        await reprise.InsererAsync(session, CibleReprise.Stock, ["ref_produit", "numero_lot", "date_peremption", "quantite", "prix_achat"],
            Lignes(["P1", "L1", "2030-01-31", "10", "100"], ["P1", "L1", "2030-01-31", "5", "100"], ["", "L9", "2030-01-31", "1", "1"], ["P2", "L2", "2030-01-31", "0", "50"]));

        // Clients : C2 a le n° d'assuré de C1 (doublon), la ligne 3 n'a pas de nom, la ligne 4 répète C1
        await reprise.InsererAsync(session, CibleReprise.Clients, ["ref_source", "nom", "num_assure", "solde_credit"],
            Lignes(["C1", "Dupontel Albert", "123456789", "1500"], ["C2", "Martinet Zoe", "123456789", "200"], ["C3", "", "555", "10"], ["C1", "Dupontel Albert", "123456789", "1500"]));

        await reprise.RapprocherEtControlerAsync(session);
        foreach (var p in new[] { "P1", "P2" }) await reprise.DeciderAsync(session, p, DecisionProduit.Creer, null);
        await reprise.ControlerAsync(session);
        await using (var cmd = copie.Verif.CreateCommand("SELECT id FROM utilisateur ORDER BY id LIMIT 1"))
            await reprise.ChargerAsync(session, (long)(await cmd.ExecuteScalarAsync())!, "super admin essai");

        await rapports.EnregistrerFichiersAsync(session, [new FichierRapport("produits", "produits.csv", "produits.csv", 42, new string('c', 64))]);
        var donnees = (await rapports.DonneesAsync(session))!;
        var nouveau = RapportsReprise.Construire(donnees, "charge", DateTime.UtcNow, "super admin essai");

        var produitsC = nouveau.Contenu.Categories.Single(c => c.Code == "produits");
        Assert.Equal((4, 2, 2, 0, 0), (produitsC.Lues, produitsC.Importees, produitsC.Rejetees, produitsC.Fusionnees, produitsC.NonChargees));
        var stock = nouveau.Contenu.Categories.Single(c => c.Code == "stock");
        Assert.Equal((4, 1, 1, 1, 1), (stock.Lues, stock.Importees, stock.Rejetees, stock.Fusionnees, stock.NonChargees));
        var clients = nouveau.Contenu.Categories.Single(c => c.Code == "clients");
        Assert.Equal((4, 1, 2, 1, 0), (clients.Lues, clients.Importees, clients.Rejetees, clients.Fusionnees, clients.NonChargees));

        // Lignes rejetées : n° de ligne et raison, jamais une valeur de la ligne
        Assert.Equal([("produits", 2), ("produits", 3), ("stock", 3), ("clients", 3), ("clients", 4)], donnees.Rejets.Select(r => (r.Categorie, r.Ligne!.Value)).ToArray());
        Assert.Contains("en double", donnees.Rejets.Single(r => r.Categorie == "produits" && r.Ligne == 2).Raison);
        Assert.Contains("obligatoire", donnees.Rejets.Single(r => r.Categorie == "clients" && r.Ligne == 3).Raison);

        // Totaux : valeur du stock identique, dettes clients 1700 dans le fichier source et 1500 chargées (le doublon attend la décision du titulaire)
        var stockValeur = nouveau.Contenu.Totaux.Single(t => t.Indicateur.StartsWith("Valeur du stock"));
        Assert.Equal((1500m, 1500m, 0m), (stockValeur.Source, stockValeur.Charge, stockValeur.Ecart));
        var dettes = nouveau.Contenu.Totaux.Single(t => t.Indicateur.StartsWith("Crédits clients"));
        Assert.Equal((1700m, 1500m, -200m), (dettes.Source, dettes.Charge, dettes.Ecart));
        Assert.Contains(nouveau.Contenu.Avertissements, a => a.Contains("doublon de n° d'assuré"));

        // Inscription en ajout seul : un seul rapport par reprise, relu à l'identique, chaîne sans rupture
        var id = await rapports.InscrireAsync(nouveau);
        Assert.Equal(id, await rapports.InscrireAsync(nouveau));
        Assert.Equal(id, await rapports.IdDeLaSessionAsync(session));
        var relu = (await rapports.LireAsync(id))!;
        Assert.Equal(("charge", "Ancien Essai 9.1", "super admin essai"), (relu.Issue, relu.Logiciel, relu.LancePar));
        Assert.Equal(nouveau.Contenu.Categories, relu.Contenu.Categories);
        Assert.Equal(new string('c', 64), relu.Contenu.Fichiers.Single().Sha256);
        var csv = (await rapports.RejetsCsvAsync(id))!;
        Assert.Equal(6, csv.TrimEnd().Split("\r\n").Length);   // en-tête + 5 lignes rejetées
        Assert.DoesNotContain("Dupontel", RapportsReprise.VersJson(relu.Contenu) + csv);
        Assert.DoesNotContain("Martinet", RapportsReprise.VersJson(relu.Contenu) + csv);
        Assert.Single((await rapports.ListerAsync("Essai 9", new DemandePage(1, 10))).Lignes);
        Assert.Empty((await rapports.ListerAsync("introuvable", new DemandePage(1, 10))).Lignes);

        await using (var cmd = copie.Verif.CreateCommand("SELECT count(*) FROM integrite_verifier('rapport_reprise') WHERE rang_rupture IS NOT NULL"))
            Assert.Equal(0L, (long)(await cmd.ExecuteScalarAsync())!);
        await using (var cmd = copie.Verif.CreateCommand("UPDATE rapport_reprise SET lues = 0"))
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
        await using (var cmd = copie.Verif.CreateCommand("DELETE FROM rapport_reprise"))
            await Assert.ThrowsAsync<PostgresException>(() => cmd.ExecuteNonQueryAsync());
    }

    [FactSql]
    public async Task Reprise_abandonnee_a_un_rapport_sans_rien_de_charge_et_une_reprise_ancienne_sans_releve_aussi()
    {
        var reprise = new RepriseSql(copie.Source);
        var rapports = new RapportsRepriseSql(copie.Source);
        var session = await reprise.CreerSessionAsync("Ancien Essai 2", "super admin essai");
        await reprise.InsererAsync(session, CibleReprise.Fournisseurs, ["ref_source", "raison_sociale", "solde"], Lignes(["F1", "GROSSISTE ESSAI", "300"], ["F2", "", "5"]));
        await reprise.AnnulerAsync(session);

        var donnees = (await rapports.DonneesAsync(session))!;
        var r = RapportsReprise.Construire(donnees, "annule", DateTime.UtcNow, "super admin essai");
        var f = r.Contenu.Categories.Single(c => c.Code == "fournisseurs");
        Assert.Equal((2, 0, 1, 0, 1), (f.Lues, f.Importees, f.Rejetees, f.Fusionnees, f.NonChargees));
        Assert.All(r.Contenu.Totaux, t => Assert.Null(t.Charge));
        Assert.Equal(300m, r.Contenu.Totaux.Single(t => t.Indicateur.StartsWith("Dettes grossistes")).Source);

        // Reprise d'avant le script 190 : aucun relevé de lecture
        await using (var cmd = copie.Verif.CreateCommand("DELETE FROM import.ligne_rejetee WHERE session_id = $1"))
        {
            cmd.Parameters.AddWithValue(session);
            await cmd.ExecuteNonQueryAsync();
        }
        await using (var cmd = copie.Verif.CreateCommand("DELETE FROM import.session_lecture WHERE session_id = $1"))
        {
            cmd.Parameters.AddWithValue(session);
            await cmd.ExecuteNonQueryAsync();
        }
        var ancien = RapportsReprise.Construire((await rapports.DonneesAsync(session))!, "annule", DateTime.UtcNow, null);
        Assert.Contains(ancien.Contenu.Avertissements, a => a.Contains("Relevé de lecture non conservé"));
        Assert.Equal(1, ancien.Contenu.Categories.Single().Lues);
    }

    [Fact]
    public async Task Empreintes_sha256_des_vrais_fichiers_csv_sans_modifier_les_fichiers()
    {
        var dossier = Path.Combine(Path.GetTempPath(), "pharma_empreintes_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dossier);
        try
        {
            var fichier = Path.Combine(dossier, "Produits.csv");
            await File.WriteAllTextAsync(fichier, "ref;nom\r\nP1;Essai\r\n");
            var avant = await File.ReadAllBytesAsync(fichier);
            var attendu = Convert.ToHexStringLower(SHA256.HashData(avant));
            var chaine = $"Driver={{{"Lecteur CSV intégré (Pharma Officine)"}}};Dbq={dossier};";

            var r = await new EmpreintesSourceReprise().EmpreintesAsync(chaine, [(CibleReprise.Produits, "produits.csv"), (CibleReprise.Stock, "absent.csv")]);

            Assert.Equal(new FichierRapport("produits", "produits.csv", "Produits.csv", avant.Length, attendu), r[0]);
            Assert.Equal(new FichierRapport("stock", "absent.csv", null, null, null), r[1]);   // pas de fichier : pas d'empreinte, jamais inventée
            Assert.Equal(avant, await File.ReadAllBytesAsync(fichier));
            Assert.DoesNotContain(dossier, r[0].NomFichier);   // seul le nom du fichier est gardé, pas son dossier
        }
        finally
        {
            Directory.Delete(dossier, true);
        }
    }
}
