using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.Web;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Primitives;
using Pharma.Cloud.Web.Composants.Partages;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Propositions de design n° 5 et 6 (2026-11-29) et revue I7 : saisie gardée côté serveur après un refus ou « Envoyer un code »
/// (réaffichage, jamais de code ni de mot de passe, jamais de texte dans l'adresse), bouton « Envoyer un code » à côté du champ,
/// menu « Plus » en HTML seul.
/// </summary>
public class SaisieGardeeEcransTests
{
    private static readonly Guid Officine = Guid.Parse("5b0c2f4e-1d2a-4c3b-9e8f-0a1b2c3d4e5f");
    private static readonly string Page = $"/mes-officines/{Officine}/entraide";
    private static SessionEcran Session(long id) => new(id, Guid.NewGuid(), "a.b", "A", "titulaire", "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Fichier(params string[] chemin) => File.ReadAllText(Path.Combine([Depot.Racine(), .. chemin]));
    // Balisage de la page, et sa logique quand elle est dans un fichier à part (EntraideVotes.razor.cs, refonte du central)
    private static string Pages(string nom) => Fichier("src", "Pharma.Cloud.Web", "Composants", "Pages", nom + ".razor")
        + (File.Exists(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants", "Pages", nom + ".razor.cs")) ? Fichier("src", "Pharma.Cloud.Web", "Composants", "Pages", nom + ".razor.cs") : "");

    private sealed class HorlogeFixe(DateTimeOffset debut) : TimeProvider
    {
        public DateTimeOffset Maintenant { get; set; } = debut;
        public override DateTimeOffset GetUtcNow() => Maintenant;
    }

    private static HorlogeFixe Horloge() => new(new DateTimeOffset(2026, 11, 29, 12, 0, 0, TimeSpan.Zero));

    private static Dictionary<string, StringValues> Champs(params (string Nom, string Valeur)[] valeurs) =>
        valeurs.GroupBy(v => v.Nom).ToDictionary(g => g.Key, g => new StringValues(g.Select(v => v.Valeur).ToArray()));

    // ------------------------------------------------------------------ service SaisiesGardees

    [Fact]
    public void Saisie_gardee_est_reaffichee_pour_le_formulaire_la_session_et_la_page_qui_l_ont_envoyee()
    {
        var saisies = new SaisiesGardees(Horloge());
        var reference = saisies.Garder(1, Page, "entraide-creer", Champs(("intitule", "Entraide Alger Centre"), ("visibilite", "prive"), ("faits", "a"), ("faits", "b")));

        Assert.NotNull(reference);
        Assert.Matches("^[0-9a-f]{32}$", reference);
        var lue = saisies.Lire(reference, 1, Page);
        Assert.Equal("Entraide Alger Centre", lue.Texte("entraide-creer", "intitule"));
        Assert.True(lue.Choisi("entraide-creer", "visibilite", "prive"));
        Assert.False(lue.Choisi("entraide-creer", "visibilite", "public"));
        Assert.True(lue.Choisi("entraide-creer", "faits", "a") && lue.Choisi("entraide-creer", "faits", "b"));
        // Une référence peut être relue (rechargement de la page) tant qu'elle n'a pas expiré
        Assert.Equal("Entraide Alger Centre", saisies.Lire(reference, 1, Page.ToUpperInvariant()).Texte("entraide-creer", "intitule"));
    }

    [Fact]
    public void Saisie_d_un_formulaire_n_est_jamais_rendue_a_un_autre_formulaire_une_autre_session_ou_une_autre_page()
    {
        var saisies = new SaisiesGardees(Horloge());
        var reference = saisies.Garder(1, Page, "entraide-creer", Champs(("intitule", "Mon réseau")))!;

        Assert.Null(saisies.Lire(reference, 1, Page).Texte("entraide-rejoindre", "intitule"));
        Assert.Same(SaisieLue.Aucune, saisies.Lire(reference, 2, Page));
        Assert.Same(SaisieLue.Aucune, saisies.Lire(reference, 1, $"/mes-officines/{Officine}/reseaux"));
        Assert.Same(SaisieLue.Aucune, saisies.Lire(null, 1, Page));
        Assert.Same(SaisieLue.Aucune, saisies.Lire("0123", 1, Page));
        Assert.Same(SaisieLue.Aucune, saisies.Lire(new string('0', 32), 1, Page));
    }

    [Fact]
    public void Saisie_gardee_dix_minutes_seulement()
    {
        var horloge = Horloge();
        var saisies = new SaisiesGardees(horloge);
        var reference = saisies.Garder(1, Page, "entraide-creer", Champs(("intitule", "Mon réseau")))!;

        horloge.Maintenant = horloge.Maintenant.AddMinutes(9);
        Assert.Equal("Mon réseau", saisies.Lire(reference, 1, Page).Texte("entraide-creer", "intitule"));
        horloge.Maintenant = horloge.Maintenant.AddMinutes(2);
        Assert.Same(SaisieLue.Aucune, saisies.Lire(reference, 1, Page));
    }

    [Theory]
    [InlineData("code")]
    [InlineData("Code")]
    [InlineData("code_import")]
    [InlineData("mot_de_passe")]
    [InlineData("motDePasse_mot_de_passe")]
    [InlineData("password")]
    [InlineData("actuel")]
    [InlineData("nouveau")]
    [InlineData("confirmation")]
    [InlineData("invitation")]
    [InlineData("retour")]
    [InlineData("formulaire")]
    [InlineData("__RequestVerificationToken")]
    public void Jamais_gardes_codes_mots_de_passe_invitation_et_champs_techniques(string nom)
    {
        Assert.False(SaisiesGardees.Gardable(nom));
        var saisies = new SaisiesGardees(Horloge());

        // Seul champ envoyé : rien à garder
        Assert.Null(saisies.Garder(1, Page, "entraide-creer", Champs((nom, "123456"))));
        // Avec un champ ordinaire : le secret n'est jamais rendu
        var reference = saisies.Garder(1, Page, "entraide-creer", Champs((nom, "123456"), ("intitule", "Mon réseau")))!;
        var lue = saisies.Lire(reference, 1, Page);
        Assert.Null(lue.Texte("entraide-creer", nom));
        Assert.False(lue.Choisi("entraide-creer", nom, "123456"));
        Assert.Equal("Mon réseau", lue.Texte("entraide-creer", "intitule"));
    }

    [Theory]
    [InlineData("intitule")]
    [InlineData("valeur")]
    [InlineData("texte")]
    [InlineData("source")]
    [InlineData("libelle")]
    [InlineData("reseau")]
    [InlineData("faits")]
    public void Champs_ordinaires_des_formulaires_sont_gardables(string nom) => Assert.True(SaisiesGardees.Gardable(nom));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("Entraide")]
    [InlineData("a b")]
    [InlineData("a/b")]
    public void Formulaire_non_designe_ou_invalide_ne_garde_rien(string? formulaire) =>
        Assert.Null(new SaisiesGardees(Horloge()).Garder(1, Page, formulaire, Champs(("intitule", "x"))));

    [Fact]
    public void Un_exemplaire_par_formulaire_huit_au_plus_par_session_et_valeurs_bornees()
    {
        var saisies = new SaisiesGardees(Horloge());
        var premiere = saisies.Garder(1, Page, "entraide-creer", Champs(("intitule", "premier")))!;
        var seconde = saisies.Garder(1, Page, "entraide-creer", Champs(("intitule", "second")))!;
        Assert.Same(SaisieLue.Aucune, saisies.Lire(premiere, 1, Page));
        Assert.Equal("second", saisies.Lire(seconde, 1, Page).Texte("entraide-creer", "intitule"));

        var references = Enumerable.Range(0, 10).Select(i => saisies.Garder(1, Page, $"formulaire-{i}", Champs(("intitule", "x")))!).ToList();
        Assert.Equal(8, references.Count(r => !ReferenceEquals(saisies.Lire(r, 1, Page), SaisieLue.Aucune)));
        Assert.Same(SaisieLue.Aucune, saisies.Lire(references[0], 1, Page));
        Assert.NotSame(SaisieLue.Aucune, saisies.Lire(references[^1], 1, Page));

        var longue = saisies.Garder(2, Page, "vote-repondre", Champs(("valeur", new string('x', 5000))))!;
        Assert.Equal(1100, saisies.Lire(longue, 2, Page).Texte("vote-repondre", "valeur")!.Length);
    }

    [Fact]
    public void Reussite_oublie_la_saisie_du_formulaire()
    {
        var saisies = new SaisiesGardees(Horloge());
        var reference = saisies.Garder(1, Page, "entraide-creer", Champs(("intitule", "Mon réseau")))!;
        var autre = saisies.Garder(1, Page, "entraide-rejoindre", Champs(("niveau", "x")))!;

        saisies.Oublier(1, "entraide-creer");
        Assert.Same(SaisieLue.Aucune, saisies.Lire(reference, 1, Page));
        Assert.NotSame(SaisieLue.Aucune, saisies.Lire(autre, 1, Page));
    }

    [Fact]
    public void Indication_du_canal_gardee_avec_le_formulaire_qui_a_demande_le_code_et_message_de_haut_de_page_remplace()
    {
        var saisies = new SaisiesGardees(Horloge());
        var reference = saisies.Garder(1, Page, "charte", Champs(("lu", "oui")), "Code envoyé par e-mail à a•••@•••.dz, valable 5 minutes, usage unique.")!;
        var lue = saisies.Lire(reference, 1, Page);

        Assert.Equal("Code envoyé par e-mail à a•••@•••.dz, valable 5 minutes, usage unique.", lue.IndicationDe("charte"));
        Assert.Null(lue.IndicationDe("entraide-creer"));
        Assert.Null(lue.OkAffiche("code_envoye"));
        Assert.Equal("charte_signee", lue.OkAffiche("charte_signee"));
        Assert.Equal("code_envoye", SaisieLue.Aucune.OkAffiche("code_envoye"));
    }

    // ------------------------------------------------------------------ masque du canal

    [Theory]
    [InlineData("amine.b@pharmacie.dz", "a•••@•••.dz")]
    [InlineData("Karim@gmail.com", "k•••@•••.com")]
    [InlineData("x@serveur", "x•••@•••")]
    [InlineData("sans-arobase", "•••@•••")]
    [InlineData("@domaine.dz", "•••@•••")]
    [InlineData(null, "•••@•••")]
    public void Adresse_masquee_jamais_en_entier(string? adresse, string attendu)
    {
        var masque = MasqueContact.Email(adresse);
        Assert.Equal(attendu, masque);
        if (adresse is not null && adresse.IndexOf('@') is > 1 and var arobase) Assert.DoesNotContain(adresse[1..arobase], masque);
    }

    [Fact]
    public void Indication_dit_le_canal_reellement_parti_valable_5_minutes()
    {
        Assert.Equal("Code envoyé par e-mail à a•••@•••.dz, valable 5 minutes, usage unique.", MasqueContact.Indication(true, "amine@pharmacie.dz", false, null));
        Assert.Equal("Code envoyé par e-mail à a•••@•••.dz et par SMS au •••56, valable 5 minutes, usage unique.",
            MasqueContact.Indication(true, "amine@pharmacie.dz", true, "0555 12 34 56"));
        Assert.Equal("•••56", MasqueContact.Telephone("+213 555 12 34 56"));
        Assert.Null(MasqueContact.Indication(false, "amine@pharmacie.dz", false, "0555123456"));
    }

    // ------------------------------------------------------------------ filtre des actions (refus, « Envoyer un code », réussite)

    private static (DefaultHttpContext Ctx, SaisiesGardees Saisies) Requete(long session, params (string Nom, string Valeur)[] formulaire)
    {
        var saisies = new SaisiesGardees(Horloge());
        var ctx = new DefaultHttpContext { RequestServices = new ServiceCollection().AddSingleton(saisies).BuildServiceProvider() };
        ctx.Items["ecrans-session"] = Session(session);
        ctx.Request.Method = "POST";
        ctx.Request.ContentType = "application/x-www-form-urlencoded";
        ctx.Request.Form = new Microsoft.AspNetCore.Http.FormCollection(Champs(formulaire));
        return (ctx, saisies);
    }

    private static async Task<IResult?> Filtrer(DefaultHttpContext ctx, string redirection) =>
        (IResult?)await ActionsEcrans.GarderSaisieAsync(EndpointFilterInvocationContext.Create(ctx), _ => ValueTask.FromResult<object?>(Results.Redirect(redirection)));

    private static string Url(IResult? resultat) => Assert.IsType<RedirectHttpResult>(resultat).Url;

    [Fact]
    public async Task Refus_garde_la_saisie_et_ajoute_seulement_une_reference_a_l_adresse_jamais_le_texte()
    {
        var (ctx, saisies) = Requete(7, ("formulaire", "entraide-creer"), ("retour", "/x"), ("intitule", "Pharmacie Les Oliviers"), ("visibilite", "prive"),
            ("code", "123456"), ("__RequestVerificationToken", "jeton"));

        var url = Url(await Filtrer(ctx, $"/mes-officines/{Officine}/entraide?onglet=nouveau&erreur=entraide_intitule_indisponible"));

        Assert.Matches($@"^/mes-officines/{Officine}/entraide\?onglet=nouveau&erreur=entraide_intitule_indisponible&s=[0-9a-f]{{32}}$", url);
        Assert.DoesNotContain("Oliviers", url);
        Assert.DoesNotContain("123456", url);
        var reference = Regex.Match(url, "s=([0-9a-f]{32})").Groups[1].Value;
        var lue = saisies.Lire(reference, 7, $"/mes-officines/{Officine}/entraide");
        Assert.Equal("Pharmacie Les Oliviers", lue.Texte("entraide-creer", "intitule"));
        Assert.True(lue.Choisi("entraide-creer", "visibilite", "prive"));
        Assert.Null(lue.Texte("entraide-creer", "code"));
        Assert.Null(lue.Texte("entraide-creer", "__RequestVerificationToken"));
        // Une autre session ne la lit pas
        Assert.Same(SaisieLue.Aucune, saisies.Lire(reference, 8, $"/mes-officines/{Officine}/entraide"));
    }

    [Fact]
    public async Task Envoyer_un_code_garde_la_saisie_et_l_indication_masquee_pour_la_page_de_retour()
    {
        var (ctx, saisies) = Requete(7, ("formulaire", "vote-proposer"), ("retour", "/x"), ("valeur", "Nouveau nom"), ("texte", "Précision tapée"), ("code", ""));
        ctx.Items[ActionsEcrans.CleIndication] = MasqueContact.Indication(true, "amine@pharmacie.dz", false, null);

        var url = Url(await Filtrer(ctx, $"/mes-officines/{Officine}/entraide-votes?onglet=proposer&ok=code_envoye"));

        var reference = Regex.Match(url, "&s=([0-9a-f]{32})$").Groups[1].Value;
        Assert.NotEmpty(reference);
        Assert.DoesNotContain("Nouveau", url);
        var lue = saisies.Lire(reference, 7, $"/mes-officines/{Officine}/entraide-votes");
        Assert.Equal("Nouveau nom", lue.Texte("vote-proposer", "valeur"));
        Assert.Equal("Précision tapée", lue.Texte("vote-proposer", "texte"));
        Assert.StartsWith("Code envoyé par e-mail à a•••@•••.dz", lue.IndicationDe("vote-proposer"));
        Assert.DoesNotContain("amine", lue.Indication);
    }

    [Fact]
    public async Task Reussite_oublie_la_saisie_et_ne_change_pas_l_adresse()
    {
        var (ctx, saisies) = Requete(7, ("formulaire", "entraide-creer"), ("intitule", "Mon réseau"));
        var refus = Url(await Filtrer(ctx, $"/mes-officines/{Officine}/entraide?erreur=entraide_intitule_indisponible"));
        var reference = Regex.Match(refus, "s=([0-9a-f]{32})").Groups[1].Value;
        Assert.NotSame(SaisieLue.Aucune, saisies.Lire(reference, 7, Page));

        var reussite = $"/mes-officines/{Officine}/entraide?ok=entraide_cree";
        Assert.Equal(reussite, Url(await Filtrer(ctx, reussite)));
        Assert.Same(SaisieLue.Aucune, saisies.Lire(reference, 7, Page));
    }

    [Fact]
    public async Task Formulaire_sans_identifiant_ou_sans_champ_gardable_n_est_pas_garde()
    {
        // Connexion : mot de passe jamais gardé, formulaire non désigné
        var (connexion, saisiesConnexion) = Requete(7, ("identifiant", "a.b"), ("mot_de_passe", "Secret-12345"));
        Assert.Equal("/connexion?erreur=identifiants", Url(await Filtrer(connexion, "/connexion?erreur=identifiants")));
        Assert.Same(SaisieLue.Aucune, saisiesConnexion.Lire("0", 7, "/connexion"));

        // Formulaire désigné mais seulement des secrets : rien à garder
        var (secrets, _) = Requete(7, ("formulaire", "entraide-rejoindre"), ("invitation", "ABCD-EFGH-JKLM"), ("code", "123456"));
        Assert.Equal($"/mes-officines/{Officine}/entraide?erreur=entraide_invitation", Url(await Filtrer(secrets, $"/mes-officines/{Officine}/entraide?erreur=entraide_invitation")));

        // Sans session : rien
        var (sans, _) = Requete(7, ("formulaire", "entraide-creer"), ("intitule", "x"));
        sans.Items.Remove("ecrans-session");
        Assert.Equal($"{Page}?erreur=x", Url(await Filtrer(sans, $"{Page}?erreur=x")));
    }

    [Fact]
    public void Adresse_avec_saisie_remplace_l_ancienne_reference()
    {
        Assert.Equal("/p?onglet=nouveau&erreur=e&s=aaa", ActionsEcrans.AvecSaisie("/p?onglet=nouveau&erreur=e", "aaa"));
        Assert.Equal("/p?erreur=e&s=bbb", ActionsEcrans.AvecSaisie("/p?s=aaa&erreur=e", "bbb"));
        Assert.Equal("/p?s=ccc", ActionsEcrans.AvecSaisie("/p", "ccc"));
    }

    // ------------------------------------------------------------------ pages et composants

    private static async Task<string> Rendre<T>(Dictionary<string, object?> parametres) where T : IComponent
    {
        await using var services = new ServiceCollection().BuildServiceProvider();
        await using var rendu = new HtmlRenderer(services, NullLoggerFactory.Instance);
        return await rendu.Dispatcher.InvokeAsync(async () =>
            System.Net.WebUtility.HtmlDecode((await rendu.RenderComponentAsync<T>(ParameterView.FromDictionary(parametres))).ToHtmlString()));
    }

    [Fact]
    public async Task Fenetre_formulaire_affiche_l_erreur_du_refus_en_tete()
    {
        var html = await Rendre<FenetreFormulaire>(new()
        {
            ["Id"] = "t-decider", ["Titre"] = "Décider le dossier", ["Fermer"] = "/dossiers-reseau", ["Erreur"] = "code_faux",
            ["ChildContent"] = (RenderFragment)(b => b.AddMarkupContent(0, "<form id=\"f\"></form>"))
        });
        Assert.Contains("<div class=\"erreur\" role=\"alert\">Code incorrect. Vérifiez-le et recommencez.</div>", html);
        Assert.True(html.IndexOf("role=\"alert\"", StringComparison.Ordinal) < html.IndexOf("<form id=\"f\">", StringComparison.Ordinal));   // en tête

        // Sans erreur (ou clé inconnue : jamais un texte de l'adresse affiché) : aucun message
        foreach (var erreur in new[] { null, "texte libre <b>" })
            Assert.DoesNotContain("role=\"alert\"", await Rendre<FenetreFormulaire>(new()
            {
                ["Id"] = "t-decider", ["Titre"] = "Décider", ["Fermer"] = "/dossiers-reseau", ["Erreur"] = erreur
            }));
    }

    [Fact]
    public void Erreur_en_fenetre_seulement_pour_le_formulaire_dont_la_saisie_revient()
    {
        var saisie = new SaisieLue("dossier-decision", new Dictionary<string, string[]> { ["texte"] = ["Motif"] }, null);
        Assert.Equal("code_faux", FenetreFormulaire.ErreurDe(saisie, "dossier-decision", "code_faux"));
        Assert.Null(FenetreFormulaire.ErreurDe(saisie, "faute-decision", "code_faux"));     // autre formulaire : erreur en haut de la page
        Assert.Null(FenetreFormulaire.ErreurDe(SaisieLue.Aucune, "dossier-decision", "code_faux"));
        Assert.Null(FenetreFormulaire.ErreurDe(saisie, "dossier-decision", null));

        // Toutes les fenêtres de formulaire du central reçoivent l'erreur de leur propre formulaire
        foreach (var (page, formulaire) in new[]
        {
            ("DossiersReseau", "dossier-decision"), ("FautesReseau", "faute-decision"), ("Gardes", "gardes-import-rejeter"),
            ("EntraideVotes", "plainte-porter"), ("EntraideVotes", "faute-grave"), ("EntraideVotes", "vote-voter"), ("EntraideVotes", "vote-repondre")
        })
            Assert.Contains($"Erreur=\"@FenetreFormulaire.ErreurDe(Saisie, \"{formulaire}\", Erreur)\"", Pages(page));
        var usages = Directory.GetFiles(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants"), "*.razor", SearchOption.AllDirectories)
            .Sum(f => Regex.Matches(File.ReadAllText(f), "<FenetreFormulaire ").Count);
        // 7 d'origine + 5 de Tracodex Qarib (lot C3 : exclure, lever sur deux écrans, ajouter et retirer un jour férié) + 3 de « ordonnance et réservation » (lot C7 : charte, signalement, recours) + 1 (coupure avec motif)
        Assert.Equal(16, usages);
    }

    [Fact]
    public void Textes_longs_du_central_reellement_coupes_texte_entier_au_survol()
    {
        var css = Fichier("src", "Pharma.Cloud.Web", "wwwroot", "css", "app.css");
        Assert.Contains(".tableau.tableau-central td.texte-coupe > .coupe { display: block; max-width: 30ch; white-space: nowrap; overflow: hidden; text-overflow: ellipsis; }", css);
        foreach (var page in new[] { "DossiersReseau", "FautesReseau" })
        {
            var cellules = Regex.Matches(Pages(page), "<td class=\"texte-coupe\"(?<attr>[^>]*)>(?<contenu>.*?)</td>");
            Assert.Equal(2, cellules.Count);
            foreach (Match m in cellules)
            {
                Assert.Contains("title=", m.Groups["attr"].Value);
                Assert.Contains("class=\"coupe\"", m.Groups["contenu"].Value);
                Assert.DoesNotContain("<br", m.Groups["contenu"].Value);
            }
        }
    }

    [Fact]
    public async Task Champ_du_code_porte_son_bouton_envoyer_un_code_sans_valider_le_reste_du_formulaire()
    {
        var html = await Rendre<ChampCode>(new() { ["Id"] = "code-creer", ["Formulaire"] = "entraide-creer", ["Retour"] = "/mes-officines/x/entraide?onglet=nouveau" });

        Assert.Contains("name=\"code\"", html);
        Assert.Matches("<button[^>]*type=\"submit\"[^>]*formaction=\"actions/code-action\"[^>]*formnovalidate[^>]*>Envoyer un code</button>", html);
        Assert.Contains("name=\"formulaire\" value=\"entraide-creer\"", html);
        Assert.Contains("name=\"retour\" value=\"/mes-officines/x/entraide?onglet=nouveau\"", html);
        // Aucune indication de canal avant l'envoi, aucune valeur dans le champ du code
        Assert.DoesNotContain("role=\"status\"", html);
        Assert.DoesNotMatch("name=\"code\"[^>]*value=", html);
    }

    [Fact]
    public async Task Indication_masquee_sous_le_champ_seulement_pour_le_formulaire_qui_a_demande_le_code()
    {
        var saisies = new SaisiesGardees(Horloge());
        var lue = saisies.Lire(saisies.Garder(1, Page, "entraide-creer", Champs(("intitule", "x")), MasqueContact.Indication(true, "amine@pharmacie.dz", false, null)), 1, Page);

        var celuiQuiADemande = await Rendre<ChampCode>(new() { ["Id"] = "code-creer", ["Formulaire"] = "entraide-creer", ["Retour"] = "/r", ["Saisie"] = lue });
        Assert.Contains("role=\"status\"", celuiQuiADemande);
        Assert.Contains("Code envoyé par e-mail à a•••@•••.dz, valable 5 minutes, usage unique.", celuiQuiADemande);
        Assert.Contains("aria-describedby=\"code-creer-aide\"", celuiQuiADemande);
        Assert.DoesNotContain("amine", celuiQuiADemande);
        Assert.DoesNotMatch("name=\"code\"[^>]*value=", celuiQuiADemande);

        var autre = await Rendre<ChampCode>(new() { ["Id"] = "code-rejoindre", ["Formulaire"] = "entraide-rejoindre", ["Retour"] = "/r", ["Saisie"] = lue });
        Assert.DoesNotContain("role=\"status\"", autre);
    }

    [Fact]
    public async Task Menu_plus_en_html_seul_details_summary_sans_script()
    {
        var html = await Rendre<MenuPlus>(new()
        {
            ["ChildContent"] = (RenderFragment)(b => { b.OpenElement(0, "a"); b.AddAttribute(1, "href", "mes-officines/x/charte"); b.AddContent(2, "Charte"); b.CloseElement(); }),
        });

        Assert.Contains("<details class=\"menu-plus\">", html);
        Assert.Matches("<summary class=\"btn btn-contour\">Plus", html);
        Assert.Contains("<a href=\"mes-officines/x/charte\">Charte</a>", html);
        Assert.DoesNotContain("<script", html, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("onclick", html, StringComparison.OrdinalIgnoreCase);
        // Atteint au clavier : summary natif, jamais un tabindex négatif ni un menu masqué par display:none
        Assert.DoesNotContain("tabindex", html);
    }

    [Fact]
    public void Reglages_communs_entree_dans_le_code_envoie_la_proposition_jamais_une_demande_de_code()
    {
        // Revue : le premier bouton d'envoi était « Recevoir un code » ; Entrée redemandait un code et annulait le précédent
        var page = Pages("ReglagesCommuns");
        var defaut = page.IndexOf("<SoumissionParDefaut />", StringComparison.Ordinal);
        Assert.True(defaut >= 0 && defaut < page.IndexOf("formaction=\"actions/code-action\"", StringComparison.Ordinal));
    }

    [Fact]
    public void Formulaires_du_central_gardent_leur_saisie_sans_texte_dans_l_adresse_et_sans_bouton_de_code_en_haut()
    {
        var convertis = new[] { "CharteReseau", "ReseauxOfficine", "EntraideOfficine", "EntraideListe", "EntraideVotes", "ReferentielsOfficine", "NomsRefuses", "ReferenceReferentiels", "DossiersReseau", "FautesReseau" };
        foreach (var nom in convertis)
        {
            var page = Pages(nom);
            Assert.DoesNotContain("<DemandeCode", page);               // proposition 6 : le bouton du haut disparaît
            Assert.DoesNotContain("name=\"code\"", page);               // le champ du code vient de ChampCode (bouton « Envoyer un code » à côté)
            Assert.Contains("@inject SaisiesGardees Saisies", page);
            Assert.Contains("Saisies.Lire(Sref, Contexte)", page);
            Assert.Contains("[SupplyParameterFromQuery(Name = \"s\")]", page);
            Assert.Contains("Saisie.OkAffiche(Ok)", page);
            // Chaque formulaire commence par le bouton par défaut invisible : Entrée valide, elle n'envoie pas un code
            Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<SoumissionParDefaut />").Count);
            Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<ChampCode ").Count);
        }
        // Cas listés par la revue I7 : chaque champ de texte relit sa saisie
        Assert.Contains("Saisie.Texte(\"entraide-creer\", \"intitule\")", Pages("EntraideOfficine"));
        foreach (var champ in new[] { "valeur", "texte" }) Assert.Contains($"Saisie.Texte(\"vote-proposer\", \"{champ}\")", Pages("EntraideVotes"));
        Assert.Contains("Saisie.Texte(\"vote-repondre\", \"valeur\")", Pages("EntraideVotes"));
        Assert.Contains("Saisie.Texte(\"plainte-porter\", \"texte\")", Pages("EntraideVotes"));
        Assert.Contains("Saisie.Texte(\"noms-refuses-ajouter\", \"libelle\")", Pages("NomsRefuses"));
        Assert.Contains("Saisie.Texte(\"reference-publier\", \"source\")", Pages("ReferenceReferentiels"));
        Assert.Contains("Saisie.Texte(\"dossier-decision\", \"texte\")", Pages("DossiersReseau"));
        // Script central 060 : faute grave (membre) et décision de l'éditeur
        Assert.Contains("Saisie.Texte(\"faute-grave\", \"faits\")", Pages("EntraideVotes"));
        Assert.Contains("Saisie.Texte(\"faute-decision\", \"texte\")", Pages("FautesReseau"));
        // Jamais gardés : le code d'invitation se ressaisit (aucune valeur relue dans son champ)
        var entraide = Pages("EntraideOfficine");
        Assert.DoesNotMatch("name=\"invitation\"[^>]*value=", entraide);
    }

    [Fact]
    public void Un_seul_bouton_d_action_visible_en_haut_a_droite_les_liens_secondaires_dans_le_menu_plus()
    {
        foreach (var (nom, secondaires) in new[]
        {
            // Refonte du central (lot 2) : « Mes officines » n'a plus de liens secondaires (vue d'ensemble et réglages sont des domaines) ;
            // le tableau de bord ne propose que les liens permis par les droits (lot 0), ses rubriques passent au menu latéral (lot 4)
            ("EntraideOfficine", 1), ("ReseauxOfficine", 1),
        })
        {
            var page = Pages(nom);
            var entete = Regex.Match(page, "<div class=\"actions\">.*?</MenuPlus>", RegexOptions.Singleline).Value;
            Assert.Contains("<MenuPlus>", entete);
            var visibles = Regex.Matches(entete[..entete.IndexOf("<MenuPlus>", StringComparison.Ordinal)], "<a class=\"btn ").Count;
            Assert.Equal(1, visibles);
            var dansMenu = Regex.Matches(entete[entete.IndexOf("<MenuPlus>", StringComparison.Ordinal)..], "<a href=").Count;
            Assert.Equal(secondaires, dansMenu);
        }
    }

    [Fact]
    public void Css_menu_plus_au_clavier_contour_ambre_et_sans_script()
    {
        var css = Fichier("src", "Pharma.Cloud.Web", "wwwroot", "css", "app.css");
        Assert.Contains(".menu-plus-liste", css);
        // Contour --focus de 3 px sur summary (règle commune de la proposition 8), jamais retiré pour le menu
        Assert.Matches(@":is\([^)]*summary[^)]*\):focus-visible \{ outline: 3px solid var\(--focus\) !important", css);
        Assert.DoesNotMatch(@"\.menu-plus[^{]*\{[^}]*outline:\s*none", css);
        var mise = Fichier("src", "Pharma.Cloud.Web", "Composants", "Partages", "MenuPlus.razor");
        Assert.DoesNotContain("<script", mise);
        Assert.DoesNotContain("@onclick", mise);
    }

    // ------------------------------------------------------------------ revue I2 : liste fermée de l'éditeur

    private static SessionEcran Editeur => new(2, Guid.NewGuid(), "e.f", "E", "editeur", "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static string Exemple(string route) => Regex.Replace(Regex.Replace(route, @"\{\w+:guid\}", Officine.ToString()), @"\{\w+:long\}", "5");

    private static bool DuTitulaire(string chemin) =>
        chemin.StartsWith("/mes-officines", StringComparison.OrdinalIgnoreCase) || chemin.StartsWith("/actions/mes-officines", StringComparison.OrdinalIgnoreCase)
        || chemin is "/rattacher" or "/reseaux" or "/actions/rattacher"
        // Script central 106 : écran et rapport du technicien, refusés à l'éditeur
        // Script central 132 : engagement de confidentialité du technicien (aperçu du texte, acceptation)
        || chemin is "/interventions" or "/actions/interventions/rapport" or "/actions/interventions/engagement" or "/actions/interventions/engagement-apercu";

    [Fact]
    public void Toute_page_de_l_editeur_est_dans_la_liste_fermee_et_celles_du_titulaire_lui_sont_refusees()
    {
        var racine = Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web");
        var pages = Directory.GetFiles(Path.Combine(racine, "Composants", "Pages"), "*.razor")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"@page ""([^""]+)""").Select(m => Exemple(m.Groups[1].Value))).ToList();
        Assert.NotEmpty(pages);
        foreach (var page in pages.Where(p => p is not ("/connexion" or "/code")))
        {
            var attendu = DuTitulaire(page) ? "/acces-refuse" : null;
            Assert.True(attendu == ControleAcces.Redirection(page, Editeur), $"Page de l'éditeur absente de la liste fermée (ou page du titulaire permise) : {page}");
        }
    }

    [Fact]
    public void Toute_action_de_l_editeur_est_dans_la_liste_fermee_et_celles_du_titulaire_lui_sont_refusees()
    {
        var points = Directory.GetFiles(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Points"), "*.cs")
            .SelectMany(f => Regex.Matches(File.ReadAllText(f), @"MapPost\(""(/[^""]+)""").Select(m => m.Groups[1].Value)).ToList();
        Assert.Contains("/dossiers-reseau/{dossier:long}/decision", points);
        Assert.Contains("/fautes-reseau/{faute:long}/decision", points);
        foreach (var route in points)
        {
            var chemin = "/actions" + Exemple(route);
            if (chemin is "/actions/connexion" or "/actions/code" or "/actions/renvoyer-code") continue;
            var attendu = DuTitulaire(chemin) ? "/acces-refuse" : null;
            Assert.True(attendu == ControleAcces.Redirection(chemin, Editeur), $"Action de l'éditeur absente de la liste fermée (ou action du titulaire permise) : {chemin}");
        }
        // Boucles d'actions du titulaire (routes construites) : toujours refusées à l'éditeur
        Assert.Equal("/acces-refuse", ControleAcces.Redirection($"/actions/mes-officines/{Officine}/entraide-inviter", Editeur));
    }

    [Theory]
    [InlineData("/inconnu")]
    [InlineData("/officines/pas-un-uuid")]
    [InlineData("/officines/5b0c2f4e-1d2a-4c3b-9e8f-0a1b2c3d4e5f/autre")]
    [InlineData("/actions/officines/5b0c2f4e-1d2a-4c3b-9e8f-0a1b2c3d4e5f/autre")]
    [InlineData("/actions/dossiers-reseau/abc/decision")]
    [InlineData("/actions/fautes-reseau/abc/decision")]
    [InlineData("/comptes/autre")]
    public void Chemin_inconnu_refuse_a_l_editeur(string chemin) => Assert.Equal("/acces-refuse", ControleAcces.Redirection(chemin, Editeur));

    [Fact]
    public void Decision_sur_un_dossier_revérifie_le_role_de_l_editeur()
    {
        var actions = Fichier("src", "Pharma.Cloud.Web", "Points", "ActionsEcrans.cs");
        var debut = actions.IndexOf("/dossiers-reseau/{dossier:long}/decision", StringComparison.Ordinal);
        Assert.InRange(debut, 1, int.MaxValue);
        Assert.Contains("Editeur: true", actions[debut..(debut + 900)]);
    }

    [Fact]
    public void Saisie_du_navigateur_exclut_aussi_le_code_d_invitation()
    {
        var js = Fichier("src", "Pharma.Cloud.Web", "wwwroot", "js", "ecrans.js");
        Assert.Contains("code|__RequestVerificationToken|mot_de_passe|retour|confirmation|invitation", js);
    }

    [Fact]
    public void Service_declare_et_filtre_branche_sur_les_actions()
    {
        Assert.Contains("AddSingleton<SaisiesGardees>()", Fichier("src", "Pharma.Cloud.Web", "ServeurEcrans.cs"));
        Assert.Contains("g.AddEndpointFilter(GarderSaisieAsync)", Fichier("src", "Pharma.Cloud.Web", "Points", "ActionsEcrans.cs"));
        // Un seul <summary> avant la déclaration de CleVote (mineur de la revue : la documentation de CleEntraide est revenue à sa place)
        var actions = Fichier("src", "Pharma.Cloud.Web", "Points", "ActionsEcrans.cs");
        Assert.DoesNotMatch(@"/// <summary>[^\r\n]*</summary>\r?\n\s*/// <summary>[^\r\n]*</summary>\r?\n\s*private static string CleVote", actions);
        Assert.Matches(@"/// <summary>Script central 049[^\r\n]*</summary>\s*\r?\n\s*private static string CleEntraide", actions);
    }
}
