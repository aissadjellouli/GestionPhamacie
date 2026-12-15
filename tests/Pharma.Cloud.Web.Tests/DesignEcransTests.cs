using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Pharma.Cloud.Web.Composants.Partages;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Propositions de design du 2026-11-29 (écrans du central) : accueil « À faire » (1), états vides utiles (2), ligne d'étapes (3), fil
/// d'Ariane et onglet juste (4), tableau sans ligne sans en-tête (7), focus, cases et textes d'aide (8, partie central).
/// </summary>
public class DesignEcransTests
{
    private static readonly Guid Officine = Guid.Parse("5b0c2f4e-1d2a-4c3b-9e8f-0a1b2c3d4e5f");
    private static SessionEcran Titulaire => new(1, Guid.NewGuid(), "a.b", "A", "titulaire", "ouverte", DateTime.UtcNow.AddHours(1), false);
    private static SessionEcran Editeur => new(2, Guid.NewGuid(), "e.f", "E", "editeur", "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Fichier(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), .. chemin]));
    private static string Page(string nom) => Fichier("src", "Pharma.Cloud.Web", "Composants", "Pages", nom + ".razor");

    /// <summary>Chemin servi par une adresse relative à la balise base « / » (sans requête ni ancre).</summary>
    private static string Chemin(string adresse) => "/" + adresse.Split('?', '#')[0];

    private static IReadOnlyList<Regex> Routes() =>
        Directory.GetFiles(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants", "Pages"), "*.razor")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"@page ""([^""]+)""").Select(m => m.Groups[1].Value))
            .Select(r => new Regex("^" + Regex.Replace(Regex.Escape(r), @"\\\{\w+:guid}", "[0-9a-f-]{36}") + "$", RegexOptions.IgnoreCase)).ToList();

    /// <summary>Une adresse du titulaire : route réelle, permise au titulaire, refusée à l'éditeur, sans ancre seule (balise base « / »).</summary>
    private static void AdresseDuTitulaire(string adresse)
    {
        Assert.False(adresse.StartsWith('#'), "Une ancre seule mènerait à la racine du site (balise base « / ») : " + adresse);
        Assert.Contains(Routes(), r => r.IsMatch(Chemin(adresse)));
        Assert.Null(ControleAcces.Redirection(Chemin(adresse), Titulaire));
        Assert.Equal("/acces-refuse", ControleAcces.Redirection(Chemin(adresse), Editeur));
    }

    // ------------------------------------------------------------------ 4. fil d'Ariane et onglet du menu

    private static readonly string[] PagesOfficine = ["reseaux", "charte", "entraide", "entraide-liste", "entraide-votes", "referentiels", "journal", "ordres"];

    [Theory]
    [InlineData("/reseaux", "reseaux")]
    [InlineData("/mes-officines", "mes-officines")]
    [InlineData("/", "mes-officines")]
    [InlineData("/mes-officines/ensemble", "mes-officines")]
    [InlineData("/rattacher", null)]
    [InlineData("/mon-journal", null)]
    [InlineData("/reseaux/autre", null)]
    public void Onglet_du_menu_hors_page_d_officine(string chemin, string? attendu) => Assert.Equal(attendu, FilAriane.Onglet(chemin));

    [Theory]
    [InlineData("reseaux", "reseaux")]
    [InlineData("charte", "reseaux")]
    [InlineData("entraide", "reseaux")]
    [InlineData("entraide-liste", "reseaux")]
    [InlineData("entraide-votes", "reseaux")]
    [InlineData("referentiels", "mes-officines")]
    [InlineData("journal", "mes-officines")]
    [InlineData("ordres", "mes-officines")]
    [InlineData("retirer", "mes-officines")]
    [InlineData("", "mes-officines")]
    public void Pages_reseaux_d_une_officine_marquent_l_onglet_Reseaux(string page, string attendu) =>
        Assert.Equal(attendu, FilAriane.Onglet($"/mes-officines/{Officine}/{page}".TrimEnd('/')));

    [Fact]
    public void Fil_de_chaque_page_d_officine_se_termine_par_la_page_courante_et_ne_mene_qu_a_des_ecrans_du_titulaire()
    {
        foreach (var page in PagesOfficine)
        {
            var fil = FilAriane.Construire($"/mes-officines/{Officine}/{page}", "Pharmacie des Oliviers");
            Assert.Equal("Mes officines", fil[0].Libelle);
            Assert.Equal("Pharmacie des Oliviers", fil[1].Libelle);
            Assert.Equal($"mes-officines/{Officine}", fil[1].Adresse);
            Assert.Null(fil[^1].Adresse);
            Assert.All(fil.Take(fil.Count - 1), m => Assert.NotNull(m.Adresse));
            Assert.All(fil.Where(m => m.Adresse is not null), m => AdresseDuTitulaire(m.Adresse!));
        }
    }

    [Fact]
    public void Fil_des_pages_reseaux_suit_la_hierarchie_du_design()
    {
        string Texte(string page) => string.Join(" > ", FilAriane.Construire($"/mes-officines/{Officine}/{page}", "Oliviers").Select(m => m.Libelle));
        Assert.Equal("Mes officines > Oliviers > Réseaux", Texte("reseaux"));
        Assert.Equal("Mes officines > Oliviers > Réseaux > Charte", Texte("charte"));
        Assert.Equal("Mes officines > Oliviers > Réseaux > Réseaux d'entraide", Texte("entraide"));
        Assert.Equal("Mes officines > Oliviers > Réseaux > Réseaux d'entraide > Réseaux publics", Texte("entraide-liste"));
        Assert.Equal("Mes officines > Oliviers > Réseaux > Réseaux d'entraide > Votes et plaintes", Texte("entraide-votes"));
        Assert.Equal("Mes officines > Oliviers > Référentiels", Texte("referentiels"));
        Assert.Equal("Mes officines > Oliviers", string.Join(" > ", FilAriane.Construire($"/mes-officines/{Officine}", "Oliviers").Select(m => m.Libelle)));
        Assert.Empty(FilAriane.Construire("/reseaux", null));   // refonte du central (lot 2) : domaine de l'en-tête, pas de fil
    }

    [Theory]
    [InlineData("/connexion")]
    [InlineData("/mes-officines")]
    [InlineData("/mes-officines/ensemble")]
    [InlineData("/mes-officines/reglages")]
    [InlineData("/mes-officines/pas-un-uuid/reseaux")]
    [InlineData("/mes-officines/<script>/charte")]
    [InlineData("/rattacher")]
    [InlineData("/reseaux/x")]
    public void Pas_de_fil_hors_des_pages_de_la_liste_fermee(string chemin) => Assert.Empty(FilAriane.Construire(chemin, "x"));

    [Fact]
    public void Page_inconnue_d_une_officine_et_retrait_sans_fil_nom_absent_dit_cette_officine()
    {
        Assert.Empty(FilAriane.Construire($"/mes-officines/{Officine}/retirer", "x"));
        Assert.Empty(FilAriane.Construire($"/mes-officines/{Officine}/inconnue", "x"));
        Assert.Equal("Cette officine", FilAriane.Construire($"/mes-officines/{Officine}", null)[1].Libelle);
        Assert.Equal("Cette officine", FilAriane.Construire($"/mes-officines/{Officine}", "  ")[1].Libelle);
    }

    private sealed class HorlogeFixe(DateTimeOffset debut) : TimeProvider
    {
        public DateTimeOffset Maintenant { get; set; } = debut;
        public override DateTimeOffset GetUtcNow() => Maintenant;
    }

    [Fact]
    public async Task Noms_des_officines_gardes_cinq_minutes_par_session_et_relus_ensuite()
    {
        var horloge = new HorlogeFixe(new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero));
        var noms = new NomsOfficines(horloge);
        var appels = 0;
        Task<IReadOnlyDictionary<Guid, string>> Charger(CancellationToken _) { appels++; return Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string> { [Officine] = "Oliviers" }); }

        Assert.Equal("Oliviers", await noms.ObtenirAsync(1, Officine, Charger, default));
        horloge.Maintenant = horloge.Maintenant.AddMinutes(4);
        Assert.Equal("Oliviers", await noms.ObtenirAsync(1, Officine, Charger, default));
        Assert.Equal(1, appels);
        // Autre session : sa propre lecture (jamais le nom lu pour une autre session)
        Assert.Equal("Oliviers", await noms.ObtenirAsync(2, Officine, Charger, default));
        Assert.Equal(2, appels);
        horloge.Maintenant = horloge.Maintenant.AddMinutes(2);
        Assert.Equal("Oliviers", await noms.ObtenirAsync(1, Officine, Charger, default));
        Assert.Equal(3, appels);
    }

    [Fact]
    public async Task Officine_absente_de_la_liste_n_est_pas_relue_plus_d_une_fois_par_30_secondes()
    {
        var horloge = new HorlogeFixe(new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero));
        var noms = new NomsOfficines(horloge);
        var appels = 0;
        Task<IReadOnlyDictionary<Guid, string>> Charger(CancellationToken _) { appels++; return Task.FromResult<IReadOnlyDictionary<Guid, string>>(new Dictionary<Guid, string>()); }

        Assert.Null(await noms.ObtenirAsync(1, Officine, Charger, default));
        Assert.Null(await noms.ObtenirAsync(1, Officine, Charger, default));
        Assert.Equal(1, appels);
        horloge.Maintenant = horloge.Maintenant.AddSeconds(31);
        Assert.Null(await noms.ObtenirAsync(1, Officine, Charger, default));
        Assert.Equal(2, appels);
    }

    [Fact]
    public void Menu_et_fil_dans_la_mise_en_page_du_titulaire_sans_boutons_de_retour_dans_les_pages_d_officine()
    {
        var mise = Fichier("src", "Pharma.Cloud.Web", "Composants", "Mise", "MiseEnPage.razor");
        Assert.Contains("class=\"fil-ariane\"", mise);
        Assert.Contains("Navigation.DomaineTitulaire(Chemin)", mise);   // refonte du central, lot 2 (FilAriane.Onglet appelé par Navigation)
        Assert.Contains("aria-label=\"Fil d'Ariane\"", mise);
        // Le nom vient de la base (rattachement du compte), jamais de l'adresse
        Assert.Contains("Depot.TitulaireOfficinesAsync", mise);
        foreach (var page in new[] { "ReseauxOfficine", "CharteReseau", "EntraideOfficine", "EntraideListe", "EntraideVotes", "ReferentielsOfficine", "TableauBord", "JournalOfficine", "OrdresOfficine" })
        {
            var texte = Page(page);
            Assert.DoesNotContain("href=\"mes-officines\">Mes officines</a>", texte);
            Assert.DoesNotContain(">Tableau de bord</a>", texte);
        }
        // Le fil ne remplace pas les liens entre pages sœurs : « Réseaux d'entraide » reste proposé depuis les votes
        Assert.Contains("Réseaux d'entraide</a>", Page("EntraideVotes"));
    }

    // ------------------------------------------------------------------ 1. carte « À faire »

    private static ResumeOfficine R(string nom, bool acces = true, bool charte = false, int demandes = 0, int votes = 0) =>
        new(Guid.NewGuid(), nom, acces, charte, demandes, votes);

    [Fact]
    public void Carte_a_faire_a_zero_garde_trois_tuiles_qui_mènent_a_la_page_reseaux()
    {
        var actions = AFaire.Calculer([R("A"), R("B")]);
        Assert.Equal(["charte", "demandes", "votes"], actions.Select(a => a.Cle));
        Assert.All(actions, a => { Assert.Equal(0, a.Nombre); Assert.Equal("rien à faire", a.Note); Assert.Equal("reseaux", a.Lien.Adresse); });
        Assert.Equal(0, AFaire.Total(actions));
    }

    [Fact]
    public void Tuile_d_une_seule_officine_concernee_mene_a_son_ecran_sinon_a_la_page_reseaux()
    {
        var a = R("Oliviers", charte: true, demandes: 2, votes: 1);
        var b = R("Port", demandes: 1);
        var actions = AFaire.Calculer([a, b]);
        Assert.Equal($"mes-officines/{a.Id}/charte", actions[0].Lien.Adresse);
        Assert.Equal("Oliviers", actions[0].Note);
        Assert.Equal("reseaux", actions[1].Lien.Adresse);
        Assert.Equal(3, actions[1].Nombre);
        Assert.Equal("2 officines", actions[1].Note);
        Assert.Equal($"mes-officines/{a.Id}/entraide-votes", actions[2].Lien.Adresse);
        Assert.Equal("1", actions[2].Nombre.ToString());
        Assert.Equal("vote ouvert", actions[2].Libelle);
        Assert.Equal("demandes d'entrée", actions[1].Libelle);
        Assert.Equal(5, AFaire.Total(actions));
        foreach (var t in actions) AdresseDuTitulaire(t.Lien.Adresse);
        Assert.Equal($"mes-officines/{b.Id}/entraide?onglet=demandes", AFaire.Calculer([b])[1].Lien.Adresse);
        AdresseDuTitulaire(AFaire.Calculer([b])[1].Lien.Adresse);
    }

    [Fact]
    public void Officine_sans_le_droit_reseaux_n_est_jamais_comptee_comme_rien_a_faire()
    {
        var sans = R("Sans", acces: false, charte: true, demandes: 9, votes: 9);
        var actions = AFaire.Calculer([sans, R("Avec", charte: true)]);
        Assert.Equal(1, actions[0].Nombre);
        Assert.Equal(0, actions[1].Nombre);
        Assert.Equal(1, AFaire.SansDroit([sans, R("Avec")]));
    }

    [Fact]
    public void Lecture_du_resume_056_charte_a_signer_seulement_avec_acces_et_version()
    {
        var id = Guid.NewGuid();
        var colonnes = new[] { "id", "libelle", "acces", "charte_version", "charte_signee_le", "defaut_rejoints", "entraide", "demandes_a_traiter", "votes_ouverts", "signalements_30j" };
        var table = new TableEcran(colonnes, [
            [id, "Oliviers", true, 1, null, 2, 1, 3, 4, 0],
            [Guid.NewGuid(), "Signée", true, 1, DateTimeOffset.UtcNow, 0, 0, 0, 0, 0],
            [Guid.NewGuid(), "Sans droit", false, 1, null, null, null, null, null, null],
        ], 3);
        var officines = AFaire.Lire(table);
        Assert.Equal(3, officines.Count);
        Assert.Equal((true, 3, 4), (officines[0].CharteASigner, officines[0].Demandes, officines[0].Votes));
        Assert.False(officines[1].CharteASigner);
        Assert.False(officines[2].CharteASigner);
        Assert.False(officines[2].Acces);
        Assert.Equal(0, officines[2].Demandes);
    }

    [Fact]
    public async Task Carte_a_faire_rendue_en_trois_tuiles_liens_avec_le_resume()
    {
        var a = R("Oliviers", charte: true, demandes: 2);
        var html = await Rendre<CarteAFaire>(new()
        {
            [nameof(CarteAFaire.Actions)] = AFaire.Calculer([a]), [nameof(CarteAFaire.SansDroit)] = 1,
        });
        Assert.Equal(3, Regex.Matches(html, "<a class=\"tuile tuile-lien\"").Count);
        Assert.Contains("3 actions vous attendent.", html);
        Assert.Contains("1 officine sans le droit « Réseaux d'officines » : non comptée.", html);
        Assert.Contains($"href=\"mes-officines/{a.Id}/charte\"", html);
        Assert.Contains("Signer · Oliviers", html);
        Assert.Contains("rien à faire", html);
    }

    [Fact]
    public void Accueil_du_titulaire_lit_la_fonction_056_sans_script_pour_la_carte_et_la_carte_est_au_dessus_du_tableau()
    {
        var page = Page("MesOfficines");
        Assert.Contains("Depot.TitulaireReseauxResumeAsync", page);
        Assert.True(page.IndexOf("<CarteAFaire", StringComparison.Ordinal) < page.IndexOf("<TableauEcran", StringComparison.Ordinal));
        Assert.True(File.Exists(Path.Combine(Depot.Racine(), "database", "migration", "cloud", "056_resume_reseaux_titulaire.sql")));   // les scripts suivants (057 à 060) ne changent pas cette lecture
    }

    // ------------------------------------------------------------------ 2. états vides

    private static IEnumerable<ContenuVide> TousLesEtatsVides()
    {
        foreach (var signee in new[] { true, false })
        {
            foreach (var contexte in new[] { "reseaux", "votes", "signalements", "plaintes" }) yield return EtatsVides.SansReseauEntraide(Officine, signee, contexte);
            foreach (var disponible in new[] { true, false }) yield return EtatsVides.AucunReseauDefautRejoint(Officine, signee, disponible);
        }
        yield return EtatsVides.AucuneDemande(Officine);
        yield return EtatsVides.AucunReseauPublic(Officine, true);
        yield return EtatsVides.AucunReseauPublic(Officine, false);
        yield return EtatsVides.AucunVote(Officine);
        yield return EtatsVides.AucunSignalement(Officine);
        yield return EtatsVides.AucunePlainte(Officine, true);
        yield return EtatsVides.AucunePlainte(Officine, false);
        yield return EtatsVides.AucunAutreMembre(Officine);
        yield return EtatsVides.AucunReseauARejoindre(true);
        yield return EtatsVides.AucunReseauARejoindre(false);
        yield return EtatsVides.AucuneOfficine();
    }

    [Fact]
    public void Chaque_etat_vide_dit_la_raison_et_propose_au_plus_trois_etapes_vers_des_ecrans_du_titulaire()
    {
        foreach (var c in TousLesEtatsVides())
        {
            Assert.False(string.IsNullOrWhiteSpace(c.Titre));
            Assert.False(string.IsNullOrWhiteSpace(c.Raison));
            Assert.True(c.Etapes.Count <= 3, c.Titre);
            foreach (var e in c.Etapes.Where(e => e.Adresse is not null)) AdresseDuTitulaire(e.Adresse!);
            Assert.All(c.Etapes.Where(e => e.Faite), e => Assert.Null(e.Adresse));
        }
    }

    [Fact]
    public void Etat_vide_sans_reseau_garde_la_charte_signee_cochee_et_les_etapes_dans_l_ordre()
    {
        var signee = EtatsVides.SansReseauEntraide(Officine, true, "reseaux");
        Assert.True(signee.Etapes[0].Faite);
        Assert.Null(signee.Etapes[0].Adresse);
        var non = EtatsVides.SansReseauEntraide(Officine, false, "reseaux");
        Assert.False(non.Etapes[0].Faite);
        Assert.Equal($"mes-officines/{Officine}/charte", non.Etapes[0].Adresse);
        Assert.Equal($"mes-officines/{Officine}/entraide-liste", non.Etapes[1].Adresse);
        Assert.Equal($"mes-officines/{Officine}/entraide?onglet=nouveau", non.Etapes[2].Adresse);
    }

    [Fact]
    public void Etats_vides_de_l_editeur_pointent_vers_ses_propres_ecrans_et_ses_formulaires()
    {
        var noms = EtatsVides.AucunNomRefuse(false);
        Assert.Equal("noms-refuses#libelle", noms.Etapes[0].Adresse);
        Assert.Equal("noms-refuses", EtatsVides.AucunNomRefuse(true).Etapes[0].Adresse);
        Assert.Equal("reference-referentiels#source", EtatsVides.AucuneVersionReference().Etapes[0].Adresse);
        foreach (var e in noms.Etapes.Concat(EtatsVides.AucuneVersionReference().Etapes))
        {
            Assert.Null(ControleAcces.Redirection(Chemin(e.Adresse!), Editeur));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(Chemin(e.Adresse!), Titulaire));
        }
    }

    [Fact]
    public async Task Etat_vide_rendu_avec_ses_etapes_cliquables_et_la_coche_des_etapes_faites()
    {
        var html = await Rendre<EtatVide>(new() { [nameof(EtatVide.Contenu)] = EtatsVides.SansReseauEntraide(Officine, true, "votes") });
        Assert.Contains("Pas encore de réseau d'entraide pour cette officine", html);
        Assert.Contains("<li class=\"faite\"><span class=\"coche\" aria-hidden=\"true\">✓</span>", html);
        Assert.Contains($"<a href=\"mes-officines/{Officine}/entraide-liste\">Rejoindre un réseau public</a>", html);
        Assert.Equal(2, Regex.Matches(html, "<a href=").Count);
    }

    [Fact]
    public async Task Tableau_sans_ligne_n_a_aucun_en_tete_seulement_le_message_ou_l_etat_vide()
    {
        var vide = TableEcran.Vide;
        var message = await Rendre<TableauEcran>(new() { [nameof(TableauEcran.Table)] = vide, [nameof(TableauEcran.Vide)] = "Aucune plainte." });
        Assert.Contains("Aucune plainte.", message);
        Assert.DoesNotContain("<th", message);
        Assert.DoesNotContain("<table", message);
        var etat = await Rendre<TableauEcran>(new() { [nameof(TableauEcran.Table)] = vide, [nameof(TableauEcran.Etat)] = EtatsVides.AucuneOfficine() });
        Assert.Contains("etat-vide", etat);
        Assert.DoesNotContain("<th", etat);
        var plein = await Rendre<TableauEcran>(new()
        {
            [nameof(TableauEcran.Table)] = new TableEcran(["libelle"], [["Oliviers"]], 1),
        });
        Assert.Contains("<th scope=\"col\">", plein);
    }

    // ---- Design du central (2026-12-08) : pleine largeur, cases à cocher au lieu des listes à choix multiple, lisibilité ----

    [Fact]
    public void Aucune_liste_a_choix_multiple_dans_les_ecrans_du_central()
    {
        foreach (var f in Directory.GetFiles(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants"), "*.razor", SearchOption.AllDirectories))
        {
            var texte = File.ReadAllText(f);
            Assert.False(Regex.IsMatch(texte, @"<select[^>]*\smultiple"), $"{Path.GetFileName(f)} : liste à choix multiple (charte : cases à cocher)");
            Assert.DoesNotContain("Ctrl + clic", texte);
        }
    }

    [Fact]
    public void Wilayas_couvertes_d_un_fournisseur_en_cases_a_cocher_avec_compteur_toutes_et_aucune()
    {
        var page = Page("MaterielFournisseurs");
        Assert.Contains("<fieldset class=\"champ-large cases-groupe\" data-cases-groupe>", page);
        Assert.Contains("type=\"checkbox\" name=\"wilayas\" value=\"@wc\"", page);
        Assert.Contains("<span>@wc · @wn</span>", page);   // code et nom de la wilaya, jamais le code seul
        Assert.Contains("data-cases-compte", page);
        Assert.Contains("data-cocher=\"tout\"", page);
        Assert.Contains("data-cocher=\"rien\"", page);
        Assert.Contains("hidden data-cases-outils", page);   // sans script, les boutons restent cachés
        var js = Fichier("src", "Pharma.Cloud.Web", "wwwroot", "js", "ecrans.js");
        Assert.Contains("[data-cases-groupe]", js);
        Assert.Contains("[data-cocher]", js);
    }

    [Fact]
    public void Menu_lateral_colle_a_gauche_et_contenu_en_pleine_largeur()
    {
        var css = Fichier("src", "Pharma.Cloud.Web", "wwwroot", "css", "app.css");
        var design = css[css.IndexOf("Design du central, 2026-12-08", StringComparison.Ordinal)..];
        Assert.Contains(".cadre-domaine { max-width: 1920px; margin: 0;", design);
        Assert.Contains(".cadre-domaine > .nav-domaine { flex: 0 0 208px;", design);
        Assert.Contains(".fil-ariane:has(+ .cadre-domaine)", design);
        Assert.Contains(".cases-liste {", design);
    }

    [Theory]
    [InlineData("Comptes")]
    [InlineData("MaterielFournisseurs")]
    [InlineData("MaterielCatalogue")]
    [InlineData("MaterielFormules")]
    [InlineData("MaterielCommandes")]
    [InlineData("MaterielParc")]
    public void Fiche_en_fenetre_flottante_et_tableau_en_pleine_largeur(string nom)
    {
        var page = Page(nom);
        Assert.DoesNotContain("class=\"panneau colonne-compte\"", page);   // plus de colonne fixe à droite du tableau
        Assert.Contains("@if (FenetreOuverte)", page);
        Assert.Contains("<FenetreFiche Titre=", page);
        Assert.Contains("Fermer=\"@AdresseListe\"", page);
        Assert.Contains("<Message Erreur=\"@(FenetreOuverte ? null : Erreur)\"", page);   // message montré dans la fenêtre quand elle est ouverte
        Assert.DoesNotContain("Choisissez un", page);   // plus de panneau d'attente
    }

    [Fact]
    public void Fenetre_fiche_fermable_par_echap_et_menu_sur_toute_la_hauteur()
    {
        var fenetre = Fichier("src", "Pharma.Cloud.Web", "Composants", "Partages", "FenetreFiche.razor");
        Assert.Contains("data-fenetre-formulaire", fenetre);
        Assert.Contains("data-fermer-fenetre", fenetre);
        Assert.Contains("aria-modal=\"true\"", fenetre);
        var css = Fichier("src", "Pharma.Cloud.Web", "wwwroot", "css", "app.css");
        Assert.Contains("position: fixed; top: 73px; bottom: 0; left: 0; width: 208px;", css);
        // L'aperçu d'un import de comptes est dans la fenêtre (pas caché derrière elle)
        var comptes = Page("Comptes");
        Assert.True(comptes.IndexOf("id=\"apercu-import\"", StringComparison.Ordinal) > comptes.IndexOf("<FenetreFiche", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Adresse_email_d_un_tableau_coupee_seulement_avant_l_arobase()
    {
        var html = await Rendre<TableauEcran>(new()
        {
            [nameof(TableauEcran.Table)] = new TableEcran(["identifiant", "email_masque"], [["a.b", "m***@exemple.invalid"]], 1),
        });
        Assert.Matches(@"m\*\*\*<wbr\s*/?>@exemple\.invalid", html);
    }

    [Fact]
    public void Pages_reseaux_remplacent_les_phrases_negatives_sous_un_en_tete_vide_par_des_etats_vides()
    {
        // Les anciennes phrases (écrites SOUS un tableau dont l'en-tête restait affiché) ont disparu des pages
        string[] anciennes =
        [
            "Aucune plainte déposée ni confirmée contre votre officine.", "Aucun signalement depuis 90 jours dans vos réseaux.",
            "Aucun vote ouvert ni clos depuis 30 jours.", "Aucune demande ouverte ni close depuis 30 jours.",
            "L'officine n'est membre d'aucun réseau d'entraide", "Aucun réseau d'entraide public",
        ];
        var texte = string.Concat(new[] { "EntraideOfficine", "EntraideListe", "EntraideVotes", "ReseauxOfficine", "ReseauxTitulaire", "NomsRefuses", "ReferenceReferentiels" }.Select(Page));
        foreach (var phrase in anciennes) Assert.DoesNotContain(phrase, texte);
        // Chaque onglet d'entraide et de votes rend un état vide (ses propres étapes) quand sa liste est vide
        Assert.True(Regex.Matches(Page("EntraideVotes"), "<EtatVide ").Count >= 6);
        Assert.True(Regex.Matches(Page("EntraideOfficine"), "<EtatVide ").Count >= 2);
        Assert.Contains("<EtatVide ", Page("EntraideListe"));
    }

    // ------------------------------------------------------------------ 3. ligne d'étapes

    [Fact]
    public void Etapes_localisation_charte_reseaux_la_premiere_non_faite_est_la_courante()
    {
        var e = ParcoursEntree.Calculer(Officine, true, true, false, 0, "reseaux");
        Assert.Equal(["Localisation", "Charte à signer", "Choisir ses réseaux"], e.Select(x => x.Libelle));
        Assert.Equal([EtatEtape.Faite, EtatEtape.Courante, EtatEtape.AVenir], e.Select(x => x.Etat));
        Assert.Equal([1, 2, 3], e.Select(x => x.Numero));
        Assert.Null(e[0].Adresse);
        Assert.Equal($"mes-officines/{Officine}/charte", e[1].Adresse);
        Assert.Null(e[2].Adresse); // page courante : pas de lien vers soi-même

        var tout = ParcoursEntree.Calculer(Officine, true, true, true, 2, "charte");
        Assert.All(tout, x => Assert.Equal(EtatEtape.Faite, x.Etat));
        Assert.Equal("Réseaux (2 rejoints)", tout[2].Libelle);
        Assert.Null(tout[1].Adresse);
        Assert.Equal($"mes-officines/{Officine}/reseaux", tout[2].Adresse);
        Assert.Equal("Réseaux (1 rejoint)", ParcoursEntree.Calculer(Officine, true, true, true, 1, "charte")[2].Libelle);
    }

    [Fact]
    public void Etape_localisation_dit_ce_qui_manque_sur_le_poste()
    {
        var sansWilaya = ParcoursEntree.Calculer(Officine, false, false, true, 0, "reseaux");
        Assert.Equal("Localisation à renseigner sur le poste", sansWilaya[0].Libelle);
        Assert.Equal(EtatEtape.Courante, sansWilaya[0].Etat);
        var sansCommune = ParcoursEntree.Calculer(Officine, true, false, true, 0, "reseaux");
        Assert.Equal("Localisation (commune à renseigner sur le poste)", sansCommune[0].Libelle);
        Assert.Equal(EtatEtape.Faite, sansCommune[0].Etat);
        foreach (var x in sansWilaya.Concat(sansCommune).Where(x => x.Adresse is not null)) AdresseDuTitulaire(x.Adresse!);
    }

    [Fact]
    public void Etapes_lues_dans_les_lignes_des_reseaux_et_vides_si_l_ouverture_est_refusee()
    {
        var colonnes = new[] { "niveau", "indisponible", "adherent" };
        var table = new TableEcran(colonnes, [["national", null, true], ["wilaya", null, false], ["commune", "commune", false]], 3);
        var e = ParcoursEntree.Depuis(Officine, table, true, "reseaux");
        Assert.Equal("Localisation (commune à renseigner sur le poste)", e[0].Libelle);
        Assert.Equal("Réseaux (1 rejoint)", e[2].Libelle);
        Assert.Empty(ParcoursEntree.Depuis(Officine, TableEcran.Vide, true, "reseaux"));
    }

    [Fact]
    public async Task Ligne_d_etapes_rendue_avec_l_etape_courante_marquee()
    {
        var html = await Rendre<EtapesEntree>(new() { [nameof(EtapesEntree.Etapes)] = ParcoursEntree.Calculer(Officine, true, true, false, 0, "reseaux") });
        Assert.Contains("<li class=\"faite\"><span>✓ 1. Localisation</span></li>", html);
        Assert.Contains("class=\"courante\" aria-current=\"step\"", html);
        Assert.Contains($"<a href=\"mes-officines/{Officine}/charte\">2. Charte à signer</a>", html);
        Assert.Contains("a-venir", html);
    }

    [Fact]
    public void Pages_reseaux_et_charte_remplacent_la_phrase_d_alerte_par_la_ligne_d_etapes()
    {
        foreach (var page in new[] { "ReseauxOfficine", "CharteReseau" })
        {
            var texte = Page(page);
            Assert.Contains("<EtapesEntree Etapes=", texte);
            Assert.DoesNotContain("texte-urgent", texte);
            Assert.DoesNotContain("non signée pour cette officine ; aucune adhésion possible", texte);
        }
    }

    // ------------------------------------------------------------------ script 057 : lecture de la charte par parties

    [Fact]
    public void Charte_par_parties_formulaire_de_signature_seulement_a_la_derniere_partie()
    {
        var page = Page("CharteReseau");
        Assert.Contains("Depot.TitulaireCharteLireAsync", page);
        Assert.Contains("Partie précédente", page);
        Assert.Contains("Partie suivante", page);
        Assert.Contains("Signee is null && Partie == Parties", page);
        // La case, le code et le bouton sont dans ce seul bloc, après la navigation
        Assert.True(page.IndexOf("Signee is null && Partie == Parties", StringComparison.Ordinal) < page.IndexOf("name=\"lu\"", StringComparison.Ordinal));
        Assert.True(page.IndexOf("class=\"charte-parties\"", StringComparison.Ordinal) < page.IndexOf("name=\"lu\"", StringComparison.Ordinal));
        Assert.Single(Regex.Matches(page, "name=\"lu\""));
        Assert.DoesNotContain("<script", page);
        Assert.Contains("cloud_ecran_titulaire_charte_lire($1, $2, $3, $4)", Fichier("src", "Pharma.Cloud.Web", "Donnees", "DepotEcrans.cs"));
    }

    [Fact]
    public void Refus_de_lecture_ramene_a_la_bonne_partie_et_dit_pourquoi()
    {
        var actions = Fichier("src", "Pharma.Cloud.Web", "Points", "ActionsEcrans.cs");
        Assert.Contains("[\"reseau_charte_non_lue\"] = \"Lisez la charte jusqu'à la dernière partie avant de signer.\"", actions);
        Assert.Contains("[\"reseau_charte_lecture_trop_rapide\"]", actions);
        Assert.Contains("statut == \"charte_non_lue\" ? 1 : 99", actions);
        // Le temps restant (HH:mm) est dit par la page : « signature possible à partir de HH:mm »
        Assert.Contains("signature possible @(SignaturePossible is { } a ? $\"à partir de {a}\"", Page("CharteReseau"));
        Assert.True(Pharma.Cloud.Web.Points.Messages.Erreurs.ContainsKey("reseau_charte_non_lue") && Pharma.Cloud.Web.Points.Messages.Erreurs.ContainsKey("reseau_charte_lecture_trop_rapide"));
    }

    [Fact]
    public void Script_057_exige_la_lecture_complete_par_ce_compte_pour_cette_officine_et_le_temps_minimal()
    {
        var sql = Fichier("database", "migration", "cloud", "057_charte_lecture_obligatoire.sql");
        Assert.Contains("'charte_non_lue'", sql);
        Assert.Contains("'charte_lecture_trop_rapide'", sql);
        Assert.Contains("l.officine_id = p_officine AND l.version = v_version AND l.compte_id = v.compte_id", sql);
        Assert.Contains("lecture_minimale_secondes integer NOT NULL DEFAULT 120", sql);
        // Droit « reseaux » (055), lecture notée au journal, tables sans droit direct, adhésion et entraide : signature conforme
        Assert.Contains("'reseaux', 'reseau_charte_lecture'", sql);
        Assert.DoesNotContain("'ordres', 'reseau", sql);
        Assert.Contains("cloud_ecran_journaliser(v.compte_id, v.session_id, p_officine, 'reseau_charte_lecture'", sql);
        Assert.Contains("NOT cloud_charte_signature_conforme(p_officine, v_version)", sql);
        Assert.Contains("CREATE OR REPLACE FUNCTION cloud_entraide_charte_signee", sql);
        Assert.Contains("REVOKE ALL ON %I FROM pharma_cloud_ecrans", sql);
        Assert.Contains("tous réussis", Fichier("database", "migration", "cloud", "tests", "057_charte_lecture_obligatoire_tests.sql"));
    }

    // ------------------------------------------------------------------ 8. accessibilité (central)

    [Fact]
    public void Css_central_focus_ambre_de_3_px_cases_de_32_px_et_textes_d_aide_au_gris_fonce()
    {
        var css = Fichier("src", "Pharma.Cloud.Web", "wwwroot", "css", "app.css");
        Assert.Matches(@":focus-visible \{ outline: 3px solid var\(--focus\) !important; outline-offset: 2px !important; \}", css);
        // Jeton --focus (décision du titulaire du 2026-12-15, comme le poste) : ambre foncé en clair (contraste ≥ 3), ambre en sombre
        Assert.Contains("--focus: #B86408;", css);
        Assert.Equal(2, Regex.Matches(css, @"--ambre: #F0A040; --focus: #F0A040;").Count);
        // Style du poste repris (go du titulaire du 2026-12-15) : champs de saisie à 1,5 px décalé de 1 px, contour blanc sur l'en-tête vert
        Assert.Matches(@"select, textarea\):focus-visible \{\r?\n  outline-width: 1.5px !important; outline-offset: 1px !important; \}", css);
        Assert.Contains(".entete :focus-visible:not(.menu-panneau *) { outline-color: var(--sur-accent) !important; }", css);
        Assert.Matches(@"\.case \{ min-height: 32px; min-width: 32px;", css);
        Assert.Matches(@"::placeholder \{ color: var\(--texte-2\); opacity: 1; \}", css);
        // Les pages ne reprennent pas le gris inactif pour un texte d'aide
        foreach (var f in Directory.GetFiles(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants"), "*.razor", SearchOption.AllDirectories))
            Assert.DoesNotContain("texte-inactif", File.ReadAllText(f));
    }

    [Fact]
    public void Le_css_du_poste_n_est_pas_touche_par_cette_tache()
    {
        var poste = Fichier("src", "Pharma.Desktop", "wwwroot", "css", "app.css");
        Assert.DoesNotContain("Design du central", poste);
    }

    private static async Task<string> Rendre<T>(Dictionary<string, object?> parametres) where T : IComponent
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        await using var rendu = new HtmlRenderer(services, NullLoggerFactory.Instance);
        return await rendu.Dispatcher.InvokeAsync(async () =>
            System.Net.WebUtility.HtmlDecode((await rendu.RenderComponentAsync<T>(ParameterView.FromDictionary(parametres))).ToHtmlString()));
    }
}
