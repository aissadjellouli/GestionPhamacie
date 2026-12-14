using System.Text.RegularExpressions;
using Npgsql;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Script central 106, service matériel lot 4 : écran de l'ÉDITEUR « Interventions » et écran du TECHNICIEN « Mes interventions ». Accès (liste
/// fermée du technicien), code de confirmation pour toute écriture de l'éditeur, rapport du technicien sans code, saisie gardée, un message pour
/// chaque statut de la base, listes fermées identiques à celles de la base, navigation, rôle dans l'écran Comptes, et parcours complet par le dépôt
/// sur une base jetable (remplacement d'un ordinateur jusqu'à la fin, cloisonnement du technicien).
/// </summary>
public class MaterielInterventionsEcransTests
{
    private const string MotDePasse = "Essai-Interventions-2026!";
    private const string Ecran = "/materiel/interventions";
    private const string EcranTechnicien = "/interventions";

    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static readonly string[] Actions =
    [
        "/actions/materiel/interventions/affecter", "/actions/materiel/interventions/annuler", "/actions/materiel/interventions/nouveau-poste",
        "/actions/materiel/interventions/ouvrir", "/actions/materiel/interventions/rapport", "/actions/materiel/interventions/renvoyer",
        "/actions/materiel/interventions/retour", "/actions/materiel/interventions/terminer",
    ];
    private const string ActionTechnicien = "/actions/interventions/rapport";

    private static string Racine(params string[] chemin) => Path.Combine([Depot.Racine(), .. chemin]);
    private static string Source(params string[] chemin) => File.ReadAllText(Racine(["src", "Pharma.Cloud.Web", .. chemin]));
    private static string Script => File.ReadAllText(Racine("database", "migration", "cloud", "106_materiel_interventions.sql"));
    private static string PageSource => Source("Composants", "Pages", "MaterielInterventions.razor");
    private static string PageTechnicien => Source("Composants", "Pages", "InterventionsTechnicien.razor");
    private static string ActionsSource => Source("Points", "ActionsMaterielInterventions.cs");

    // ------------------------------------------------------------------ accès

    [Fact]
    public void Ecran_et_actions_de_l_editeur_seulement()
    {
        foreach (var c in Actions.Append(Ecran))
        {
            Assert.Null(ControleAcces.Redirection(c, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("titulaire")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, S("technicien")));
            Assert.Equal("/connexion", ControleAcces.Redirection(c, null));
        }
    }

