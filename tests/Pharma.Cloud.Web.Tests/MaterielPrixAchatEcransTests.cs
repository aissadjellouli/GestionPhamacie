using System.Text.RegularExpressions;
using Npgsql;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Script central 107 : droit « voit les prix d'achat et marges » par compte éditeur. Action de l'écran « Comptes » (éditeur seulement, code,
/// débit limité), un message pour chaque statut de la base, écrans du catalogue, des formules et des commandes qui cachent prix d'achat et
/// marges sans le droit, et parcours par le dépôt sur une base jetable.
/// </summary>
public class MaterielPrixAchatEcransTests
{
    private const string MotDePasse = "Essai-Prix-2026!";

    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);
    private static string Racine(params string[] chemin) => Path.Combine([Depot.Racine(), .. chemin]);
    private static string Source(params string[] chemin) => File.ReadAllText(Racine(["src", "Pharma.Cloud.Web", .. chemin]));
    private static string Script => File.ReadAllText(Racine("database", "migration", "cloud", "107_materiel_droit_prix_achat.sql"));

    [Fact]
    public void L_action_du_droit_est_celle_de_l_editeur_seulement()
    {
        var chemin = $"/actions/comptes/{Guid.NewGuid()}/prix-achat";
        Assert.Null(ControleAcces.Redirection(chemin, S("editeur")));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection(chemin, S("titulaire")));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection(chemin, S("technicien")));
        var source = Source("Points", "ActionsEnvoiCodes.cs");
        var debut = source.IndexOf("g.MapPost(\"/comptes/{compte:guid}/prix-achat\"", StringComparison.Ordinal);
        Assert.True(debut > 0);
        var corps = source[debut..source.IndexOf(".RequireRateLimiting(\"code\");", debut, StringComparison.Ordinal)];
        Assert.Contains("ctx.Session() is not { Editeur: true }", corps);
        Assert.Contains("codes.EmpreinteAction(ActionsCode.Editeur", corps);
    }

    [Fact]
    public void Chaque_statut_de_la_base_a_son_message()
    {
        var debut = Script.IndexOf("CREATE OR REPLACE FUNCTION cloud_ecran_prixachat_regler(", StringComparison.Ordinal);
        var corps = Script[debut..Script.IndexOf("END $$;", debut, StringComparison.Ordinal)];
        var statuts = Regex.Matches(corps, @"THEN '([a-z_]+)'").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Equal(new[] { "inconnu", "role", "droit", "dernier" }, statuts);
        foreach (var s in statuts.Append("refuse")) Assert.True(Messages.Erreurs.ContainsKey("compteprix_" + s), s);
        Assert.NotNull(Messages.Reussite("compteprix_change"));
        Assert.True(Messages.Erreurs.ContainsKey("matarticle_prix_droit"));
        Assert.True(Messages.Erreurs.ContainsKey("matcmdligne_prix_droit"));
    }

    [Theory]
    [InlineData("MaterielCatalogue.razor", "@if (VoitPrix)")]
    [InlineData("MaterielFormules.razor", "@if (VoitPrix) { <td class=\"nombre\">@MaterielLibelles.Montant(Table.Valeur(l, \"prix_achat_total\"))</td> }")]
    [InlineData("MaterielCommandes.razor", "@(VoitPrix ? $\" · achat")]
    public void Les_ecrans_cachent_prix_d_achat_et_marges_sans_le_droit(string page, string attendu)
    {
        var source = Source("Composants", "Pages", page);
        Assert.Contains(attendu, source);
        Assert.Contains("VoitPrix = await Depot.PrixAchatVoitAsync(jeton, ct);", source);
    }

    [Fact]
    public void La_rubrique_prix_d_achat_n_est_proposee_qu_aux_comptes_editeur()
    {
        var comptes = Source("Composants", "Pages", "Comptes.razor");
        Assert.Contains("@if (Table.Valeur(Choisi, \"role\") as string == \"editeur\")", comptes);
        Assert.Contains("action=\"@($\"actions/comptes/{Compte}/prix-achat\")\"", comptes);
        Assert.Contains("Formulaire=\"compte-prix\"", comptes);
        Assert.True(SaisiesGardees.FormulaireValide("compte-prix"));
        Assert.True(SaisiesGardees.Gardable("voit"));
    }

    private static async Task<(DepotEcrans Depot, string Empreinte, CodesSecondFacteur Codes)> PreparerAsync(BaseCentraleJetable b, string identifiant)
    {
        await b.ExecuterAsync($"SELECT cloud_compte_distant_creer('{identifiant}', 'Compte {identifiant}', 'editeur', $1, NULL, 'm@exemple.invalid', 'tests')",
            BCrypt.Net.BCrypt.HashPassword(MotDePasse, 12));
        await b.ExecuterAsync($"UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant = '{identifiant}'");
        var depot = new DepotEcrans(NpgsqlDataSource.Create(b.ConnexionEcrans));
        var ct = CancellationToken.None;
        var codes = new CodesSecondFacteur();
        var (compte, _) = await depot.DebutConnexionAsync(identifiant, ct);
        var j1 = Jetons.Nouveau();
        await depot.FinConnexionAsync(compte, true, Jetons.Empreinte(j1), ct);
        await depot.CreerCodeAsync(Jetons.Empreinte(j1), "connexion", codes.Empreinte("connexion", "111111")!, "fichier", null, ct);
        var j2 = Jetons.Nouveau();
        Assert.Equal(("ok", "ouverte"), await depot.ValiderCodeConnexionAsync(Jetons.Empreinte(j1), codes.Empreinte("connexion", "111111"), Jetons.Empreinte(j2), ct));
        return (depot, Jetons.Empreinte(j2), codes);
    }

    [FactBaseCentrale]
    public async Task Base_droit_retire_puis_rendu_par_le_depot()
    {
        using var b = BaseCentraleJetable.Creer();
        Assert.NotNull(b);
        var (depot, jeton, codes) = await PreparerAsync(b, "editeur.prixa");
        var (depotB, jetonB, _) = await PreparerAsync(b, "editeur.prixb");
        var ct = CancellationToken.None;
        await b.ExecuterAsync("INSERT INTO materiel_fournisseur (raison_sociale, mode_vente, statut) VALUES ('Fournisseur Prix', 'revente', 'actif')");
        await b.ExecuterAsync("""
            INSERT INTO materiel_article (type_materiel, marque, modele, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois)
            SELECT 'onduleur', 'MarquePrix', 'OND-P', id, 1000, 'montant', 250, 12 FROM materiel_fournisseur
            """);
        var b2 = (Guid)(await b.ScalaireAsync("SELECT id FROM compte_distant WHERE identifiant = 'editeur.prixb'"))!;

        Assert.True(await depotB.PrixAchatVoitAsync(jetonB, ct));
        Assert.Equal(("editeur", true), await depot.PrixAchatLireAsync(jeton, b2, ct));
        Assert.Null(await depot.PrixAchatLireAsync(jeton, Guid.NewGuid(), ct));
        await b.ExecuterAsync("DELETE FROM code_second_facteur");
        Assert.Equal("envoye", (await depot.CreerCodeAsync(jeton, "action", codes.Empreinte(ActionsCode.ObjetEmpreinte(ActionsCode.Editeur), "424242")!, "fichier", ActionsCode.Editeur, ct)).Statut);
        Assert.Equal("ok", await depot.PrixAchatReglerAsync(jeton, b2, false, codes.EmpreinteAction(ActionsCode.Editeur, "424242"), ct));
        Assert.False(await depotB.PrixAchatVoitAsync(jetonB, ct));

        var vueB = await depotB.MaterielArticlesAsync(jetonB, "OND-P", null, null, null, 1, 20, ct);
        Assert.Null(vueB.Valeur(vueB.Lignes[0], "prix_achat"));
        Assert.Equal(1250m, vueB.Valeur(vueB.Lignes[0], "prix_vente"));
        var vueA = await depot.MaterielArticlesAsync(jeton, "OND-P", null, null, null, 1, 20, ct);
        Assert.Equal(1000m, vueA.Valeur(vueA.Lignes[0], "prix_achat"));
        Assert.Equal("droit", await depotB.PrixAchatReglerAsync(jetonB, b2, true, "x", ct));
    }
}
