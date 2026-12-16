using System.Text.RegularExpressions;
using Npgsql;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Script central 103, service matériel lot 2 : écran de l'ÉDITEUR « Commandes de matériel » : accès réservé à l'éditeur, code de confirmation exigé
/// pour toute écriture, saisie gardée, un message pour chaque statut de la base, listes fermées identiques à celles de la base, étapes en ordre strict,
/// navigation, et parcours complet par le dépôt sur une base jetable.
/// </summary>
public class MaterielCommandesEcransTests
{
    private const string MotDePasse = "Essai-Commandes-2026!";
    private const string Ecran = "/materiel/commandes";

    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static readonly string[] Actions =
        ["/actions/materiel/commandes/annuler", "/actions/materiel/commandes/avancer", "/actions/materiel/commandes/creer", "/actions/materiel/commandes/entete",
         "/actions/materiel/commandes/formule", "/actions/materiel/commandes/installation", "/actions/materiel/commandes/ligne", "/actions/materiel/commandes/piece"];

    private static string Racine(params string[] chemin) => Path.Combine([Depot.Racine(), .. chemin]);
    private static string Source(params string[] chemin) => File.ReadAllText(Racine(["src", "Pharma.Cloud.Web", .. chemin]));
    private static string Script => File.ReadAllText(Racine("database", "migration", "cloud", "103_materiel_commandes.sql"));
    private static string PageSource => Source("Composants", "Pages", "MaterielCommandes.razor");

    // ------------------------------------------------------------------ accès : éditeur seulement

    [Fact]
    public void Ecran_et_actions_de_l_editeur_seulement()
    {
        foreach (var c in Actions.Append(Ecran))
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
    }

    [Fact]
    public void La_page_est_declaree_et_chaque_action_est_mappee()
    {
        Assert.Contains($"@page \"{Ecran}\"", PageSource);
        var posts = Regex.Matches(Source("Points", "ActionsMaterielCommandes.cs"), @"MapPost\(""(/[^""]+)""").Select(m => "/actions" + m.Groups[1].Value).Order();
        Assert.Equal(Actions.Order(), posts);
        Assert.Contains("ActionsMaterielCommandes.Mapper(g);", Source("Points", "ActionsEcrans.cs"));
        // Chaque formulaire de la page vise une action mappée
        var cibles = Regex.Matches(PageSource, @"<form method=""post"" action=""([^""]+)""").Select(m => "/" + m.Groups[1].Value).Distinct().Order();
        Assert.Equal(Actions.Order(), cibles);
    }

