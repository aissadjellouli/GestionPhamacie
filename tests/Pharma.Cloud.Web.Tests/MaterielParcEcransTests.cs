using System.Text.RegularExpressions;
using Npgsql;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Script central 105, service matériel lot 3 : écran de l'ÉDITEUR « Parc installé » : accès réservé à l'éditeur, code de confirmation exigé pour
/// toute écriture, saisie gardée, un message pour chaque statut de la base, listes fermées identiques à celles de la base, lien depuis une commande
/// livrée, navigation, et parcours complet par le dépôt sur une base jetable (commande livrée posée au parc, garanties, mise en service, états).
/// </summary>
public class MaterielParcEcransTests
{
    private const string MotDePasse = "Essai-Parc-2026!";
    private const string Ecran = "/materiel/parc";

    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static readonly string[] Actions = ["/actions/materiel/parc/enregistrer", "/actions/materiel/parc/etat", "/actions/materiel/parc/service"];

    private static string Racine(params string[] chemin) => Path.Combine([Depot.Racine(), .. chemin]);
    private static string Source(params string[] chemin) => File.ReadAllText(Racine(["src", "Pharma.Cloud.Web", .. chemin]));
    private static string Script => File.ReadAllText(Racine("database", "migration", "cloud", "105_materiel_parc_garanties.sql"));
    private static string PageSource => Source("Composants", "Pages", "MaterielParc.razor");

    // ------------------------------------------------------------------ accès : éditeur seulement

    // ---- Date de fin de garantie (2026-12-08) : liste, fiche et saisie ----

    [Theory]
    [InlineData("2026-12-08", "12", "Fin de garantie : 08/12/2027")]
    [InlineData("2026-01-31", "1", "Fin de garantie : 28/02/2026")]   // même calcul que cloud_materiel_fin_garantie : fin du mois
    [InlineData("2028-02-29", "12", "Fin de garantie : 28/02/2029")]
    [InlineData("2026-12-08", "0", "Fin de garantie : aucune")]
    [InlineData("2026-12-08", "121", "Fin de garantie : aucune")]
    [InlineData("08/12/2026", "12", "Fin de garantie : aucune")]
    [InlineData("2026-12-08", "-1", "Fin de garantie : aucune")]
    public void Fin_de_garantie_pendant_la_saisie(string pose, string mois, string attendu) =>
        Assert.Equal(attendu, Pharma.Cloud.Web.Composants.Pages.MaterielParc.FinSaisie(pose, mois));