    [Fact]
    public void Le_technicien_n_a_que_ses_interventions_son_rapport_et_les_ecrans_communs()
    {
        var t = S("technicien");
        Assert.Null(ControleAcces.Redirection(EcranTechnicien, t));
        Assert.Null(ControleAcces.Redirection(ActionTechnicien, t));
        Assert.Null(ControleAcces.Redirection("/mon-journal", t));
        Assert.Null(ControleAcces.Redirection("/mot-de-passe", t));
        Assert.Equal("/interventions", ControleAcces.Redirection("/", t));
        foreach (var c in new[] { "/officines", "/comptes", "/materiel/parc", "/materiel/catalogue", "/materiel/commandes", "/mes-officines", "/actions/code-action",
                     "/actions/materiel/parc/etat", "/reseaux", "/vitrine" })
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(c, t));
        // Ni l'éditeur ni le titulaire n'ouvrent l'écran du technicien
        Assert.Equal("/acces-refuse", ControleAcces.Redirection(EcranTechnicien, S("editeur")));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection(ActionTechnicien, S("titulaire")));
    }

    [Fact]
    public void Les_pages_sont_declarees_et_chaque_action_est_mappee()
    {
        Assert.Contains($"@page \"{Ecran}\"", PageSource);
        Assert.Contains($"@page \"{EcranTechnicien}\"", PageTechnicien);
        var posts = Regex.Matches(ActionsSource, @"MapPost\(""(/[^""]+)""").Select(m => "/actions" + m.Groups[1].Value).Order();
        Assert.Equal(Actions.Append(ActionTechnicien).Order(), posts);
        Assert.Contains("ActionsMaterielInterventions.Mapper(g);", Source("Points", "ActionsEcrans.cs"));
        var cibles = Regex.Matches(PageSource, @"<form method=""post"" action=""([^""]+)""").Select(m => "/" + m.Groups[1].Value)
            .Append("/actions/materiel/interventions/rapport").Distinct().Order();
        Assert.Equal(Actions.Order(), cibles);
        Assert.Contains("Action=\"actions/materiel/interventions/rapport\"", PageSource);
        Assert.Contains("Action=\"actions/interventions/rapport\"", PageTechnicien);
    }

    [Fact]
    public void Chaque_action_verifie_la_session_limite_le_debit_et_l_editeur_donne_le_code()
    {
        var source = ActionsSource;
        Assert.Equal(Actions.Length, Regex.Matches(source, @"ctx\.Session\(\) is not \{ Editeur: true \}\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Single(Regex.Matches(source, @"ctx\.Session\(\) is not \{ Technicien: true \}\) return Results\.Redirect\(""/acces-refuse""\)"));
        Assert.Equal(Actions.Length + 1, Regex.Matches(source, @"\.RequireRateLimiting\(""code""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"codes\.EmpreinteAction\(ActionsCode\.Editeur, code\)").Count);
        // Le rapport du technicien n'a pas de code ; son formulaire n'en montre pas
        Assert.DoesNotContain("ChampCode", PageTechnicien);
    }

    [Fact]
    public void Chaque_formulaire_a_son_jeton_et_des_champs_gardables()
    {
        foreach (var page in new[] { PageSource, PageTechnicien, Source("Composants", "Partages", "RapportInterventionFormulaire.razor") })
        {
            Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<AntiforgeryToken />").Count);
            foreach (Match m in Regex.Matches(page, @"<(?:input|select|textarea)\b[^>]*\bname=""([^""@]+)"""))
                if (m.Groups[1].Value is not ("code" or "retour" or "formulaire" or "action"))
                    Assert.True(SaisiesGardees.Gardable(m.Groups[1].Value), m.Groups[1].Value);
            Assert.DoesNotContain("style=\"", page);
            Assert.DoesNotContain("@onclick", page);
            Assert.DoesNotContain("@rendermode", page);
        }
        var formulaires = Regex.Matches(PageSource + PageTechnicien, @"private const string F\w* = ""([^""]+)"";").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(9, formulaires.Distinct().Count());
        foreach (var f in formulaires) Assert.True(SaisiesGardees.FormulaireValide(f), f);
        // Sans ChampCode, le formulaire du technicien se désigne lui-même pour garder sa saisie
        Assert.Contains("<input type=\"hidden\" name=\"formulaire\" value=\"@Formulaire\" />", Source("Composants", "Partages", "RapportInterventionFormulaire.razor"));
    }

    // ------------------------------------------------------------------ messages : un texte pour chaque statut de la base

    private static string Corps(string fonction)
    {
        var debut = Script.IndexOf("CREATE OR REPLACE FUNCTION " + fonction + "(", StringComparison.Ordinal);
        Assert.True(debut >= 0, fonction);
        return Script[debut..Script.IndexOf("END $$;", debut, StringComparison.Ordinal)];
    }

    [Theory]
    [InlineData("cloud_ecran_matinter_ouvrir", "matinter_")]
    [InlineData("cloud_ecran_matinter_affecter", "matinter_")]
    [InlineData("cloud_ecran_matinter_renvoyer", "matinter_")]
    [InlineData("cloud_ecran_matinter_retour", "matinter_")]
    [InlineData("cloud_ecran_matinter_rapport", "matinter_")]
    [InlineData("cloud_ecran_matinter_nouveau_poste", "matinter_")]
    [InlineData("cloud_ecran_matinter_terminer", "matinterfin_")]
    [InlineData("cloud_ecran_matinter_annuler", "matinter_")]
    [InlineData("cloud_ecran_techinter_rapport", "matinter_")]
    public void Chaque_statut_de_la_base_a_son_message(string fonction, string prefixe)
    {
        var corps = Corps(fonction);
        var statuts = Regex.Matches(corps, @"THEN '([a-z_]+)'").Select(m => m.Groups[1].Value).Distinct().ToList();
        if (corps.Contains("cloud_materiel_rapport_refus(", StringComparison.Ordinal))
            statuts.AddRange(Regex.Matches(Corps("cloud_materiel_rapport_refus"), @"THEN '([a-z_]+)'").Select(m => m.Groups[1].Value));
        Assert.NotEmpty(statuts);
        foreach (var s in statuts.Where(s => s is not ("prise_en_charge" or "terminee" or "annulee" or "chez_fournisseur")))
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
        var cles = Regex.Matches(ActionsSource, @"\b(matinter_[a-z_]+)\b").Select(m => m.Groups[1].Value).Where(c => !c.EndsWith("_", StringComparison.Ordinal))
            .Distinct().ToList();
        Assert.Equal(9, cles.Count);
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
        Assert.Equal(Liste("ck_materiel_intervention_nature"), MaterielLibelles.NaturesIntervention.Select(x => x.Cle));
        Assert.Equal(Liste("ck_materiel_intervention_statut"), MaterielLibelles.StatutsIntervention.Select(x => x.Cle));
        Assert.Equal(Liste("ck_materiel_intervention_suivi_evenement"), MaterielLibelles.EvenementsIntervention.Select(x => x.Cle));
        Assert.Equal(new[] { "editeur", "titulaire", "technicien" }, Liste("ck_compte_distant_role"));
        // Le rapport contrôle les mêmes essais que la mise en service
        Assert.Contains("ARRAY[" + string.Join(", ", MaterielLibelles.Essais.Select(x => $"'{x.Cle}'")) + "]", Corps("cloud_materiel_rapport_refus"));
    }

    [Fact]
    public void Adresse_sans_choix_garde_les_filtres()
    {
        Assert.Equal("/materiel/interventions?page=2&statut=en_cours&parc=4",
            ActionsMaterielInterventions.SansChoix("/materiel/interventions?intervention=7&page=2&statut=en_cours&parc=4&action=fin"));
        Assert.Equal("/materiel/interventions?page=1",
            ActionsMaterielInterventions.SansChoix("/materiel/interventions?action=creer&officine_texte=essai&choix=0f0e0d0c-0000-0000-0000-000000000001"));
    }

    // ------------------------------------------------------------------ navigation, comptes, parc

    [Fact]
    public void L_ecran_est_range_sous_officines_et_le_technicien_a_son_menu()
    {
        var d = Navigation.DomaineEditeur(Ecran);
        Assert.Equal("officines", d?.Cle);
        Assert.True(Navigation.MenuLateral(d, Ecran));
        var fil = Navigation.FilEditeur(Ecran);
        Assert.Equal("Interventions", fil[^1].Libelle);
        Assert.Equal(new[] { "interventions", "journal" }, Navigation.Technicien.Select(x => x.Cle));
        Assert.Equal("interventions", Navigation.DomaineTechnicien(EcranTechnicien)?.Cle);
        var mise = Source("Composants", "Mise", "MiseEnPage.razor");
        Assert.Contains("Session is { Technicien: true } ? \"interventions\"", mise);
        Assert.Contains("Session is { Technicien: true } ? Navigation.Technicien", mise);
    }

    [Fact]
    public void Le_role_technicien_est_propose_dans_l_ecran_comptes()
    {
        var comptes = Source("Composants", "Pages", "Comptes.razor");
        Assert.Contains("<option value=\"technicien\" selected=\"@(Filtre.Role == \"technicien\")\">Technicien</option>", comptes);
        Assert.Contains("<option value=\"technicien\" selected=\"@(Saisie.Texte(\"compte-creer\", \"role\") == \"technicien\")\">Technicien (interventions)</option>", comptes);
        Assert.Contains("\"titulaire\", \"editeur\", \"technicien\"", comptes);
        Assert.Contains("technicien (interventions sur le matériel)", Pharma.Shared.MessageIdentifiant.Texte("a.b", "technicien", null, false));
        Assert.True(S("technicien").Technicien);
        Assert.False(S("technicien").Editeur || S("technicien").Titulaire);
    }

    [Fact]
    public void La_fiche_du_parc_mene_a_ses_interventions()
    {
        Assert.Contains("materiel/interventions?parc={Parc}", Source("Composants", "Pages", "MaterielParc.razor"));
    }

    // ------------------------------------------------------------------ parcours complet par le dépôt, sur une base jetable

    private static async Task<(DepotEcrans Depot, string Empreinte, CodesSecondFacteur Codes)> PreparerAsync(BaseCentraleJetable b, string identifiant, string role)
    {
        await b.ExecuterAsync($"SELECT cloud_compte_distant_creer('{identifiant}', 'Compte {identifiant}', '{role}', $1, NULL, 'm@exemple.invalid', 'tests')",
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

    /// <summary>Script 132 : le technicien affiche le texte exact (société saisie), l'accepte avec l'empreinte affichée ; une autre empreinte est refusée ; un rejeu aussi.</summary>
    private static async Task AccepterEngagementAsync(DepotEcrans depot, string jeton, string societe)
    {
        var ct = CancellationToken.None;
        var etat = await depot.TechEngagementEtatAsync(jeton, ct);
        Assert.Equal(false, etat.Valeur(etat.Lignes[0], "a_jour"));
        Assert.Equal("societe", (await depot.TechEngagementTexteAsync(jeton, "X", ct)).Statut);
        var (statut, version, texte, empreinte) = await depot.TechEngagementTexteAsync(jeton, societe, ct);
        Assert.Equal("ok", statut);
        Assert.Contains(societe, texte);
        Assert.Equal(Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(texte!))), empreinte);
        Assert.Equal("texte_change", await depot.TechEngagementAccepterAsync(jeton, version, societe, new string('0', 64), "::1", ct));
        Assert.Equal("version", await depot.TechEngagementAccepterAsync(jeton, 99, societe, empreinte, "::1", ct));
        Assert.Equal("ok", await depot.TechEngagementAccepterAsync(jeton, version, societe, empreinte, "::1", ct));
        Assert.Equal("deja", await depot.TechEngagementAccepterAsync(jeton, version, societe, empreinte, "::1", ct));
        etat = await depot.TechEngagementEtatAsync(jeton, ct);
        Assert.Equal(true, etat.Valeur(etat.Lignes[0], "a_jour"));
        Assert.Equal(empreinte, etat.Valeur(etat.Lignes[0], "acceptee_empreinte"));
        Assert.Equal(texte, etat.Valeur(etat.Lignes[0], "acceptee_texte"));
    }

    [FactBaseCentrale]
    public async Task Base_remplacement_d_un_ordinateur_de_l_ouverture_a_la_fin_par_le_depot()
    {
        using var b = BaseCentraleJetable.Creer();
        Assert.NotNull(b);
        var (depot, jeton, codes) = await PreparerAsync(b, "editeur.inter", "editeur");
        var (depotT, jetonT, _) = await PreparerAsync(b, "tech.inter", "technicien");
        var (depotB, jetonB, _) = await PreparerAsync(b, "tech.autre", "technicien");
        var ct = CancellationToken.None;
        var n = 500000;
        async Task<string> Code()
        {
            await b.ExecuterAsync("DELETE FROM code_second_facteur");   // limite de 5 codes par quart d'heure : base jetable
            var chiffres = (++n).ToString();
            Assert.Equal("envoye", (await depot.CreerCodeAsync(jeton, "action", codes.Empreinte(ActionsCode.ObjetEmpreinte(ActionsCode.Editeur), chiffres)!, "fichier", ActionsCode.Editeur, ct)).Statut);
            return codes.EmpreinteAction(ActionsCode.Editeur, chiffres)!;
        }
        var officine = Guid.NewGuid();
        await b.ExecuterAsync($"INSERT INTO officine (id, libelle) VALUES ('{officine}', 'Pharmacie Essai Interventions')");
        await b.ExecuterAsync("INSERT INTO materiel_fournisseur (raison_sociale, mode_vente, statut) VALUES ('Fournisseur Inter', 'revente', 'actif')");
        await b.ExecuterAsync("""
            INSERT INTO materiel_article (type_materiel, marque, modele, fournisseur_id, prix_achat, marge_type, marge_valeur, garantie_mois)
            SELECT 'ordinateur', 'MarqueInter', 'PC-1', id, 90000, 'montant', 0, 12 FROM materiel_fournisseur
            """);
        await b.ExecuterAsync($"""
            INSERT INTO materiel_parc (officine_id, emplacement, modele_id, article_id, numero_serie, pose_le, garant_pharmacien, garantie_pharmacien_mois,
                                       fournisseur_id, garantie_fournisseur_mois)
            SELECT '{officine}', 'Caisse 1', a.modele_id, a.id, s.serie, s.pose, 'fournisseur', 12, a.fournisseur_id, 12
            FROM materiel_article a, (VALUES ('SN-ANCIEN', current_date - 900), ('SN-NOUVEAU', current_date)) s(serie, pose)
            """);
        var ancien = (long)(await b.ScalaireAsync("SELECT id FROM materiel_parc WHERE numero_serie = 'SN-ANCIEN'"))!;
        var nouveau = (long)(await b.ScalaireAsync("SELECT id FROM materiel_parc WHERE numero_serie = 'SN-NOUVEAU'"))!;
        var technicien = (Guid)(await b.ScalaireAsync("SELECT id FROM compte_distant WHERE identifiant = 'tech.inter'"))!;

        // Ouverture : contrôles avant le code, puis ouverte
        Assert.Equal("description", (await depot.MatInterOuvrirAsync(jeton, officine, ancien, "remplacement_poste", "x", null, "x", ct)).Statut);
        var (statut, id) = await depot.MatInterOuvrirAsync(jeton, officine, ancien, "remplacement_poste", "Remplacer le PC de la caisse 1", "Mme Essai", await Code(), ct);
        Assert.Equal("ok", statut);
        var i = id!.Value;
        Assert.Single((await depot.MatInterParcOfficineAsync(jeton, officine, ct)).Lignes, l => l[0] is long x && x == nouveau);
        Assert.Contains((await depot.MatInterTechniciensAsync(jeton, ct)).Lignes, l => l[0] is Guid g && g == technicien);

        // Renvoi hors garantie : permis et signalé, puis retour
        var (renvoi, hors) = await depot.MatInterRenvoyerAsync(jeton, i, "Transporteur", await Code(), ct);
        Assert.Equal(("ok", true), (renvoi, hors));
        Assert.Equal("ok", await depot.MatInterRetourAsync(jeton, i, null, await Code(), ct));

        // Script 132 : sans l'engagement de confidentialité accepté, ni affectation (refusée avant le code) ni écran du technicien (42501)
        Assert.Equal("engagement", await depot.MatInterAffecterAsync(jeton, i, technicien, "faux", ct));
        var sansEngagement = await Assert.ThrowsAsync<PostgresException>(() => depotT.TechInterAsync(jetonT, null, 1, 20, ct));
        Assert.Equal("42501", sansEngagement.SqlState);
        var listeTechniciens = await depot.MatInterTechniciensAsync(jeton, ct);
        Assert.All(listeTechniciens.Lignes, l => Assert.False(listeTechniciens.Valeur(l, "a_jour") is true));
        await AccepterEngagementAsync(depotT, jetonT, "Maintenance Essai");
        await AccepterEngagementAsync(depotB, jetonB, "Autre Société");
        Assert.All((await depot.MatInterTechniciensAsync(jeton, ct)).Lignes, l => Assert.True(l[5] is true && l[3] is 1));

        // Affectation, rapport du technicien sans code ; l'autre technicien ne voit rien
        Assert.Equal("ok", await depot.MatInterAffecterAsync(jeton, i, technicien, await Code(), ct));
        Assert.Single((await depotT.TechInterAsync(jetonT, null, 1, 20, ct)).Lignes);
        Assert.Empty((await depotB.TechInterAsync(jetonB, null, 1, 20, ct)).Lignes);
        Assert.Empty((await depotB.TechInterFicheAsync(jetonB, i, ct)).Lignes);
        Assert.Equal("ok", await depotT.TechInterRapportAsync(jetonT, i,
            new RapportIntervention("PC trop lent", "Nouveau PC posé", null, 90, ["logiciel", "impression"], true, true, true), ct));

        // Fin : l'ancien doit être retiré au parc, le nouveau choisi
        Assert.Equal("ancien", await depot.MatInterTerminerAsync(jeton, i, await Code(), ct));
        Assert.Equal("ok", await depot.MatParcEtatAsync(jeton, ancien, "retire", DateOnly.FromDateTime(DateTime.Today), await Code(), ct));
        Assert.Equal("nouveau", await depot.MatInterTerminerAsync(jeton, i, await Code(), ct));
        Assert.Equal("ok", await depot.MatInterNouveauPosteAsync(jeton, i, nouveau, await Code(), ct));
        Assert.Equal("ok", await depot.MatInterTerminerAsync(jeton, i, await Code(), ct));
        var fiche = await depot.MatInterFicheAsync(jeton, i, ct);
        Assert.Equal("terminee", fiche.Valeur(fiche.Lignes[0], "statut"));
        Assert.True((await depot.MatInterSuiviAsync(jeton, i, ct)).Lignes.Count >= 7);
        Assert.Single((await depot.MatInterAsync(jeton, null, "terminee", null, null, nouveau, 1, 20, ct)).Lignes);

        // Cloisonnement : le technicien n'ouvre pas l'écran de l'éditeur (refus de la base : 42501)
        var refus = await Assert.ThrowsAsync<PostgresException>(() => depotT.MatInterAsync(jetonT, null, null, null, null, null, 1, 20, ct));
        Assert.Equal("42501", refus.SqlState);
        refus = await Assert.ThrowsAsync<PostgresException>(() => depotT.MatParcAsync(jetonT, null, null, null, null, 1, 20, ct));
        Assert.Equal("42501", refus.SqlState);
    }
}