    [Fact]
    public void Chaque_action_verifie_la_session_de_l_editeur_limite_le_debit_et_exige_le_code()
    {
        var source = Source("Points", "ActionsMaterielCommandes.cs");
        Assert.Equal(Actions.Length, Regex.Matches(source, @"ctx\.Session\(\) is not \{ Editeur: true \}\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"\.RequireRateLimiting\(""code""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"codes\.EmpreinteAction\(ActionsCode\.Editeur, code\)").Count);
    }

    [Fact]
    public void Chaque_formulaire_a_son_jeton_son_code_un_identifiant_gardable_et_des_champs_gardables()
    {
        var page = PageSource;
        var posts = Regex.Matches(page, "<form method=\"post\"").Count;
        Assert.Equal(8, posts);
        Assert.Equal(posts, Regex.Matches(page, "<AntiforgeryToken />").Count);
        Assert.Equal(posts, Regex.Matches(page, "<ChampCode Action=\"editeur\"").Count);
        var formulaires = Regex.Matches(page, @"private const string F\w* = ""([^""]+)"";").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(posts, formulaires.Distinct().Count());
        foreach (var f in formulaires) Assert.True(SaisiesGardees.FormulaireValide(f), f);
        foreach (Match m in Regex.Matches(page, @"<(?:input|select|textarea)\b[^>]*\bname=""([^""@]+)"""))
            if (m.Groups[1].Value is not ("code" or "retour" or "formulaire" or "action"))
                Assert.True(SaisiesGardees.Gardable(m.Groups[1].Value), m.Groups[1].Value);
        Assert.DoesNotContain("style=\"", page);
        Assert.DoesNotContain("@onclick", page);
        Assert.DoesNotContain("@rendermode", page);
    }

    // ------------------------------------------------------------------ messages : un texte pour chaque statut de la base

    [Theory]
    [InlineData("cloud_ecran_matcommande_creer", "matcmd_")]
    [InlineData("cloud_ecran_matcommande_entete", "matcmd_")]
    [InlineData("cloud_ecran_matcommande_ligne", "matcmdligne_")]
    [InlineData("cloud_ecran_matcommande_formule", "matcmdformule_")]
    [InlineData("cloud_ecran_matcommande_installation", "matcmdinstall_")]
    [InlineData("cloud_ecran_matcommande_avancer", "matcmdetape_")]
    [InlineData("cloud_ecran_matcommande_annuler", "matcmdannul_")]
    [InlineData("cloud_ecran_matcommande_piece", "matcmdpiece_")]
    public void Chaque_statut_de_la_base_a_son_message(string fonction, string prefixe)
    {
        var debut = Script.IndexOf("CREATE OR REPLACE FUNCTION " + fonction + "(", StringComparison.Ordinal);
        Assert.True(debut >= 0);
        var corps = Script[debut..Script.IndexOf("END $$;", debut, StringComparison.Ordinal)];
        // L'étape suivante (CASE … WHEN 'brouillon' THEN 'envoye' …) n'est pas un statut
        var statuts = Regex.Matches(corps, @"THEN '([a-z]+)'").Select(m => m.Groups[1].Value).Distinct()
            .Where(x => !MaterielLibelles.Etapes.Any(e => e.Cle == x)).ToList();
        Assert.NotEmpty(statuts);
        foreach (var s in statuts)
        {
            Assert.True(Messages.Erreurs.ContainsKey(prefixe + s), prefixe + s);
            // Un statut propre à l'action ne doit jamais être pris pour un statut du code de confirmation
            Assert.False(Messages.EstStatutCode(s), s);
        }
        Assert.True(Messages.Erreurs.ContainsKey(prefixe + "refuse"));
        Assert.Equal(prefixe + statuts[0], ActionsMateriel.Cle(prefixe, statuts[0]));
        Assert.Equal("faux", ActionsMateriel.Cle(prefixe, "faux"));
        Assert.Equal(prefixe + "refuse", ActionsMateriel.Cle(prefixe, "inattendu"));
    }

    [Fact]
    public void Chaque_message_de_reussite_envoye_existe()
    {
        var cles = Regex.Matches(Source("Points", "ActionsMaterielCommandes.cs"), @"\b(matcmd[a-z]*_[a-z]+)\b").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.Equal(9, cles.Count);
        foreach (var c in cles) Assert.NotNull(Messages.Reussite(c));
    }

    // ------------------------------------------------------------------ listes fermées et étapes

    private static string[] Liste(string contrainte)
    {
        var m = Regex.Match(Script, contrainte + @"\s+CHECK \(\w+ IN \(([^)]*)\)", RegexOptions.Singleline);
        Assert.True(m.Success, contrainte);
        return Regex.Matches(m.Groups[1].Value, "'([a-z_]+)'").Select(x => x.Groups[1].Value).ToArray();
    }

    [Fact]
    public void Les_listes_fermees_sont_celles_des_contraintes_de_la_base()
    {
        Assert.Equal(Liste("ck_materiel_commande_etape"), MaterielLibelles.Etapes.Select(x => x.Cle));
        Assert.Equal(Liste("ck_materiel_commande_mode"), MaterielLibelles.Modes.Select(x => x.Cle));
        Assert.Equal(Liste("ck_materiel_commande_reglement"), MaterielLibelles.Reglements.Select(x => x.Cle));
        Assert.Equal(Liste("ck_materiel_commande_monteur"), MaterielLibelles.Monteurs.Select(x => x.Cle));
        Assert.Equal(Liste("ck_materiel_commande_piece_type"), MaterielLibelles.Pieces.Select(x => x.Cle));
        Assert.Equal(Liste("ck_materiel_commande_piece_etat"), MaterielLibelles.EtatsReversement.Select(x => x.Cle));
        // Chaque type de pièce appartient à un mode et un seul
        var revente = MaterielLibelles.PiecesDuMode("revente").Select(x => x.Cle).ToList();
        var relation = MaterielLibelles.PiecesDuMode("mise_en_relation").Select(x => x.Cle).ToList();
        Assert.Equal(["facture_pharmacien", "facture_achat"], revente);
        Assert.Equal(["facture_fournisseur", "facture_marge", "reversement"], relation);
        Assert.Empty(revente.Intersect(relation));
    }

    [Fact]
    public void Les_etapes_se_suivent_dans_l_ordre_de_la_base()
    {
        var suite = new List<string> { "brouillon" };
        while (MaterielLibelles.EtapeSuivante(suite[^1]) is { } e) suite.Add(e);
        Assert.Equal(["brouillon", "envoye", "accepte", "paye", "commande", "livre", "installe"], suite);
        Assert.Null(MaterielLibelles.EtapeSuivante("annule"));
        // Même suite que celle de la fonction de la base
        var debut = Script.IndexOf("CREATE OR REPLACE FUNCTION cloud_ecran_matcommande_avancer(", StringComparison.Ordinal);
        var corps = Script[debut..Script.IndexOf("END $$;", debut, StringComparison.Ordinal)];
        foreach (var (de, vers) in suite.Zip(suite.Skip(1))) Assert.Contains($"WHEN '{de}' THEN '{vers}'", corps);
        Assert.True(MaterielLibelles.DevisModifiable("envoye"));
        Assert.False(MaterielLibelles.DevisModifiable("accepte"));
        Assert.True(MaterielLibelles.Annulable("commande"));
        Assert.False(MaterielLibelles.Annulable("livre"));
        Assert.False(MaterielLibelles.PiecesOuvertes("envoye"));
        Assert.True(MaterielLibelles.PiecesOuvertes("installe"));
        Assert.False(MaterielLibelles.PiecesOuvertes("annule"));
    }

    [Fact]
    public void Adresse_sans_choix_garde_les_filtres()
    {
        Assert.Equal("/materiel/commandes?page=2&etape=paye", ActionsMaterielCommandes.SansChoix("/materiel/commandes?commande=4&page=2&etape=paye&action=pieces&piece=9"));
        Assert.Equal("/materiel/commandes?page=1", ActionsMaterielCommandes.SansChoix("/materiel/commandes?action=creer&officine_texte=essai"));
    }

    // ------------------------------------------------------------------ navigation

    [Fact]
    public void L_ecran_est_range_sous_officines_avec_son_fil_d_ariane()
    {
        var d = Navigation.DomaineEditeur(Ecran);
        Assert.Equal("officines", d?.Cle);
        Assert.True(Navigation.MenuLateral(d, Ecran));
        var fil = Navigation.FilEditeur(Ecran);
        Assert.Equal(["Officines", "Matériel"], fil.Select(m => m.Libelle));   // écran d'arrivée de la rubrique « Matériel » (2026-12-16)
        Assert.Equal("Commandes", Navigation.Onglets(d, Ecran)[0].Court);
        Assert.Equal(5, Navigation.Editeur.Count);
    }

    // ------------------------------------------------------------------ parcours complet par le dépôt, sur une base jetable

    private static async Task<(DepotEcrans Depot, string Empreinte, CodesSecondFacteur Codes)> PreparerAsync(BaseCentraleJetable b, string identifiant, string role)
    {
        await b.ExecuterAsync($"SELECT cloud_compte_distant_creer('{identifiant}', 'Compte essai', '{role}', $1, NULL, 'm@exemple.invalid', 'tests')", BCrypt.Net.BCrypt.HashPassword(MotDePasse, 12));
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
    public async Task Base_devis_lignes_etapes_installation_pieces_et_annulation_par_le_depot()
    {
        using var b = BaseCentraleJetable.Creer();
        Assert.NotNull(b);
        var (depot, jeton, codes) = await PreparerAsync(b, "editeur.commandes", "editeur");
        var ct = CancellationToken.None;
        var n = 300000;
        async Task<string> Code()
        {
            await b.ExecuterAsync("DELETE FROM code_second_facteur");   // limite de 5 codes par quart d'heure : base jetable
            var chiffres = (++n).ToString();
            Assert.Equal("envoye", (await depot.CreerCodeAsync(jeton, "action", codes.Empreinte(ActionsCode.ObjetEmpreinte(ActionsCode.Editeur), chiffres)!, "fichier", ActionsCode.Editeur, ct)).Statut);
            return codes.EmpreinteAction(ActionsCode.Editeur, chiffres)!;
        }
        var officine = Guid.NewGuid();
        await b.ExecuterAsync($"INSERT INTO officine (id, libelle) VALUES ('{officine}', 'Pharmacie Essai Commandes')");
        // Catalogue d'essai saisi par le propriétaire de la base (le lot 1 a ses propres tests)
        await b.ExecuterAsync("INSERT INTO materiel_fournisseur (raison_sociale, mode_vente, statut) VALUES ('Fournisseur Commandes', 'revente', 'actif')");
        await b.ExecuterAsync("""
            INSERT INTO materiel_article (type_materiel, marque, modele, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois)
            SELECT 'ordinateur', 'Lenovo', 'M70', id, 50000, 'pourcentage', 10, 24 FROM materiel_fournisseur
            """);
        var article = (long)(await b.ScalaireAsync("SELECT id FROM materiel_article"))!;
        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);

        // Liste vide, officines proposées seulement avec un texte
        Assert.Empty((await depot.MatCommandesAsync(jeton, null, null, null, 1, 20, ct)).Lignes);
        Assert.Empty((await depot.MatCommandeOfficinesAsync(jeton, null, ct)).Lignes);
        Assert.Single((await depot.MatCommandeOfficinesAsync(jeton, "essai commandes", ct)).Lignes);

        // Création : refus de forme sans code consommé, code faux, création
        Assert.Equal("officine", (await depot.MatCommandeCreerAsync(jeton, null, "revente", aujourdhui.AddDays(30), "x", ct)).Statut);
        Assert.Equal("validite", (await depot.MatCommandeCreerAsync(jeton, officine, "revente", null, "x", ct)).Statut);
        Assert.Equal("mode", (await depot.MatCommandeCreerAsync(jeton, officine, new string('m', 200), aujourdhui.AddDays(30), "x", ct)).Statut);
        await Code();
        Assert.Equal("faux", (await depot.MatCommandeCreerAsync(jeton, officine, "revente", aujourdhui.AddDays(30), codes.EmpreinteAction(ActionsCode.Editeur, "999999"), ct)).Statut);
        var (statut, commande) = await depot.MatCommandeCreerAsync(jeton, officine, "revente", aujourdhui.AddDays(30), await Code(), ct);
        Assert.Equal("ok", statut);
        Assert.NotNull(commande);
        var c = commande.Value;
        var fiche = await depot.MatCommandeAsync(jeton, c, ct);
        Assert.Single(fiche.Lignes);
        Assert.Equal("brouillon", fiche.Valeur(fiche.Lignes[0], "etape"));
        Assert.Matches(@"^D-\d{4}-0001$", (string)fiche.Valeur(fiche.Lignes[0], "numero")!);
        Assert.Empty((await depot.MatCommandeAsync(jeton, 999_999, ct)).Lignes);

        // Lignes : quantité illisible (null) et marge incomplète refusées ; ajout à la marge du catalogue ; marge à zéro
        Assert.Equal("quantite", await depot.MatCommandeLigneAsync(jeton, c, article, null, null, null, "x", ct));
        Assert.Equal("marge", await depot.MatCommandeLigneAsync(jeton, c, article, 1, "montant", null, "x", ct));
        Assert.Equal("ok", await depot.MatCommandeLigneAsync(jeton, c, article, 2, null, null, await Code(), ct));
        var lignes = await depot.MatCommandeLignesAsync(jeton, c, ct);
        Assert.Single(lignes.Lignes);
        Assert.Equal(55000.00m, lignes.Valeur(lignes.Lignes[0], "prix_vente"));
        Assert.Equal(110000.00m, lignes.Valeur(lignes.Lignes[0], "total_vente"));
        Assert.Equal("Lenovo M70", lignes.Valeur(lignes.Lignes[0], "designation"));
        Assert.Equal("ok", await depot.MatCommandeLigneAsync(jeton, c, article, 1, "montant", 0m, await Code(), ct));
        Assert.Equal(50000.00m, (await depot.MatCommandeAsync(jeton, c, ct)) is var f2 ? f2.Valeur(f2.Lignes[0], "total_vente") : null);

        // Étapes en ordre strict, réglement, installation
        Assert.Equal("etape", await depot.MatCommandeAvancerAsync(jeton, c, "accepte", aujourdhui, null, "x", ct));
        Assert.Equal("date", await depot.MatCommandeAvancerAsync(jeton, c, "envoye", null, null, "x", ct));
        Assert.Equal("ok", await depot.MatCommandeAvancerAsync(jeton, c, "envoye", aujourdhui, null, await Code(), ct));
        Assert.Equal("ok", await depot.MatCommandeAvancerAsync(jeton, c, "accepte", aujourdhui, null, await Code(), ct));
        Assert.Equal("fige", await depot.MatCommandeLigneAsync(jeton, c, article, 3, null, null, "x", ct));
        Assert.Equal("reglement", await depot.MatCommandeAvancerAsync(jeton, c, "paye", aujourdhui, null, "x", ct));
        Assert.Equal("ok", await depot.MatCommandeAvancerAsync(jeton, c, "paye", aujourdhui, "virement", await Code(), ct));
        Assert.Equal("ok", await depot.MatCommandeAvancerAsync(jeton, c, "commande", aujourdhui, null, await Code(), ct));
        Assert.Equal("ok", await depot.MatCommandeAvancerAsync(jeton, c, "livre", aujourdhui, null, await Code(), ct));
        Assert.Equal("monteur", await depot.MatCommandeAvancerAsync(jeton, c, "installe", aujourdhui, null, "x", ct));
        Assert.Equal("date", await depot.MatCommandeInstallationAsync(jeton, c, "technicien", DateOnly.MaxValue, "x", ct));
        Assert.Equal("ok", await depot.MatCommandeInstallationAsync(jeton, c, "technicien", aujourdhui.AddDays(2), await Code(), ct));
        Assert.Equal("ok", await depot.MatCommandeAvancerAsync(jeton, c, "installe", aujourdhui, null, await Code(), ct));
        fiche = await depot.MatCommandeAsync(jeton, c, ct);
        Assert.Equal("installe", fiche.Valeur(fiche.Lignes[0], "etape"));
        Assert.Equal("virement", fiche.Valeur(fiche.Lignes[0], "reglement_mode"));
        Assert.Equal("technicien", fiche.Valeur(fiche.Lignes[0], "monteur"));

        // Pièces selon le mode (revente)
        Assert.Equal("type", await depot.MatCommandePieceAsync(jeton, c, null, "reversement", "R-1", aujourdhui, 10m, "du", "x", ct));
        Assert.Equal("montant", await depot.MatCommandePieceAsync(jeton, c, null, "facture_pharmacien", "F-1", aujourdhui, null, null, "x", ct));
        Assert.Equal("ok", await depot.MatCommandePieceAsync(jeton, c, null, "facture_pharmacien", "F-1", aujourdhui, 50000m, null, await Code(), ct));
        var pieces = await depot.MatCommandePiecesAsync(jeton, c, ct);
        Assert.Single(pieces.Lignes);
        Assert.Equal(50000.00m, pieces.Valeur(pieces.Lignes[0], "montant"));

        // Liste filtrée et annulation d'un second devis
        var (s2, c2) = await depot.MatCommandeCreerAsync(jeton, officine, "mise_en_relation", aujourdhui.AddDays(10), await Code(), ct);
        Assert.Equal("ok", s2);
        Assert.Equal("motif", await depot.MatCommandeAnnulerAsync(jeton, c2!.Value, "x", "x", ct));
        Assert.Equal("ok", await depot.MatCommandeAnnulerAsync(jeton, c2.Value, "Le pharmacien renonce", await Code(), ct));
        var liste = await depot.MatCommandesAsync(jeton, "essai commandes", "annule", null, 1, 20, ct);
        Assert.Single(liste.Lignes);
        Assert.Equal(1L, liste.Total);
        Assert.Equal(2L, (await depot.MatCommandesAsync(jeton, null, null, null, 1, 20, ct)).Total);
        Assert.Equal("etape", await depot.MatCommandeAnnulerAsync(jeton, c, "Trop tard pour annuler", "x", ct));

        // Un titulaire n'a aucune de ces fonctions (refus de la base : 42501)
        var (depotT, jetonT, _) = await PreparerAsync(b, "titulaire.commandes", "titulaire");
        var refus = await Assert.ThrowsAsync<PostgresException>(() => depotT.MatCommandesAsync(jetonT, null, null, null, 1, 20, ct));
        Assert.Equal("42501", refus.SqlState);
        refus = await Assert.ThrowsAsync<PostgresException>(() => depotT.MatCommandeLignesAsync(jetonT, c, ct));
        Assert.Equal("42501", refus.SqlState);
    }
}