    [Fact]
    public void Date_de_fin_de_garantie_dans_la_liste_la_fiche_et_la_saisie()
    {
        var page = Source("Composants", "Pages", "MaterielParc.razor");
        Assert.Contains("<th scope=\"col\">Fin de garantie</th>", page);
        Assert.Contains("Pharmacien @FinCourte(Table.Valeur(l, \"fin_pharmacien\"))", page);
        Assert.Contains("Fournisseur @FinCourte(Table.Valeur(l, \"fin_fournisseur\"))", page);
        Assert.Contains("<dt>Fin de la garantie due au pharmacien</dt>", page);
        Assert.Contains("<dt>Fin de la garantie du fournisseur</dt>", page);
        Assert.Contains("data-fin-garantie data-pose=\"pose-le\" data-mois=\"garantie-pharmacien\"", page);
        Assert.Contains("data-fin-garantie data-pose=\"pose-le\" data-mois=\"garantie-fournisseur\"", page);
        Assert.Contains("[data-fin-garantie]", Source("wwwroot", "js", "ecrans.js"));
        Assert.Contains("make_interval(months => p_mois)", Script);   // le calcul de la saisie suit celui de la base
    }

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
        var posts = Regex.Matches(Source("Points", "ActionsMaterielParc.cs"), @"MapPost\(""(/[^""]+)""").Select(m => "/actions" + m.Groups[1].Value).Order();
        Assert.Equal(Actions.Order(), posts);
        Assert.Contains("ActionsMaterielParc.Mapper(g);", Source("Points", "ActionsEcrans.cs"));
        var cibles = Regex.Matches(PageSource, @"<form method=""post"" action=""([^""]+)""").Select(m => "/" + m.Groups[1].Value).Distinct().Order();
        Assert.Equal(Actions.Order(), cibles);
    }

    [Fact]
    public void Chaque_action_verifie_la_session_de_l_editeur_limite_le_debit_et_exige_le_code()
    {
        var source = Source("Points", "ActionsMaterielParc.cs");
        Assert.Equal(Actions.Length, Regex.Matches(source, @"ctx\.Session\(\) is not \{ Editeur: true \}\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"\.RequireRateLimiting\(""code""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"codes\.EmpreinteAction\(ActionsCode\.Editeur, code\)").Count);
    }

    [Fact]
    public void Chaque_formulaire_a_son_jeton_son_code_un_identifiant_gardable_et_des_champs_gardables()
    {
        var page = PageSource;
        var posts = Regex.Matches(page, "<form method=\"post\"").Count;
        Assert.Equal(3, posts);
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
    [InlineData("cloud_ecran_matparc_enregistrer", "matparc_")]
    [InlineData("cloud_ecran_matparc_service", "matparcservice_")]
    [InlineData("cloud_ecran_matparc_etat", "matparcetat_")]
    public void Chaque_statut_de_la_base_a_son_message(string fonction, string prefixe)
    {
        var debut = Script.IndexOf("CREATE OR REPLACE FUNCTION " + fonction + "(", StringComparison.Ordinal);
        Assert.True(debut >= 0);
        var corps = Script[debut..Script.IndexOf("END $$;", debut, StringComparison.Ordinal)];
        var statuts = Regex.Matches(corps, @"THEN '([a-z]+)'").Select(m => m.Groups[1].Value).Distinct().ToList();
        Assert.NotEmpty(statuts);
        foreach (var s in statuts)
        {
            Assert.True(Messages.Erreurs.ContainsKey(prefixe + s), prefixe + s);
            Assert.False(Messages.EstStatutCode(s), s);
        }
        Assert.True(Messages.Erreurs.ContainsKey(prefixe + "refuse"));
        Assert.Equal(prefixe + "refuse", ActionsMateriel.Cle(prefixe, "inattendu"));
    }

    [Fact]
    public void Chaque_message_de_reussite_envoye_existe()
    {
        var cles = Regex.Matches(Source("Points", "ActionsMaterielParc.cs"), @"\b(matparc[a-z]*_[a-z]+)\b").Select(m => m.Groups[1].Value)
            .Where(c => !c.EndsWith("_", StringComparison.Ordinal)).Distinct().ToList();
        Assert.Equal(4, cles.Count);
        foreach (var c in cles) Assert.NotNull(Messages.Reussite(c));
    }

    // ------------------------------------------------------------------ listes fermées

    private static string[] Liste(string contrainte)
    {
        var m = Regex.Match(Script, contrainte + @"\s+CHECK \(\w+ IN \(([^)]*)\)", RegexOptions.Singleline);
        Assert.True(m.Success, contrainte);
        return Regex.Matches(m.Groups[1].Value, "'([a-z_]+)'").Select(x => x.Groups[1].Value).ToArray();
    }

    [Fact]
    public void Les_listes_fermees_sont_celles_des_contraintes_de_la_base()
    {
        Assert.Equal(Liste("ck_materiel_parc_etat"), MaterielLibelles.EtatsParc.Select(x => x.Cle));
        Assert.Equal(Liste("ck_materiel_parc_garant"), MaterielLibelles.Garants.Select(x => x.Cle));
        var essais = Regex.Match(Script, @"ck_materiel_parc_essais\s+CHECK \(service_essais <@ ARRAY\[([^\]]*)\]", RegexOptions.Singleline);
        Assert.True(essais.Success);
        Assert.Equal(Regex.Matches(essais.Groups[1].Value, "'([a-z_]+)'").Select(x => x.Groups[1].Value), MaterielLibelles.Essais.Select(x => x.Cle));
        // La fonction de mise en service contrôle la même liste
        Assert.Contains("ARRAY[" + string.Join(", ", MaterielLibelles.Essais.Select(x => $"'{x.Cle}'")) + "]", Script[Script.IndexOf("FUNCTION cloud_ecran_matparc_service(", StringComparison.Ordinal)..]);
        Assert.Equal(["30j", "echue"], MaterielLibelles.FiltresGarantie.Select(x => x.Cle));
    }

    [Fact]
    public void Adresse_sans_choix_garde_les_filtres()
    {
        Assert.Equal("/materiel/parc?page=2&etat=en_panne", ActionsMaterielParc.SansChoix("/materiel/parc?parc=4&page=2&etat=en_panne&action=etat"));
        Assert.Equal("/materiel/parc?page=1", ActionsMaterielParc.SansChoix("/materiel/parc?action=creer&commande=3&article=7&officine_texte=essai&type_pose=onduleur"));
    }

    [Fact]
    public void Une_commande_livree_mene_au_parc()
    {
        Assert.Contains("materiel/parc?action=creer&commande={Commande}", Source("Composants", "Pages", "MaterielCommandes.razor"));
    }

    // ------------------------------------------------------------------ navigation

    [Fact]
    public void L_ecran_est_range_sous_officines_avec_son_fil_d_ariane()
    {
        var d = Navigation.DomaineEditeur(Ecran);
        Assert.Equal("officines", d?.Cle);
        Assert.True(Navigation.MenuLateral(d, Ecran));
        var fil = Navigation.FilEditeur(Ecran);
        Assert.Equal(["Officines", "Matériel", "Parc installé"], fil.Select(m => m.Libelle));   // onglet de « Matériel » (2026-12-16)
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
    public async Task Base_commande_livree_posee_garanties_mise_en_service_et_etats_par_le_depot()
    {
        using var b = BaseCentraleJetable.Creer();
        Assert.NotNull(b);
        var (depot, jeton, codes) = await PreparerAsync(b, "editeur.parc", "editeur");
        var ct = CancellationToken.None;
        var n = 400000;
        async Task<string> Code()
        {
            await b.ExecuterAsync("DELETE FROM code_second_facteur");   // limite de 5 codes par quart d'heure : base jetable
            var chiffres = (++n).ToString();
            Assert.Equal("envoye", (await depot.CreerCodeAsync(jeton, "action", codes.Empreinte(ActionsCode.ObjetEmpreinte(ActionsCode.Editeur), chiffres)!, "fichier", ActionsCode.Editeur, ct)).Statut);
            return codes.EmpreinteAction(ActionsCode.Editeur, chiffres)!;
        }
        var officine = Guid.NewGuid();
        var aujourdhui = DateOnly.FromDateTime(DateTime.Today);
        await b.ExecuterAsync($"INSERT INTO officine (id, libelle) VALUES ('{officine}', 'Pharmacie Essai Parc')");
        // Catalogue et commande livrée saisis par le propriétaire de la base (les lots 1 et 2 ont leurs propres tests)
        await b.ExecuterAsync("INSERT INTO materiel_fournisseur (raison_sociale, mode_vente, statut) VALUES ('Fournisseur Parc', 'revente', 'actif')");
        await b.ExecuterAsync("""
            INSERT INTO materiel_article (type_materiel, marque, modele, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois)
            SELECT 'onduleur', 'MarqueParc', 'OND-1', id, 9000, 'montant', 0, 24 FROM materiel_fournisseur
            """);
        await b.ExecuterAsync($"""
            INSERT INTO materiel_commande (numero, officine_id, mode_vente, valide_jusqu_au, etape, envoye_le, accepte_le, paye_le, reglement_mode, commande_le, livre_le)
            VALUES ('D-2026-9999', '{officine}', 'revente', current_date + 30, 'livre', current_date - 3, current_date - 3, current_date - 2, 'especes',
                    current_date - 2, current_date - 1)
            """);
        await b.ExecuterAsync("""
            INSERT INTO materiel_commande_ligne (commande_id, article_id, fournisseur_id, designation, quantite, prix_achat, marge_type, marge_valeur, garantie_mois)
            SELECT c.id, a.id, a.fournisseur_id, 'MarqueParc OND-1', 1, 9000, 'montant', 0, 24 FROM materiel_commande c, materiel_article a
            """);
        var article = (long)(await b.ScalaireAsync("SELECT id FROM materiel_article"))!;
        var modele = (long)(await b.ScalaireAsync("SELECT modele_id FROM materiel_article"))!;
        var fournisseur = (long)(await b.ScalaireAsync("SELECT id FROM materiel_fournisseur"))!;
        var commande = (long)(await b.ScalaireAsync("SELECT id FROM materiel_commande"))!;

        // Liste vide, aucune alerte ; la ligne livrée est proposée
        Assert.Empty((await depot.MatParcAsync(jeton, null, null, null, null, 1, 20, ct)).Lignes);
        Assert.Equal(0, await depot.MatParcAlerteAsync(jeton, ct));
        var aPoser = await depot.MatParcAPoserAsync(jeton, ct);
        Assert.Single(aPoser.Lignes);
        Assert.Equal(24, aPoser.Valeur(aPoser.Lignes[0], "garantie_mois"));

        // Refus de forme sans code consommé, puis code faux, puis ajout depuis la commande
        Assert.Equal("serie", (await depot.MatParcEnregistrerAsync(jeton, null, officine, "Caisse 1", modele, " ", aujourdhui, "fournisseur", 24, fournisseur, 24, article, commande, "x", ct)).Statut);
        Assert.Equal("garantie", (await depot.MatParcEnregistrerAsync(jeton, null, officine, "Caisse 1", modele, "SN-1", aujourdhui, "fournisseur", -1, fournisseur, 24, article, commande, "x", ct)).Statut);
        Assert.Equal("fournisseur", (await depot.MatParcEnregistrerAsync(jeton, null, officine, "Caisse 1", modele, "SN-1", aujourdhui, "fournisseur", 24, null, 24, article, commande, "x", ct)).Statut);
        await Code();
        Assert.Equal("faux", (await depot.MatParcEnregistrerAsync(jeton, null, officine, "Caisse 1", modele, "SN-1", aujourdhui, "fournisseur", 24, fournisseur, 24, article, commande,
            codes.EmpreinteAction(ActionsCode.Editeur, "999999"), ct)).Statut);
        var pose = aujourdhui.AddMonths(-24).AddDays(10);
        var (statut, parc) = await depot.MatParcEnregistrerAsync(jeton, null, officine, "Caisse 1", modele, "SN-1", pose, "fournisseur", 24, fournisseur, 24, article, commande, await Code(), ct);
        Assert.Equal("ok", statut);
        Assert.NotNull(parc);
        var p = parc.Value;
        Assert.Empty((await depot.MatParcAPoserAsync(jeton, ct)).Lignes);

        // Fiche : garanties comptées depuis la pose, alerte des 30 jours
        var fiche = await depot.MatParcFicheAsync(jeton, p, ct);
        Assert.Single(fiche.Lignes);
        Assert.Equal(pose.AddMonths(24), fiche.Valeur(fiche.Lignes[0], "fin_pharmacien") switch { DateOnly d => d, DateTime t => DateOnly.FromDateTime(t), _ => default });
        Assert.Equal("D-2026-9999", fiche.Valeur(fiche.Lignes[0], "commande"));
        Assert.Equal(1, await depot.MatParcAlerteAsync(jeton, ct));
        Assert.Single((await depot.MatParcAsync(jeton, "essai parc", "onduleur", "en_service", "30j", 1, 20, ct)).Lignes);
        Assert.Empty((await depot.MatParcAsync(jeton, null, null, null, "echue", 1, 20, ct)).Lignes);

        // Doublon de série refusé
        Assert.Equal("doublon", (await depot.MatParcEnregistrerAsync(jeton, null, officine, null, modele, "sn-1", aujourdhui, "editeur", 12, null, 0, null, null, "x", ct)).Statut);

        // Mise en service, puis états
        Assert.Equal("essais", await depot.MatParcServiceAsync(jeton, p, aujourdhui, "Technicien Essai", ["inconnu"], true, null, "x", ct));
        Assert.Equal("ok", await depot.MatParcServiceAsync(jeton, p, aujourdhui, "Technicien Essai", ["onduleur", "logiciel"], true, "RAS", await Code(), ct));
        fiche = await depot.MatParcFicheAsync(jeton, p, ct);
        Assert.Equal(new[] { "logiciel", "onduleur" }, (string[])fiche.Valeur(fiche.Lignes[0], "service_essais")!);
        Assert.Equal("date", await depot.MatParcEtatAsync(jeton, p, "retire", null, "x", ct));
        Assert.Equal("ok", await depot.MatParcEtatAsync(jeton, p, "en_panne", null, await Code(), ct));
        Assert.Equal("ok", await depot.MatParcEtatAsync(jeton, p, "retire", aujourdhui, await Code(), ct));
        Assert.Equal("fige", await depot.MatParcEtatAsync(jeton, p, "en_service", null, "x", ct));
        Assert.Equal(0, await depot.MatParcAlerteAsync(jeton, ct));

        // Un titulaire n'a aucune de ces fonctions (refus de la base : 42501)
        var (depotT, jetonT, _) = await PreparerAsync(b, "titulaire.parc", "titulaire");
        var refus = await Assert.ThrowsAsync<PostgresException>(() => depotT.MatParcAsync(jetonT, null, null, null, null, 1, 20, ct));
        Assert.Equal("42501", refus.SqlState);
    }
}
