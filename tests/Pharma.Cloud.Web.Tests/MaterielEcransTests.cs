using System.Text.RegularExpressions;
using Npgsql;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Script central 102, service matériel lot 1 : écrans de l'ÉDITEUR « Fournisseurs de matériel », « Catalogue du matériel » et « Formules de matériel » :
/// accès réservé à l'éditeur, code de confirmation exigé (sauf la note de suivi), saisie gardée, un message pour chaque statut de la base, listes
/// fermées identiques à celles de la base, navigation, et parcours complet par le dépôt sur une base jetable.
/// </summary>
public class MaterielEcransTests
{
    private const string MotDePasse = "Essai-Materiel-2026!";

    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static readonly string[] Ecrans = ["/materiel/catalogue", "/materiel/formules", "/materiel/fournisseurs"];

    private static readonly string[] Actions =
        ["/actions/materiel/catalogue/enregistrer", "/actions/materiel/formules/enregistrer", "/actions/materiel/formules/ligne",
         "/actions/materiel/fournisseurs/enregistrer", "/actions/materiel/fournisseurs/noter"];

    private static string Racine(params string[] chemin) => Path.Combine([Depot.Racine(), .. chemin]);
    private static string Source(params string[] chemin) => File.ReadAllText(Racine(["src", "Pharma.Cloud.Web", .. chemin]));
    private static string Script => File.ReadAllText(Racine("database", "migration", "cloud", "102_materiel_fournisseurs_catalogue.sql"));
    // Pages du lot 1 seulement : commandes (lot 2), parc (lot 3) et interventions (lot 4) ont leur propre test
    private static IEnumerable<string> Pages() => Directory.GetFiles(Racine("src", "Pharma.Cloud.Web", "Composants", "Pages"), "Materiel*.razor")
        .Where(f => !Path.GetFileName(f).StartsWith("MaterielCommandes", StringComparison.Ordinal) && !Path.GetFileName(f).StartsWith("MaterielParc", StringComparison.Ordinal)
                    && !Path.GetFileName(f).StartsWith("MaterielInterventions", StringComparison.Ordinal)
                    && !Path.GetFileName(f).StartsWith("MaterielDemandes", StringComparison.Ordinal));   // lot 5 : MaterielDemandesEcransTests

    // ------------------------------------------------------------------ accès : éditeur seulement

    [Fact]
    public void Ecrans_et_actions_de_l_editeur_seulement()
    {
        foreach (var c in Ecrans.Concat(Actions))
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
    }

    [Fact]
    public void Chaque_page_est_dans_la_liste_fermee_et_chaque_action_est_mappee()
    {
        var routes = Pages().SelectMany(f => Regex.Matches(File.ReadAllText(f), @"@page ""([^""]+)""").Select(m => m.Groups[1].Value)).Order().ToList();
        Assert.Equal(Ecrans.Order(), routes);
        var posts = Regex.Matches(Source("Points", "ActionsMateriel.cs"), @"MapPost\(""(/[^""]+)""").Select(m => "/actions" + m.Groups[1].Value).Order();
        Assert.Equal(Actions.Order(), posts);
        Assert.Contains("ActionsMateriel.Mapper(g);", Source("Points", "ActionsEcrans.cs"));
    }

