using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Scripts centraux 080 et 083, lot C3 : écrans de l'ÉDITEUR « Tracodex Qarib » (interrupteur coupé par défaut, officines et motifs, exclusions,
/// charte, jours fériés, envois, clés publiques, seuils) : accès réservé à l'éditeur, code de confirmation exigé, pagination, saisie gardée,
/// un message pour chaque statut de la base, chaque tuile mène à un écran réel.
/// </summary>
public class VitrineEcransTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static readonly string[] Ecrans =
        ["/vitrine", "/vitrine/officines", "/vitrine/exclusions", "/vitrine/chartes", "/vitrine/feries", "/vitrine/envois", "/vitrine/cles", "/vitrine/seuils", "/vitrine/diffusion", "/vitrine/mentions", "/vitrine/affiche"];

    private static readonly string[] Actions =
        ["/actions/vitrine/regler", "/actions/vitrine/seuils", "/actions/vitrine/diffusion", "/actions/vitrine/mentions", "/actions/vitrine/exclure", "/actions/vitrine/lever", "/actions/vitrine/ferie/ajouter", "/actions/vitrine/ferie/retirer"];

    private static string Racine(params string[] chemin) => Path.Combine([Depot.Racine(), .. chemin]);
    private static string Page(string nom) => File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Composants", "Pages", nom + ".razor"));
    private static string Sql(string script) => File.ReadAllText(Racine("database", "migration", "cloud", script));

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
    public void Chaque_page_vitrine_est_dans_la_liste_fermee_de_l_editeur_et_chaque_action_est_mappee()
    {
        var routes = Directory.GetFiles(Racine("src", "Pharma.Cloud.Web", "Composants", "Pages"), "Vitrine*.razor")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"@page ""([^""]+)""").Select(m => m.Groups[1].Value)).Order().ToList();
        Assert.Equal(Ecrans.Order(), routes);
        var posts = Regex.Matches(File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Points", "ActionsVitrine.cs")), @"MapPost\(""(/[^""]+)""").Select(m => "/actions" + m.Groups[1].Value).Order();
        Assert.Equal(Actions.Order(), posts);
        // Toute action est enregistrée par le groupe « /actions » (jeton anti-falsification et saisie gardée du groupe)
        Assert.Contains("ActionsVitrine.Mapper(g);", File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Points", "ActionsEcrans.cs")));
    }

    [Fact]
    public void Chaque_action_verifie_la_session_de_l_editeur_et_limite_le_debit_du_code()
    {
        var source = File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Points", "ActionsVitrine.cs"));
        Assert.Equal(Actions.Length, Regex.Matches(source, @"ctx\.Session\(\) is not \{ Editeur: true \}\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"\.RequireRateLimiting\(""code""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"codes\.EmpreinteAction\(ActionsCode\.Editeur, code\)").Count);   // seule l'empreinte du code part
    }

    [Fact]
    public void Menu_de_l_editeur_porte_tracodex_qarib_et_pas_celui_du_titulaire()
    {
        // Refonte du central (lot 2) : domaines de l'en-tête lus dans Donnees/Navigation.cs
        Assert.Contains(Pharma.Cloud.Web.Donnees.Navigation.Editeur, d => d.Adresse == "vitrine" && d.Libelle == "Tracodex Qarib");
        Assert.DoesNotContain(Pharma.Cloud.Web.Donnees.Navigation.Titulaire, d => d.Chemins.Any(c => c.StartsWith("vitrine", StringComparison.Ordinal)));
    }

    // ------------------------------------------------------------------ interrupteur coupé par défaut, trois conditions, code exigé

    [Fact]
    public void Interrupteur_coupe_par_defaut_et_ouverture_exigeant_r1_r4_r7_et_un_code()
    {
        Assert.Matches(@"active\s+boolean\s+NOT NULL DEFAULT false", Sql("080_vitrine_publique.sql"));
        var page = Page("Vitrine");
        // La page n'ouvre rien d'elle-même : « oui » seulement quand l'interrupteur est coupé, « non » quand il est ouvert
        Assert.Contains("value=\"@(Actif ? \"non\" : \"oui\")\"", page);
        foreach (var r in new[] { "r1", "r4", "r7" }) Assert.Matches($"name=\"{r}\" value=\"oui\" required", page);
        Assert.Contains("<ChampCode ", page);
        Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<AntiforgeryToken />").Count);
        // L'action ne lève la condition que si les trois cases sont cochées (la base revérifie)
        Assert.Contains("r1 == \"oui\" && r4 == \"oui\" && r7 == \"oui\"", File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Points", "ActionsVitrine.cs")));
    }

    [Fact]
    public void Chaque_statut_de_la_base_a_un_message_propre()
    {
        string Statuts(string script, string fonction)
        {
            var sql = Sql(script);
            var corps = sql[sql.IndexOf("FUNCTION " + fonction + "(", StringComparison.Ordinal)..];
            return Regex.Match(corps, @"r := CASE(.*?)END;", RegexOptions.Singleline).Groups[1].Value;
        }
        void Controler(string prefixe, string script, string fonction, params string[] attendus)
        {
            var statuts = Regex.Matches(Statuts(script, fonction), @"THEN '([a-z_]+)'").Select(m => m.Groups[1].Value).Distinct().ToList();
            foreach (var a in attendus) Assert.Contains(a, statuts);
            foreach (var s in statuts) Assert.NotNull(Messages.Erreur(prefixe + s));
            Assert.NotNull(Messages.Erreur(prefixe + "refuse"));
        }
        Controler("vitrine_", "080_vitrine_publique.sql", "cloud_ecran_vitrine_regler", "format", "inchange", "conditions");
        Controler("vitrine_", "080_vitrine_publique.sql", "cloud_ecran_vitrine_seuils", "format", "gardes", "silence", "inchange");
        Controler("vitrinediff_", "084_vitrine_diffusion.sql", "cloud_ecran_vitrine_diffusion_regler", "format", "adresse", "adresse_requise", "texte_fr", "texte_ar", "inchange");
        Controler("vitrinement_", "085_vitrine_mentions.sql", "cloud_ecran_vitrine_mentions_regler", "format", "editeur", "hebergeur", "droits", "courriel", "journal", "inchange");
        Controler("vitrineexcl_", "080_vitrine_publique.sql", "cloud_ecran_vitrine_exclure", "officine", "motif", "existe");
        Controler("vitrinelever_", "080_vitrine_publique.sql", "cloud_ecran_vitrine_lever", "aucune");
        Controler("vitrineferie_", "080_vitrine_publique.sql", "cloud_ecran_vitrine_ferie_ajouter", "jour", "libelle", "existe");
        Controler("vitrineferie_", "080_vitrine_publique.sql", "cloud_ecran_vitrine_ferie_retirer", "inconnu");
        foreach (var s in new[] { "vitrine_active", "vitrine_desactive", "vitrine_seuils", "vitrine_diffusion", "vitrine_mentions", "vitrine_exclue", "vitrine_levee", "vitrine_ferie_ajoute", "vitrine_ferie_retire" })
            Assert.NotNull(Messages.Reussite(s));
        // Statut inconnu : refus générique ; statut du code de confirmation : son propre message
        Assert.Equal("vitrine_refuse", ActionsVitrine.Cle("vitrine_", "imprevu"));
        Assert.Equal("faux", ActionsVitrine.Cle("vitrine_", "faux"));
        Assert.Equal("vitrineexcl_motif", ActionsVitrine.Cle("vitrineexcl_", "motif"));
        Assert.Equal("aucun", ActionsVitrine.Cle("vitrinelever_", "aucun"));
    }

    // ------------------------------------------------------------------ formulaires : jeton, code de confirmation, saisie gardée

    [Fact]
    public void Chaque_formulaire_a_son_jeton_son_code_et_une_saisie_gardee()
    {
        var attendus = new Dictionary<string, string[]>
        {
            ["Vitrine"] = ["vitrine-regler"], ["VitrineSeuils"] = ["vitrine-seuils"], ["VitrineDiffusion"] = ["vitrine-diffusion"], ["VitrineMentions"] = ["vitrine-mentions"], ["VitrineOfficines"] = ["vitrine-exclure", "vitrine-lever"],
            ["VitrineExclusions"] = ["vitrine-lever"], ["VitrineFeries"] = ["vitrine-ferie-ajouter", "vitrine-ferie-retirer"],
        };
        foreach (var (nom, formulaires) in attendus)
        {
            var page = Page(nom);
            var posts = Regex.Matches(page, "<form method=\"post\"").Count;
            Assert.Equal(posts, Regex.Matches(page, "<AntiforgeryToken />").Count);
            Assert.Equal(posts, Regex.Matches(page, "<ChampCode ").Count);          // code de confirmation dans chaque formulaire
            Assert.Equal(posts, Regex.Matches(page, "<SoumissionParDefaut />").Count);
            Assert.Equal(formulaires.Order(), Regex.Matches(page, "<ChampCode [^>]*Formulaire=\"([a-z-]+)\"").Select(m => m.Groups[1].Value).Order());
            Assert.Contains("Action=\"editeur\"", page);
            Assert.Contains("Saisie.OkAffiche(Ok)", page);
        }
        // Champs saisis relus du serveur après un refus (jamais le code ni un mot de passe)
        Assert.Contains("Saisie.Texte(\"vitrine-exclure\", \"motif\")", Page("VitrineOfficines"));
        Assert.Contains("Saisie.Texte(\"vitrine-seuils\", champ)", Page("VitrineSeuils"));
        Assert.Contains("Saisie.Texte(\"vitrine-diffusion\", champ)", Page("VitrineDiffusion"));
        Assert.Contains("Saisie.Choisi(\"vitrine-diffusion\", \"qr_ticket\", \"oui\")", Page("VitrineDiffusion"));
        Assert.Contains("Saisie.Texte(\"vitrine-mentions\", champ)", Page("VitrineMentions"));
        foreach (var champ in new[] { "jour", "fr", "ar", "en" }) Assert.Contains($"Saisie.Texte(\"vitrine-ferie-ajouter\", \"{champ}\")", Page("VitrineFeries"));
        foreach (var r in new[] { "r1", "r4", "r7" }) Assert.Contains($"Saisie.Choisi(\"vitrine-regler\", \"{r}\", \"oui\")", Page("Vitrine"));
    }

    private static (DefaultHttpContext Ctx, SaisiesGardees Saisies) Requete(long session, params (string Nom, string Valeur)[] formulaire)
    {
        var saisies = new SaisiesGardees(TimeProvider.System);
        var ctx = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton(saisies).BuildServiceProvider() };
        ctx.Items["ecrans-session"] = new SessionEcran(session, Guid.NewGuid(), "e.f", "E", "editeur", "ouverte", DateTime.UtcNow.AddHours(1), false);
        ctx.Request.Method = "POST";
        ctx.Request.ContentType = "application/x-www-form-urlencoded";
        ctx.Request.Form = new FormCollection(formulaire.ToDictionary(c => c.Nom, c => new Microsoft.Extensions.Primitives.StringValues(c.Valeur)));
        return (ctx, saisies);
    }

    [Fact]
    public async Task Apres_un_refus_la_saisie_est_gardee_sauf_le_code_et_l_adresse_ne_porte_que_la_reference()
    {
        var (ctx, saisies) = Requete(5, ("formulaire", "vitrine-ferie-ajouter"), ("jour", "2027-03-10"), ("fr", "Aïd el-Fitr"), ("ar", "عيد الفطر"), ("en", "Eid al-Fitr"), ("code", "123456"));
        var resultat = (IResult?)await ActionsEcrans.GarderSaisieAsync(Microsoft.AspNetCore.Http.EndpointFilterInvocationContext.Create(ctx),
            _ => ValueTask.FromResult<object?>(Results.Redirect("/vitrine/feries?erreur=vitrineferie_libelle")));
        var url = Assert.IsType<RedirectHttpResult>(resultat).Url;
        Assert.Matches(@"^/vitrine/feries\?erreur=vitrineferie_libelle&s=[0-9a-f]{32}$", url);
        Assert.DoesNotContain("Fitr", url);
        Assert.DoesNotContain("123456", url);
        var lue = saisies.Lire(Regex.Match(url, "s=([0-9a-f]{32})").Groups[1].Value, 5, "/vitrine/feries");
        Assert.Equal("Aïd el-Fitr", lue.Texte("vitrine-ferie-ajouter", "fr"));
        Assert.Equal("عيد الفطر", lue.Texte("vitrine-ferie-ajouter", "ar"));
        Assert.Equal("2027-03-10", lue.Texte("vitrine-ferie-ajouter", "jour"));
        Assert.Null(lue.Texte("vitrine-ferie-ajouter", "code"));
    }

    [Fact]
    public async Task Refus_d_une_exclusion_garde_le_motif_et_rouvre_la_meme_fenetre()
    {
        var (ctx, saisies) = Requete(5, ("formulaire", "vitrine-exclure"), ("officine", Guid.NewGuid().ToString()), ("motif", "Informations fausses"), ("code", "000000"));
        var url = Assert.IsType<RedirectHttpResult>((IResult?)await ActionsEcrans.GarderSaisieAsync(Microsoft.AspNetCore.Http.EndpointFilterInvocationContext.Create(ctx),
            _ => ValueTask.FromResult<object?>(Results.Redirect("/vitrine/officines?wilaya=&nom=&motif=&page=1&erreur=faux&exclure=x&fenetre=exclure")))).Url;
        var lue = saisies.Lire(Regex.Match(url, "s=([0-9a-f]{32})").Groups[1].Value, 5, "/vitrine/officines");
        Assert.Equal("Informations fausses", lue.Texte("vitrine-exclure", "motif"));
        Assert.Null(lue.Texte("vitrine-exclure", "code"));
        Assert.DoesNotContain("Informations", url);
    }

    [Fact]
    public void Retour_apres_une_action_retire_les_parametres_de_fenetre_et_d_etat()
    {
        var id = Guid.NewGuid();
        Assert.Equal("/vitrine/officines?wilaya=16&nom=&motif=&page=2",
            RetourEcran.Origine($"/vitrine/officines?wilaya=16&nom=&motif=&page=2&exclure={id}&fenetre=exclure&erreur=faux&s=abc", "/vitrine/officines", "/vitrine/officines?page=1"));
        Assert.Equal("/vitrine/officines?page=1", RetourEcran.Origine("//autre.example/vitrine/officines?x=1", "/vitrine/officines", "/vitrine/officines?page=1"));
        Assert.Equal("/vitrine/feries?annee=2027&page=1", RetourEcran.Origine("/vitrine/feries?annee=2027&page=1&retirer=2027-03-10&fenetre=retirer", "/vitrine/feries", "/vitrine/feries?page=1"));
    }

    // ------------------------------------------------------------------ pagination et filtres

    [Fact]
    public void Listes_paginees_et_filtrees_sans_liste_deroulante_hors_valeurs_bornees()
    {
        foreach (var nom in new[] { "VitrineOfficines", "VitrineExclusions", "VitrineFeries", "VitrineEnvois" })
        {
            var page = Page(nom);
            Assert.Contains("<PaginationEcran Page=\"@PageCourante\"", page);
            Assert.Contains("Math.Clamp(Numero ?? 1, 1, 10_000)", page);   // même borne que la base (page 1 à 10 000)
            Assert.Contains("class=\"tableau-cadre\"", page);               // seul le tableau défile
        }
        // Filtres : liste de motifs (10 valeurs bornées) et, depuis le script central 090 (2026-12-04), liste des wilayas « 16 · Alger »
        // (69 valeurs bornées du Journal officiel ; saisie du code en secours si le référentiel n'est pas lu) ; le nom reste un champ de saisie
        var officines = Page("VitrineOfficines");
        Assert.Equal(2, Regex.Matches(officines, "<select ").Count);
        Assert.Contains("<select id=\"wilaya\" name=\"wilaya\">", officines);
        Assert.Contains("@codeWilaya · @nomWilaya", officines);
        Assert.Contains("name=\"nom\"", officines);
        Assert.DoesNotContain("<select", Page("VitrineExclusions") + Page("VitrineFeries") + Page("VitrineSeuils"));
        // Script central 089 : envois filtrés par résultat du dernier essai (quatre valeurs bornées), la période en champs de date
        Assert.Single(Regex.Matches(Page("VitrineEnvois"), "<select "));
        // Tailles de page de l'écran dans les bornes de la base (10 à 100)
        foreach (var nom in new[] { "VitrineOfficines", "VitrineExclusions", "VitrineFeries" })
            Assert.Matches(@"const int Taille = (1\d|[2-9]\d|100);", Page(nom));
        foreach (var f in new[] { "cloud_ecran_vitrine_officines", "cloud_ecran_vitrine_feries", "cloud_ecran_vitrine_envois" })
            Assert.Matches(@"FUNCTION " + f + @"\(.*?least\(greatest\(coalesce\(p_taille, 20\), 10\), 100\)", Sql("080_vitrine_publique.sql").Replace("\r", "").Replace("\n", " "));
        Assert.Matches(@"least\(greatest\(coalesce\(p_taille, 20\), 10\), 100\)", Sql("083_vitrine_ecrans_exclusions_cles.sql"));
    }

    // ------------------------------------------------------------------ tuiles : chacune mène à un écran réel de l'éditeur

    [Fact]
    public void Chaque_tuile_de_l_accueil_a_un_lien_vers_un_ecran_permis_a_l_editeur_seulement()
    {
        var page = Page("Vitrine");
        var tuiles = Regex.Matches(page, @"<TuileTableau\b.*?/>", RegexOptions.Singleline).Select(m => m.Value).ToList();
        Assert.Equal(13, tuiles.Count);   // dont la tuile « Publication » (alerte de publication, script 088)
        Assert.All(tuiles, t => Assert.Contains("Lien=\"@(new LienTuile(", t));
        var routes = Directory.GetFiles(Racine("src", "Pharma.Cloud.Web", "Composants", "Pages"), "*.razor")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"@page ""([^""]+)""").Select(m => m.Groups[1].Value))
            .Select(r => new Regex("^" + Regex.Escape(r) + "$", RegexOptions.IgnoreCase)).ToList();
        foreach (Match m in Regex.Matches(page, @"new LienTuile\(""([^""]+)"", ""([^""]+)""\)"))
        {
            var chemin = "/" + m.Groups[1].Value.Split('?', '#')[0];
            Assert.Contains(routes, r => r.IsMatch(chemin));
            Assert.Null(ControleAcces.Redirection(chemin, S("editeur")));
            // Le tableau de garde (« gardes ») est aussi celui du titulaire responsable de zone ; les écrans de Tracodex Qarib sont refusés au titulaire
            if (chemin != "/gardes") Assert.Equal("/acces-refuse", ControleAcces.Redirection(chemin, S("titulaire")));
            Assert.False(string.IsNullOrWhiteSpace(m.Groups[2].Value));
        }
        // Les écrans de détail reviennent à l'accueil par le fil d'Ariane (refonte du central, lot 2 : plus de bouton « Tracodex Qarib »)
        foreach (var ecran in new[] { "officines", "exclusions", "chartes", "feries", "envois", "cles", "seuils", "diffusion", "mentions" })
            Assert.Equal("vitrine", Pharma.Cloud.Web.Donnees.Navigation.FilEditeur("vitrine/" + ecran)[0].Adresse);
    }

    // ------------------------------------------------------------------ libellés et règles pures

    [Fact]
    public void Motifs_de_l_ecran_identiques_a_ceux_de_la_base()
    {
        var sql = Sql("080_vitrine_publique.sql");
        var liste = Regex.Match(sql, @"v_motif NOT IN \(([^)]*)\)").Groups[1].Value;
        var base_ = Regex.Matches(liste, "'([a-z_]+)'").Select(m => m.Groups[1].Value).Order().ToList();
        Assert.Equal(base_, VitrineLibelles.Motifs.Select(m => m.Cle).Order());
        foreach (var (cle, libelle) in VitrineLibelles.Motifs)
        {
            Assert.True(VitrineLibelles.MotifConnu(cle));
            Assert.Equal(libelle, VitrineLibelles.LibelleMotif(cle));
            Assert.Contains(VitrineLibelles.ClassePastille(cle), new[] { "ok", "attention", "urgent" });
        }
        Assert.False(VitrineLibelles.MotifConnu("n'importe quoi"));
        Assert.False(VitrineLibelles.MotifConnu(null));
        Assert.Equal("ok", VitrineLibelles.ClassePastille("publiee"));
        Assert.Equal("urgent", VitrineLibelles.ClassePastille("exclue"));
    }

    [Theory]
    [InlineData("applique", "Appliqué")]
    [InlineData("deja_recu", "Déjà reçu")]
    [InlineData("refuse", "Refusé par la vitrine")]
    [InlineData("echec", "Échec (vitrine injoignable)")]
    [InlineData(null, "—")]
    public void Resultat_d_un_envoi_en_clair(string? cle, string attendu) => Assert.Equal(attendu, VitrineLibelles.LibelleResultat(cle));

    [Fact]
    public void Resultats_d_envoi_identiques_a_ceux_de_la_base()
    {
        var sql = Sql("080_vitrine_publique.sql");
        var liste = Regex.Match(sql, @"resultat\s+text\s+NOT NULL CONSTRAINT ck_vitrine_essai_resultat CHECK \(resultat IN \(([^)]*)\)").Groups[1].Value;
        foreach (Match m in Regex.Matches(liste, "'([a-z_]+)'")) Assert.NotEqual(m.Groups[1].Value, VitrineLibelles.LibelleResultat(m.Groups[1].Value));
    }

    [Theory]
    [InlineData("active", "active")]
    [InlineData("levee", "levee")]
    [InlineData("toutes", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Filtre_d_etat_des_exclusions_en_liste_fermee(string? etat, string? attendu) => Assert.Equal(attendu, VitrineLibelles.EtatExclusion(etat));

    [Theory]
    [InlineData("2027-03-10", 2027, 3, 10)]
    [InlineData(" 2026-12-31 ", 2026, 12, 31)]
    public void Jour_saisi_lu_en_aaaa_mm_jj(string texte, int a, int m, int j) => Assert.Equal(new DateOnly(a, m, j), VitrineLibelles.Jour(texte));

    [Theory]
    [InlineData("10/03/2027")]
    [InlineData("2027-13-01")]
    [InlineData("")]
    [InlineData(null)]
    public void Jour_illisible_refuse_par_la_base_avec_le_statut_jour(string? texte) => Assert.Null(VitrineLibelles.Jour(texte));

    [Theory]
    [InlineData("6", 6)]
    [InlineData(" 48 ", 48)]
    [InlineData("-1", null)]
    [InlineData("1e2", null)]
    [InlineData("six", null)]
    [InlineData("", null)]
    public void Entier_saisi_chiffres_seuls(string texte, int? attendu) => Assert.Equal(attendu, VitrineLibelles.Entier(texte));

    [Fact]
    public void Annee_des_jours_feries_bornee()
    {
        Assert.Null(VitrineLibelles.Annee(1999));
        Assert.Null(VitrineLibelles.Annee(2101));
        Assert.Null(VitrineLibelles.Annee(null));
        Assert.Equal(2027, VitrineLibelles.Annee(2027));
    }

    [Fact]
    public void Cle_publique_abregee_pour_le_tableau_et_entiere_en_infobulle()
    {
        var cle = "MFkwEwYHKoZIzj0CAQYIKoZIzj0DAQcDQgAEjHNSRMr1QLHDOGZMY3EWcCgEkyghMP1YiaLdgCK5OVgZLnCo0CGBdHBU7MTd20DcGRHGc4lx78kkuYB4qPjNxQ==";
        var courte = VitrineLibelles.CleAbregee(cle);
        Assert.StartsWith("MFkwEwYHKoZI", courte);
        Assert.EndsWith("qPjNxQ==", courte);
        Assert.True(courte.Length < cle.Length);
        Assert.Equal("court", VitrineLibelles.CleAbregee("court"));
        Assert.Contains("title=\"@Table.Valeur(l, \"cle_publique\")\"", Page("VitrineCles"));
    }

    // ------------------------------------------------------------------ base : lecture seule des écrans, rôle des écrans seulement

    [Fact]
    public void Depot_n_appelle_que_des_fonctions_vitrine_de_l_editeur_dont_les_droits_sont_au_role_des_ecrans()
    {
        var depot = File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Donnees", "DepotEcrans.cs"));
        var appels = Regex.Matches(depot, @"cloud_ecran_vitrine_[a-z_]+").Select(m => m.Value).Distinct().Order().ToList();
        Assert.Equal(19, appels.Count);   // la publication d'une version de charte n'est pas encore proposée à l'écran ; 2 fonctions de la diffusion (script 084), 2 des mentions légales (script 085) et l'alerte de publication (script 088)
        var sql = Sql("080_vitrine_publique.sql") + Sql("083_vitrine_ecrans_exclusions_cles.sql") + Sql("084_vitrine_diffusion.sql") + Sql("085_vitrine_mentions.sql") + Sql("088_vitrine_alerte_cle_secours.sql") + Sql("089_filtres_listes_ecrans.sql");
        foreach (var f in appels)
        {
            Assert.Matches(@"FUNCTION " + f + @"\(", sql);
            Assert.Matches(@"GRANT EXECUTE ON FUNCTION [^;]*" + f + @"\([^;]* TO pharma_cloud_ecrans;", sql);
            Assert.DoesNotMatch(@"GRANT EXECUTE ON FUNCTION [^;]*" + f + @"\([^;]* TO pharma_cloud_api;", sql);
        }
        // Aucun appel de fonction cloud_vitrine_* (API centrale) ni de table directe depuis les écrans
        Assert.DoesNotContain("cloud_vitrine_", depot);
        Assert.DoesNotMatch(@"FROM vitrine_", depot);
    }

    [Fact]
    public void Script_083_en_lecture_seule_reserve_a_l_editeur_avec_son_retour()
    {
        var sql = Sql("083_vitrine_ecrans_exclusions_cles.sql");
        Assert.Equal(2, Regex.Matches(sql, @"CREATE OR REPLACE FUNCTION").Count);
        Assert.Equal(2, Regex.Matches(sql, @"SELECT \* INTO v FROM cloud_ecran_editeur\(p_empreinte_jeton\);").Count);   // session de l'éditeur exigée
        Assert.DoesNotMatch(@"\b(INSERT|UPDATE|DELETE)\b", Regex.Replace(sql, @"--[^\n]*", ""));
        Assert.Contains("REVOKE ALL ON FUNCTION cloud_ecran_vitrine_exclusions(text, text, int, int), cloud_ecran_vitrine_cles(text) FROM PUBLIC;", sql);
        Assert.Contains("SECURITY DEFINER SET search_path = public, pg_temp", sql);
        Assert.True(File.Exists(Racine("database", "migration", "cloud", "retour", "083_vitrine_ecrans_exclusions_cles_retour.sql")));
        Assert.True(File.Exists(Racine("database", "migration", "cloud", "tests", "083_vitrine_ecrans_exclusions_cles_tests.sql")));
        // Le script ne touche pas à la clé privée : jamais en base
        Assert.DoesNotContain("cle_privee", Regex.Replace(sql, @"--[^\n]*", "").ToLowerInvariant());
    }

    [Fact]
    public void Script_084_diffusion_reserve_a_l_editeur_option_coupee_par_defaut_et_poste_par_le_certificat()
    {
        var sql = Sql("084_vitrine_diffusion.sql");
        Assert.Matches(@"qr_ticket\s+boolean\s+NOT NULL DEFAULT false", sql);                                  // option coupée par défaut
        Assert.Equal(2, Regex.Matches(sql, @"SELECT \* INTO v FROM cloud_ecran_editeur\(p_empreinte_jeton\);").Count);   // lecture et réglage : éditeur seulement
        Assert.Contains("cloud_reseau_exiger_certificat(p_certificat)", sql);                                    // poste : certificat de l'officine
        Assert.Contains("GRANT EXECUTE ON FUNCTION cloud_poste_vitrine_diffusion(text) TO pharma_cloud_api;", sql);
        Assert.DoesNotMatch(@"GRANT EXECUTE ON FUNCTION [^;]*cloud_poste_vitrine_diffusion[^;]* TO pharma_cloud_ecrans;", sql);   // le poste seul lit par certificat
        // L'identifiant public n'est rendu que pour une officine publiée
        Assert.Contains("CASE WHEN v_reg.active AND v_motif = 'ok' THEN v_id END", sql);
        // Contrôles de forme avant le code de confirmation
        Assert.True(sql.IndexOf("'inchange'", StringComparison.Ordinal) < sql.IndexOf("cloud_ecran_controler_code", StringComparison.Ordinal));
        Assert.True(File.Exists(Racine("database", "migration", "cloud", "retour", "084_vitrine_diffusion_retour.sql")));
        Assert.True(File.Exists(Racine("database", "migration", "cloud", "tests", "084_vitrine_diffusion_tests.sql")));
    }

    [Fact]
    public void Script_085_mentions_reserve_a_l_editeur_sans_aucune_valeur_posee_avec_son_retour()
    {
        var sql = Sql("085_vitrine_mentions.sql");
        var code = Regex.Replace(sql, @"--[^\n]*", "");
        Assert.Equal(2, Regex.Matches(code, @"SELECT \* INTO v FROM cloud_ecran_editeur\(p_empreinte_jeton\);").Count);   // lecture et réglage : éditeur seulement
        Assert.Contains("GRANT EXECUTE ON FUNCTION cloud_ecran_vitrine_mentions(text), cloud_ecran_vitrine_mentions_regler(text, jsonb, text) TO pharma_cloud_ecrans;", sql);
        Assert.DoesNotMatch(@"GRANT EXECUTE ON FUNCTION [^;]*cloud_ecran_vitrine_mentions[^;]* TO pharma_cloud_api;", sql);
        // Aucune donnée fictive dans un script de mise en production : une seule insertion, celle de la ligne vide
        Assert.Single(Regex.Matches(code, @"\bINSERT INTO\b"));
        Assert.Contains("INSERT INTO vitrine_mentions (id) VALUES (1) ON CONFLICT (id) DO NOTHING;", code);
        Assert.DoesNotContain("fictif", code, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("exemple", code, StringComparison.OrdinalIgnoreCase);
        // Contrôles de forme avant le code de confirmation
        var regler = code[code.IndexOf("FUNCTION cloud_ecran_vitrine_mentions_regler", StringComparison.Ordinal)..];
        Assert.True(regler.IndexOf("'inchange'", StringComparison.Ordinal) < regler.IndexOf("cloud_ecran_controler_code", StringComparison.Ordinal));
        // Valeurs jamais écrites au journal : seulement un nombre de champs
        Assert.Contains("champs renseignés sur 14", code);
        Assert.True(File.Exists(Racine("database", "migration", "cloud", "retour", "085_vitrine_mentions_retour.sql")));
        Assert.True(File.Exists(Racine("database", "migration", "cloud", "tests", "085_vitrine_mentions_tests.sql")));
    }

    [Fact]
    public void Mentions_du_central_formulaire_a_clefs_fermees_et_tuile_sur_l_accueil_qarib()
    {
        var page = Page("VitrineMentions");
        Assert.DoesNotContain("style=\"", page);                      // CSP : style-src 'self'
        foreach (var champ in DepotEcrans.ChampsMentions) Assert.Contains($"name=\"{champ}\"", page);
        Assert.Equal(DepotEcrans.ChampsMentions.Count, Regex.Matches(page, @"<input id=""[a-z_]+"" name=""[a-z_]+""").Count);   // aucun champ en dehors de la liste fermée
        Assert.Contains("vitrine/mentions", Page("Vitrine"));
        Assert.Contains("\"/vitrine/mentions\"", File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Securite", "SessionsEcrans.cs")));
        Assert.Contains("\"/actions/vitrine/mentions\"", File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Securite", "SessionsEcrans.cs")));
        Assert.Contains("ActionsCode.Editeur", File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Points", "ActionsVitrine.cs")));
    }

    [Fact]
    public void Affiche_du_central_sans_script_en_ligne_ni_style_en_ligne_et_bouton_imprimer_par_ecrans_js()
    {
        var page = Page("VitrineAffiche");
        Assert.DoesNotContain("style=\"", page);                       // CSP : style-src 'self'
        Assert.DoesNotContain("onclick", page, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("data-imprimer", page);
        Assert.Contains("[data-imprimer]", File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "wwwroot", "js", "ecrans.js")));
        Assert.Contains("AdresseQarib.Valide", page);                    // adresse revérifiée avant de fabriquer le code
        Assert.Contains("Trouvez une pharmacie ouverte ou de garde près de chez vous — gratuit, sans compte", page);
        Assert.Contains("@media print", File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "wwwroot", "css", "app.css")));
    }

    [Fact]
    public void Pages_du_lot_dans_les_deux_solutions()
    {
        foreach (var sln in new[] { "PharmaOfficine.sln", "PharmaOfficine.slnx" })
            foreach (var f in new[] { "083_vitrine_ecrans_exclusions_cles.sql", "083_vitrine_ecrans_exclusions_cles_retour.sql", "083_vitrine_ecrans_exclusions_cles_tests.sql",
                "084_vitrine_diffusion.sql", "084_vitrine_diffusion_retour.sql", "084_vitrine_diffusion_tests.sql",
                "085_vitrine_mentions.sql", "085_vitrine_mentions_retour.sql", "085_vitrine_mentions_tests.sql" })
                Assert.Contains(f, File.ReadAllText(Racine(sln)));
    }
}
