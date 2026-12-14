using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;

namespace Pharma.Cloud.Web.Tests;

/// <summary>Refonte des écrans du central (2026-12-02), lots 3 à 6 : règles vérifiées dans le code des écrans.</summary>
public class RefonteCentralTests
{
    private static string Lire(params string[] morceaux) => File.ReadAllText(Path.Combine([Depot.Racine(), "src", "Pharma.Cloud.Web", .. morceaux]));

    [Fact]
    public void Connexion_identifiant_garde_apres_un_refus_par_un_cookie_limite_jamais_le_mot_de_passe()
    {
        var o = ActionsEcrans.OptionsCookieIdentifiant;
        Assert.True(o.HttpOnly);
        Assert.True(o.Secure);
        Assert.Equal(Microsoft.AspNetCore.Http.SameSiteMode.Strict, o.SameSite);
        Assert.Equal("/connexion", o.Path);
        Assert.Equal(TimeSpan.FromMinutes(5), o.MaxAge);
        var actions = Lire("Points", "ActionsEcrans.cs");
        Assert.Contains("ctx.Response.Cookies.Append(CookieIdentifiant, id!, OptionsCookieIdentifiant)", actions);
        Assert.Contains("ctx.Response.Cookies.Delete(CookieIdentifiant, OptionsCookieIdentifiant)", actions);   // effacé après une connexion réussie
        Assert.DoesNotMatch(@"Cookies\.Append\([^)]*motDePasse", actions);
        var page = Lire("Composants", "Pages", "Connexion.razor");
        Assert.Contains("value=\"@Identifiant\"", page);
        Assert.DoesNotMatch("id=\"mot_de_passe\"[^>]*value=", page);
        Assert.Contains("Erreur is not null", page);   // relu seulement quand un refus est affiché
    }

    [Fact]
    public void Onglets_des_ecrans_en_pastilles_jamais_en_boutons()
    {
        foreach (var f in Directory.GetFiles(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants", "Pages"), "*.razor"))
            Assert.DoesNotMatch(@"== ""[\w-]+"" \? ""btn-principal"" : ""btn-contour""\)"" href=", File.ReadAllText(f));   // onglet = comparaison au nom de l'onglet
        Assert.Contains("<a class=\"puce\"", Lire("Composants", "Partages", "Onglets.razor"));
        Assert.Contains("a.puce[aria-current=\"page\"]", Lire("wwwroot", "css", "app.css"));
    }

    [Fact]
    public void Envoi_des_codes_en_trois_rubriques_un_seul_code_par_rubrique()
    {
        var page = Lire("Composants", "Pages", "EnvoiCodes.razor");
        foreach (var r in new[] { "envoi-codes\", Rubrique == \"canal\"", "envoi-codes?rubrique=durees", "envoi-codes?rubrique=sessions" })
            Assert.Contains(r, page);
        Assert.Equal(3, Regex.Matches(page, "<ChampCode ").Count);   // un code par rubrique, champ et « Envoyer un code » dans le formulaire
        Assert.False(File.Exists(Path.Combine(Depot.Racine(), "src", "Pharma.Cloud.Web", "Composants", "Partages", "DemandeCode.razor")));   // une seule variante du code
        // Après une action, la rubrique suit le message rendu (aucune action serveur modifiée)
        Assert.Contains("StartsWith(\"duree_\"", page);
        Assert.Contains("StartsWith(\"inactivite_\"", page);
        Assert.Contains("Formulaire=\"envoi-codes\"", page);
    }

    [Fact]
    public void Rubriques_d_une_officine_du_titulaire_selon_les_droits_et_retrait_isole()
    {
        var mise = Lire("Composants", "Mise", "MiseEnPage.razor");
        Assert.Contains("Info.A(\"ordres\")", mise);
        Assert.Contains("Info.A(\"reseaux\")", mise);
        Assert.Contains("Info.A(\"journal_acces\")", mise);
        Assert.Contains("rubrique-danger", mise);
        var info = new InfoOfficine("Oliviers", "consulter,ordres");
        Assert.True(info.A("ordres"));
        Assert.False(info.A("journal_acces"));
        Assert.False(new InfoOfficine("x", "").A("ordres"));
    }

    [Fact]
    public void Formulaires_du_lot_6_gardent_leur_saisie()
    {
        foreach (var (page, formulaire) in new[]
        {
            ("Comptes", "compte-creer"), ("Comptes", "compte-contact"), ("Comptes", "compte-remise"), ("OrdresOfficine", "ordre-envoyer"),
            ("OrdresOfficine", "message-envoyer"), ("EnvoiCodes", "envoi-codes"), ("NouvelleOfficine", "officine-creer"),
        })
        {
            var texte = Lire("Composants", "Pages", page + ".razor");
            Assert.True(texte.Contains($"name=\"formulaire\" value=\"{formulaire}\"") || texte.Contains($"Formulaire=\"{formulaire}\""), $"{page} : {formulaire}");
            Assert.Contains($"Saisie.", texte);
        }
    }

    [Fact]
    public void Filtres_des_listes_valeurs_fermees_dates_et_texte_bornes()
    {
        Assert.Equal("ok", FiltreListe.Parmi("ok", "ok", "refus"));
        Assert.Null(FiltreListe.Parmi("x' OR 1=1", "ok", "refus"));   // hors liste : pas de filtre
        Assert.Equal(new DateOnly(2026, 12, 2), FiltreListe.Jour("2026-12-02"));
        Assert.Null(FiltreListe.Jour("02/12/2026"));
        Assert.Null(FiltreListe.Recherche("   "));
        Assert.Equal(60, FiltreListe.Recherche(new string('a', 80))!.Length);
        var f = new FiltreListe(Texte: "a&b", Role: "editeur", Du: new DateOnly(2026, 12, 1));
        Assert.Equal("texte=a%26b&role=editeur&du=2026-12-01", f.Adresse());   // la pagination garde les filtres, texte encodé
        Assert.Equal("", new FiltreListe().Adresse());
    }

    [Fact]
    public void Quatre_listes_lisent_les_fonctions_filtrees_du_script_089()
    {
        var depot = Lire("Donnees", "DepotEcrans.cs");
        // Script central 139 : les deux journaux lisent les fonctions filtrées avec le motif (mêmes filtres que le 089)
        foreach (var fonction in new[] { "cloud_ecran_comptes_liste_filtre", "cloud_ecran_mon_journal_motif", "cloud_ecran_titulaire_journal_motif", "cloud_ecran_vitrine_envois_filtre" })
            Assert.Contains($"SELECT * FROM {fonction}(", depot);
        foreach (var page in new[] { "Comptes", "MonJournal", "JournalOfficine", "VitrineEnvois" })
        {
            var texte = Lire("Composants", "Pages", page + ".razor");
            Assert.Contains("class=\"filtres-liste", texte);
            Assert.Contains("Filtre.Adresse()", texte);   // la pagination garde les filtres
        }
        // Journal d'une officine : une liste vide sous un filtre n'est pas un refus d'accès
        Assert.Contains("private bool Refuse => PageCourante == 1 && Filtre.Adresse().Length == 0;", Lire("Composants", "Pages", "JournalOfficine.razor"));
    }}