    [Fact]
    public void Chaque_action_verifie_la_session_de_l_editeur_et_limite_le_debit_le_code_n_est_omis_que_pour_la_note()
    {
        var source = Source("Points", "ActionsMateriel.cs");
        Assert.Equal(Actions.Length, Regex.Matches(source, @"ctx\.Session\(\) is not \{ Editeur: true \}\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"\.RequireRateLimiting\(""code""\)").Count);
        Assert.Equal(Actions.Length - 1, Regex.Matches(source, @"codes\.EmpreinteAction\(ActionsCode\.Editeur, code\)").Count);
    }

    [Fact]
    public void Chaque_formulaire_a_son_jeton_un_identifiant_gardable_et_des_champs_gardables()
    {
        var codes = 0;
        var formulaires = 0;
        foreach (var f in Pages())
        {
            var page = File.ReadAllText(f);
            var posts = Regex.Matches(page, "<form method=\"post\"").Count;
            formulaires += posts;
            codes += Regex.Matches(page, "<ChampCode Action=\"editeur\"").Count;
            Assert.Equal(posts, Regex.Matches(page, "<AntiforgeryToken />").Count);
            foreach (Match m in Regex.Matches(page, @"private const string F\w* = ""([^""]+)"";")) Assert.True(SaisiesGardees.FormulaireValide(m.Groups[1].Value));
            foreach (Match m in Regex.Matches(page, @"<(?:input|select|textarea)\b[^>]*\bname=""([^""@]+)"""))
                if (m.Groups[1].Value is not ("code" or "retour" or "formulaire" or "action"))
                    Assert.True(SaisiesGardees.Gardable(m.Groups[1].Value), m.Groups[1].Value);
            Assert.DoesNotContain("style=\"", page);
            Assert.DoesNotContain("@onclick", page);
        }
        // Un seul formulaire sans code : la note de suivi (ajout seul)
        Assert.Equal(formulaires - 1, codes);
    }

    // ------------------------------------------------------------------ messages : un texte pour chaque statut de la base

    [Theory]
    [InlineData("cloud_ecran_materiel_fournisseur_enregistrer", "matfourn_")]
    [InlineData("cloud_ecran_materiel_fournisseur_noter", "matnote_")]
    [InlineData("cloud_ecran_materiel_article_enregistrer", "matarticle_")]
    [InlineData("cloud_ecran_materiel_formule_enregistrer", "matformule_")]
    [InlineData("cloud_ecran_materiel_formule_ligne", "matligne_")]
    public void Chaque_statut_de_la_base_a_son_message(string fonction, string prefixe)
    {
        var debut = Script.IndexOf("CREATE OR REPLACE FUNCTION " + fonction + "(", StringComparison.Ordinal);
        Assert.True(debut >= 0);
        var corps = Script[debut..Script.IndexOf("END $$;", debut, StringComparison.Ordinal)];
        var statuts = Regex.Matches(corps, @"THEN '([a-z]+)'").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(statuts);
        foreach (var s in statuts) Assert.True(Messages.Erreurs.ContainsKey(prefixe + s), prefixe + s);
        Assert.True(Messages.Erreurs.ContainsKey(prefixe + "refuse"));
        Assert.Equal(prefixe + statuts[0], ActionsMateriel.Cle(prefixe, statuts[0]));
        Assert.Equal("faux", ActionsMateriel.Cle(prefixe, "faux"));
        Assert.Equal(prefixe + "refuse", ActionsMateriel.Cle(prefixe, "inattendu"));
    }

    [Fact]
    public void Chaque_message_de_reussite_envoye_existe()
    {
        var source = Source("Points", "ActionsMateriel.cs");
        // Clés complètes seulement : le préfixe passé à Cle("matfourn_", …) n'a aucune lettre après le tiret bas
        var cles = Regex.Matches(source, @"\b(mat(?:fourn|note|article|formule|ligne)_[a-z]+)\b").Select(m => m.Groups[1].Value).Distinct()
            .Where(c => !Messages.Erreurs.ContainsKey(c)).ToList();   // refus envoyés par l'action elle-même (matarticle_reference)
        Assert.Equal(9, cles.Count);
        foreach (var c in cles) Assert.NotNull(Messages.Reussite(c));
    }

    // ------------------------------------------------------------------ listes fermées : les mêmes que celles de la base

    [Fact]
    public void Les_listes_fermees_sont_celles_des_contraintes_de_la_base()
    {
        static string[] Liste(string script, string contrainte)
        {
            var m = Regex.Match(script, contrainte + @" CHECK \(\w+ IN \(([^)]*)\)", RegexOptions.Singleline);
            Assert.True(m.Success, contrainte);
            return Regex.Matches(m.Groups[1].Value, "'([a-z_]+)'").Select(x => x.Groups[1].Value).ToArray();
        }
        Assert.Equal(Liste(Script, "ck_materiel_fournisseur_statut"), MaterielLibelles.Statuts.Select(x => x.Cle));
        Assert.Equal(Liste(Script, "ck_materiel_fournisseur_mode"), MaterielLibelles.Modes.Select(x => x.Cle));
        Assert.Equal(Liste(Script, "ck_materiel_article_type"), MaterielLibelles.Types.Select(x => x.Cle));
        Assert.Equal(9, MaterielLibelles.Types.Count);
        Assert.Equal(Liste(Script, "ck_materiel_formule_type"), MaterielLibelles.TypesFormule.Select(x => x.Cle));
        Assert.Equal(Liste(Script, "ck_materiel_article_marge_type").Order(), MaterielLibelles.TypesMarge.Select(x => x.Cle).Order());
    }

    [Theory]
    [InlineData("30 000,50", "30000.50")]
    [InlineData("30000.5", "30000.5")]
    [InlineData("0", "0")]
    [InlineData("12,5", "12.5")]
    public void Montant_saisi_lu_avec_virgule_point_ou_espaces(string saisie, string attendu) =>
        Assert.Equal(decimal.Parse(attendu, System.Globalization.CultureInfo.InvariantCulture), MaterielLibelles.MontantSaisi(saisie));

    [Theory]
    [InlineData("")]
    [InlineData("abc")]
    [InlineData("-5")]
    [InlineData("1e3")]
    [InlineData("12,5,3")]
    public void Montant_illisible_ou_negatif_rendu_nul(string saisie) => Assert.Null(MaterielLibelles.MontantSaisi(saisie));

    [Fact]
    public void Affichages_montant_marge_et_adresse_de_retour()
    {
        Assert.Equal("—", MaterielLibelles.Montant(null));
        Assert.EndsWith(" DA", MaterielLibelles.Montant(33000m));
        Assert.Equal("10 %", MaterielLibelles.Marge("pourcentage", 10.00m));
        Assert.Equal("12,5 %", MaterielLibelles.Marge("pourcentage", 12.50m));
        Assert.EndsWith(" DA", MaterielLibelles.Marge("montant", 250m));
        Assert.Equal("Poste de caisse", MaterielLibelles.Libelle(MaterielLibelles.TypesFormule, "poste_caisse"));
        Assert.Null(MaterielLibelles.Parmi(MaterielLibelles.Statuts, "autre"));
        Assert.Null(MaterielLibelles.EntierSaisi("-1"));
        Assert.Equal(12, MaterielLibelles.EntierSaisi(" 12 "));
        Assert.Equal("/materiel/catalogue?page=2&type=onduleur", ActionsMateriel.SansChoix("/materiel/catalogue?page=2&type=onduleur&article=7"));
        Assert.Equal("/materiel/catalogue?page=1", ActionsMateriel.SansChoix("/materiel/catalogue?action=creer"));
        Assert.Equal("/materiel/catalogue?page=3", ActionsMateriel.SansChoix("/materiel/catalogue?page=3&action=creer&type_article=onduleur"));
    }

    // ------------------------------------------------------------------ référentiel des marques et modèles (script 104)

    [Fact]
    public void Le_formulaire_de_l_article_choisit_le_modele_dans_le_referentiel_du_type()
    {
        var page = Source("Composants", "Pages", "MaterielCatalogue.razor");
        Assert.Contains("name=\"type_article\" data-envoyer-au-changement>", page);
        // Mise à jour dès que le type change (script des écrans) ; le bouton n'est là que sans script
        Assert.Contains("select[data-envoyer-au-changement]", File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "wwwroot", "js", "ecrans.js")));
        Assert.Matches(@"<noscript>\s*<div class=""actions"">\s*<button type=""submit"" class=""btn btn-contour"">Afficher ses modèles</button>", page);
        Assert.Contains("<select id=\"modele-ref\" name=\"modele_ref\" required>", page);
        Assert.Contains("value=\"autre\"", page);
        Assert.Contains("<optgroup label=", page);
        Assert.Contains("list=\"marques-connues\"", page);
        // Le type part caché : la liste des modèles affichée est toujours celle du type enregistré
        Assert.Contains("<input type=\"hidden\" name=\"type_materiel\" value=\"@TypeArticle\" />", page);
        Assert.NotNull(Messages.Erreurs["matarticle_reference"]);
        var action = Source("Points", "ActionsMateriel.cs");
        Assert.Contains("MatRefModelesAsync", action);
        Assert.Contains("erreur=matarticle_reference", action);
    }

    // ------------------------------------------------------------------ navigation

    [Fact]
    public void Les_trois_ecrans_sont_ranges_sous_officines_avec_leur_fil_d_ariane()
    {
        foreach (var e in Ecrans)
        {
            var d = Navigation.DomaineEditeur(e);
            Assert.Equal("officines", d?.Cle);
            Assert.True(Navigation.MenuLateral(d, e));
            var fil = Navigation.FilEditeur(e);
            Assert.Equal(["Officines", "Matériel"], fil.Take(2).Select(m => m.Libelle));   // découpage en onglets du 2026-12-16
            Assert.Equal(3, fil.Count);
            Assert.Contains("matériel", fil[2].Libelle, StringComparison.OrdinalIgnoreCase);
        }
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
    public async Task Base_fournisseur_note_article_formule_par_le_depot_avec_codes_et_refus()
    {
        using var b = BaseCentraleJetable.Creer();
        Assert.NotNull(b);
        var (depot, jeton, codes) = await PreparerAsync(b, "editeur.materiel", "editeur");
        var ct = CancellationToken.None;
        var n = 200000;
        async Task<string> Code()
        {
            await b.ExecuterAsync("DELETE FROM code_second_facteur");   // limite de 5 codes par quart d'heure : base jetable
            var chiffres = (++n).ToString();
            Assert.Equal("envoye", (await depot.CreerCodeAsync(jeton, "action", codes.Empreinte(ActionsCode.ObjetEmpreinte(ActionsCode.Editeur), chiffres)!, "fichier", ActionsCode.Editeur, ct)).Statut);
            return codes.EmpreinteAction(ActionsCode.Editeur, chiffres)!;
        }

        // Listes vides au départ
        Assert.Empty((await depot.MaterielFournisseursAsync(jeton, null, null, null, 1, 20, ct)).Lignes);
        Assert.Empty((await depot.MaterielArticlesAsync(jeton, null, null, null, null, 1, 20, ct)).Lignes);
        Assert.Empty((await depot.MaterielFormulesAsync(jeton, null, 1, 20, ct)).Lignes);

        // Fournisseur : refus de forme sans code consommé, code faux, création, fiche, modification
        Assert.Equal("raison", (await depot.MaterielFournisseurEnregistrerAsync(jeton, null, "x", null, null, null, null, null, false, "revente", "discussion", [], "x", ct)).Statut);
        Assert.Equal("contact", (await depot.MaterielFournisseurEnregistrerAsync(jeton, null, "Info Sétif", new string('n', 300), null, null, null, null, false, "revente", "discussion", [], "x", ct)).Statut);
        Assert.Equal("wilaya", (await depot.MaterielFournisseurEnregistrerAsync(jeton, null, "Info Sétif", null, null, null, null, null, false, "revente", "discussion", ["16", "abcdef"], "x", ct)).Statut);
        Assert.Equal("delai", (await depot.MaterielFournisseurEnregistrerAsync(jeton, null, "Info Sétif", null, null, null, null, -1, false, "revente", "discussion", [], "x", ct)).Statut);
        await Code();
        Assert.Equal("faux", (await depot.MaterielFournisseurEnregistrerAsync(jeton, null, "Info Sétif", null, null, null, null, null, false, "revente", "discussion", [],
            codes.EmpreinteAction(ActionsCode.Editeur, "999999"), ct)).Statut);
        var (statut, f1) = await depot.MaterielFournisseurEnregistrerAsync(jeton, null, "Info Sétif", "Karim Essai", "Commercial", "0550 12 34 56", "contact@exemple.invalid", 3, true,
            "revente", "actif", ["19", "16"], await Code(), ct);
        Assert.Equal("ok", statut);
        Assert.NotNull(f1);
        var fiche = await depot.MaterielFournisseurAsync(jeton, f1.Value, ct);
        Assert.Single(fiche.Lignes);
        Assert.Equal("16,19", fiche.Valeur(fiche.Lignes[0], "wilayas"));
        Assert.Equal("0550123456", fiche.Valeur(fiche.Lignes[0], "contact_telephone"));
        Assert.Equal(3, fiche.Valeur(fiche.Lignes[0], "delai_livraison_jours"));
        Assert.Empty((await depot.MaterielFournisseurAsync(jeton, 999_999, ct)).Lignes);
        Assert.Equal("ok", (await depot.MaterielFournisseurEnregistrerAsync(jeton, f1, "Info Sétif", null, null, null, null, null, false, "mise_en_relation", "actif", ["19"], await Code(), ct)).Statut);
        var liste = await depot.MaterielFournisseursAsync(jeton, "sétif", "actif", "19", 1, 20, ct);
        Assert.Single(liste.Lignes);
        Assert.Equal(1L, liste.Total);
        Assert.Equal("mise_en_relation", liste.Valeur(liste.Lignes[0], "mode_vente"));
        Assert.Empty((await depot.MaterielFournisseursAsync(jeton, null, null, "16", 1, 20, ct)).Lignes);

        // Notes : sans code, la plus récente d'abord
        Assert.Equal("texte", await depot.MaterielFournisseurNoterAsync(jeton, f1.Value, "a", ct));
        Assert.Equal("inconnu", await depot.MaterielFournisseurNoterAsync(jeton, 999_999, "Premier appel", ct));
        Assert.Equal("ok", await depot.MaterielFournisseurNoterAsync(jeton, f1.Value, "Premier appel", ct));
        Assert.Equal("ok", await depot.MaterielFournisseurNoterAsync(jeton, f1.Value, "Liste de prix reçue", ct));
        var notes = await depot.MaterielFournisseurNotesAsync(jeton, f1.Value, ct);
        Assert.Equal(2, notes.Lignes.Count);
        Assert.Equal("Liste de prix reçue", notes.Valeur(notes.Lignes[0], "texte"));
        Assert.Equal("Compte essai", notes.Valeur(notes.Lignes[0], "par"));

        // Catalogue : valeurs illisibles (null) refusées par champ, création, prix de vente calculé, modification
        Assert.Equal("prix", (await depot.MaterielArticleEnregistrerAsync(jeton, null, "imprimante_ticket", "Epson", "TM-T20", f1, null, "pourcentage", 10m, 12, null, true, "x", ct)).Statut);
        Assert.Equal("marge", (await depot.MaterielArticleEnregistrerAsync(jeton, null, "imprimante_ticket", "Epson", "TM-T20", f1, 30000m, "pourcentage", null, 12, null, true, "x", ct)).Statut);
        Assert.Equal("garantie", (await depot.MaterielArticleEnregistrerAsync(jeton, null, "imprimante_ticket", "Epson", "TM-T20", f1, 30000m, "pourcentage", 10m, null, null, true, "x", ct)).Statut);
        Assert.Equal("essai", (await depot.MaterielArticleEnregistrerAsync(jeton, null, "imprimante_ticket", "Epson", "TM-T20", f1, 30000m, "pourcentage", 10m, 12, DateOnly.MaxValue, true, "x", ct)).Statut);
        Assert.Equal("fournisseur", (await depot.MaterielArticleEnregistrerAsync(jeton, null, "imprimante_ticket", "Epson", "TM-T20", null, 30000m, "pourcentage", 10m, 12, null, true, "x", ct)).Statut);
        var (sa, a1) = await depot.MaterielArticleEnregistrerAsync(jeton, null, "imprimante_ticket", "Epson", "TM-T20", f1, 30000m, "pourcentage", 10m, 12,
            DateOnly.FromDateTime(DateTime.UtcNow.AddDays(-2)), true, await Code(), ct);
        Assert.Equal("ok", sa);
        var articles = await depot.MaterielArticlesAsync(jeton, "tm-t", "imprimante_ticket", f1, "essaye", 1, 20, ct);
        Assert.Single(articles.Lignes);
        Assert.Equal(33000.00m, articles.Valeur(articles.Lignes[0], "prix_vente"));
        Assert.Equal("Info Sétif", articles.Valeur(articles.Lignes[0], "fournisseur"));
        Assert.NotNull(MaterielLibelles.JourChamp(articles.Valeur(articles.Lignes[0], "essaye_le")));
        Assert.Equal("ok", (await depot.MaterielArticleEnregistrerAsync(jeton, a1, "imprimante_ticket", "Epson", "TM-T20", f1, 30000m, "montant", 0m, 12, null, true, await Code(), ct)).Statut);
        articles = await depot.MaterielArticlesAsync(jeton, null, null, null, "non_essaye", 1, 20, ct);
        Assert.Equal(30000.00m, articles.Valeur(articles.Lignes[0], "prix_vente"));
        // Référentiel (script 104) : l'article saisi en texte est relié ; marque et modèle ajoutés au référentiel du type
        var modeles = await depot.MatRefModelesAsync(jeton, "imprimante_ticket", ct);
        Assert.Contains(modeles.Lignes, l => modeles.Valeur(l, "marque") as string == "Epson" && modeles.Valeur(l, "modele") as string == "TM-T20");
        Assert.DoesNotContain("nom", modeles.Colonnes);
        Assert.DoesNotContain(modeles.Lignes, l => modeles.Valeur(l, "id") is long id && id <= 0);
        Assert.Empty((await depot.MatRefModelesAsync(jeton, "inconnu", ct)).Lignes);
        var marques = await depot.MatRefMarquesAsync(jeton, ct);
        Assert.Single(marques.Lignes, l => marques.Valeur(l, "marque") as string == "Epson");
        Assert.DoesNotContain("nom", marques.Colonnes);
        var choix = await depot.MaterielArticlesChoixAsync(jeton, ct);
        Assert.Single(choix.Lignes);
        Assert.DoesNotContain("prix_achat", choix.Colonnes);
        Assert.DoesNotContain("marge_valeur", choix.Colonnes);
        Assert.Single((await depot.MaterielFournisseursChoixAsync(jeton, ct)).Lignes);

        // Formule : création, ligne, totaux, retrait
        Assert.Equal("libelle", (await depot.MaterielFormuleEnregistrerAsync(jeton, null, "poste_caisse", "C", true, "x", ct)).Statut);
        var (sf, m1) = await depot.MaterielFormuleEnregistrerAsync(jeton, null, "poste_caisse", "Caisse standard", true, await Code(), ct);
        Assert.Equal("ok", sf);
        Assert.Equal("quantite", await depot.MaterielFormuleLigneAsync(jeton, m1!.Value, a1!.Value, null, "x", ct));
        Assert.Equal("absent", await depot.MaterielFormuleLigneAsync(jeton, m1.Value, a1.Value, 0, "x", ct));
        Assert.Equal("ok", await depot.MaterielFormuleLigneAsync(jeton, m1.Value, a1.Value, 2, await Code(), ct));
        var formules = await depot.MaterielFormulesAsync(jeton, "poste_caisse", 1, 20, ct);
        Assert.Equal(2L, formules.Valeur(formules.Lignes[0], "nb_articles"));
        Assert.Equal(60000.00m, formules.Valeur(formules.Lignes[0], "prix_vente_total"));
        var lignes = await depot.MaterielFormuleLignesAsync(jeton, m1.Value, ct);
        Assert.Single(lignes.Lignes);
        Assert.Equal(2, lignes.Valeur(lignes.Lignes[0], "quantite"));
        Assert.Equal("ok", await depot.MaterielFormuleLigneAsync(jeton, m1.Value, a1.Value, 0, await Code(), ct));
        Assert.Empty((await depot.MaterielFormuleLignesAsync(jeton, m1.Value, ct)).Lignes);
        Assert.Equal("ok", (await depot.MaterielFormuleEnregistrerAsync(jeton, m1, "serveur", "Serveur standard", false, await Code(), ct)).Statut);
        formules = await depot.MaterielFormulesAsync(jeton, null, 1, 20, ct);
        Assert.Equal("serveur", formules.Valeur(formules.Lignes[0], "type_formule"));
        Assert.Equal(false, formules.Valeur(formules.Lignes[0], "active"));

        // Un titulaire n'a aucune de ces fonctions (refus de la base : 42501)
        var (depotT, jetonT, _) = await PreparerAsync(b, "titulaire.materiel", "titulaire");
        var refus = await Assert.ThrowsAsync<PostgresException>(() => depotT.MaterielArticlesAsync(jetonT, null, null, null, null, 1, 20, ct));
        Assert.Equal("42501", refus.SqlState);
        refus = await Assert.ThrowsAsync<PostgresException>(() => depotT.MaterielFournisseurNoterAsync(jetonT, f1.Value, "Note d'un titulaire", ct));
        Assert.Equal("42501", refus.SqlState);
        refus = await Assert.ThrowsAsync<PostgresException>(() => depotT.MatRefModelesAsync(jetonT, "onduleur", ct));
        Assert.Equal("42501", refus.SqlState);
    }
}
