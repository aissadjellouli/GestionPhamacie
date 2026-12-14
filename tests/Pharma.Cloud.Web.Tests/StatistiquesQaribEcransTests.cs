using Npgsql;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Lot 4 des statistiques Qarib (script central 100) : l'écran de l'éditeur « Statistiques » lit cloud_ecran_patient_statistiques par une requête paramétrée,
/// masque tout sous 5 officines, affiche la wilaya avec son code ET son nom, ne montre ni employé ni pseudonyme, et traduit les erreurs 28000 et 22023.
/// </summary>
public class StatistiquesQaribEcransTests
{
    private static string Racine(params string[] chemin) => Path.Combine([Depot.Racine(), .. chemin]);

    private static TableEcran T(params object?[][] lignes) =>
        new(["section", "cle", "libelle", "indicateur", "officines", "debut", "nombre", "montant"], lignes, lignes.Length);

    private static object?[] L(string section, string cle, string libelle = "", string indicateur = "", int? officines = null, DateOnly? debut = null, long nombre = 0, decimal montant = 0) =>
        [section, cle, libelle, indicateur, officines, debut, nombre, montant];

    [Fact]
    public void La_page_existe_est_dans_le_menu_et_reservee_a_l_editeur()
    {
        var page = File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Composants", "Pages", "PatientsStatistiques.razor"));
        Assert.Contains("@page \"/patients/statistiques\"", page);
        Assert.Contains(Navigation.Editeur.SelectMany(d => d.Rubriques), r => r.Adresse == "patients/statistiques");
        Assert.Contains("\"/patients/statistiques\"", File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Securite", "SessionsEcrans.cs")));
    }

    [Fact]
    public void Le_depot_appelle_la_fonction_en_requete_parametree_sans_rien_concatener()
    {
        var depot = File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Donnees", "DepotEcrans.cs"));
        Assert.Contains("\"SELECT * FROM cloud_ecran_patient_statistiques($1, $2, $3, $4, $5)\"", depot);
        Assert.Contains("PostgresErrorCodes.InvalidAuthorizationSpecification", depot);
        Assert.Contains("PostgresErrorCodes.InvalidParameterValue", depot);
    }

    [Fact]
    public void L_ecran_n_a_ni_tuile_cliquable_ni_employe_ni_perte()
    {
        var page = System.Text.RegularExpressions.Regex.Replace(File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Composants", "Pages", "PatientsStatistiques.razor")), @"@\*.*?\*@", "", System.Text.RegularExpressions.RegexOptions.Singleline);
        Assert.DoesNotContain("Lien=", page);
        Assert.DoesNotContain("pseudonyme", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("perte", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("montant annoncé", page, StringComparison.OrdinalIgnoreCase);   // aucun prix Qarib (2026-12-13)
    }

    [Fact]
    public void Statut_insuffisant_ne_rend_rien_d_autre()
    {
        var r = StatistiquesQaribLues.Depuis(T(L("statut", "insuffisant"), L("entonnoir", "recue", nombre: 9)));
        Assert.True(r.Masquee);
        Assert.Empty(r.Entonnoir);
    }

    [Fact]
    public void Lecture_des_sections_wilaya_avec_code_et_nom_et_autres_wilayas()
    {
        var jour = new DateOnly(2026, 11, 2);
        var r = StatistiquesQaribLues.Depuis(T(
            L("statut", "ok"), L("meta", "officines", officines: 8), L("meta", "donnees_depuis", debut: jour),
            L("entonnoir", "recue", nombre: 40), L("entonnoir", "annulee", nombre: 4, montant: 12000m),
            L("rejet", "illisible", indicateur: "non_conforme", nombre: 3), L("annulation", "employe", nombre: 2), L("annulation", "inconnu", nombre: 1),
            L("wilaya", "16", "Alger", "recue", 6, nombre: 20), L("wilaya", "16", "Alger", "retiree", 6, nombre: 12), L("wilaya", "16", "Alger", "annulee", 6, nombre: 2),
            L("wilaya", "", "Autres wilayas", "recue", 5, nombre: 7),
            L("evolution", "", indicateur: "recue", debut: jour, nombre: 5)));
        Assert.False(r.Masquee);
        Assert.Equal(8, r.Officines);
        Assert.Equal(jour, r.DonneesDepuis);
        Assert.Equal(12000m, r.Compte("annulee")!.Montant);
        var alger = Assert.Single(r.Wilayas, w => w.Code == "16");
        Assert.Equal("16 · Alger", alger.Affichage);
        Assert.Equal([20L, 12L, 2L], [alger.Recues, alger.Retirees, alger.Annulees]);
        Assert.Equal("Autres wilayas", r.Wilayas.Last().Affichage);
        Assert.Equal("Employé de la pharmacie", PatientsLibelles.LibelleAuteurAnnulation("employe"));
        Assert.Single(r.Evolution);

    }

    [Theory]
    [InlineData("2026-01-01", "2026-12-31", null, "mois", false)]
    [InlineData("2025-01-01", "2026-12-31", null, "mois", true)]
    [InlineData("2026-02-01", "2026-01-01", null, "semaine", true)]
    [InlineData("2026-01-01", "2026-02-01", null, "jour", true)]
    [InlineData("2026-01-01", "2026-02-01", "7", "semaine", true)]
    [InlineData("2026-01-01", "2026-02-01", "16", "semaine", false)]
    public void Validation_des_parametres_comme_la_base(string du, string au, string? wilaya, string grain, bool refus) =>
        Assert.Equal(refus, FiltreStatistiquesQarib.Valider(DateOnly.Parse(du), DateOnly.Parse(au), wilaya, grain) is not null);

    private static string Page() => File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Composants", "Pages", "PatientsStatistiques.razor"));

    [Fact]
    public void L_ecran_n_a_aucun_style_en_ligne_ni_couleur_ecrite_en_dur()
    {
        var page = Page();
        Assert.DoesNotContain("style=", page, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("#", System.Text.RegularExpressions.Regex.Replace(page, @"@\*.*?\*@", "", System.Text.RegularExpressions.RegexOptions.Singleline).Replace("&#", ""), StringComparison.Ordinal);
    }

    [Fact]
    public void Wilaya_filtree_affiche_le_nom_jamais_le_code_seul_et_la_ligne_de_wilaya_filtre()
    {
        var page = Page();
        Assert.DoesNotContain("<strong>@WilayaSaisie</strong>", page);
        Assert.Contains("NomWilayaFiltree", page);
        Assert.Contains("LienWilaya(w.Code)", page);
    }

    [Fact]
    public void Aucun_montant_annonce_et_session_absente_renvoie_a_la_connexion()
    {
        var page = Page();
        Assert.DoesNotContain("MontantAnnonce", page);   // aucun prix Qarib (2026-12-13)
        Assert.Contains("Navigation.NavigateTo(\"connexion\", forceLoad: true)", page);
        Assert.Contains("Données insuffisantes", page);
        Assert.Contains("value=\"@Du\"", page);   // saisie gardée après un refus 22023
        Assert.Contains("value=\"@WilayaSaisie\"", page);
    }

    [Fact]
    public void Wilaya_sans_nom_connu_garde_le_code_et_les_autres_wilayas_sont_nommees()
    {
        Assert.Equal("16", new LigneWilayaStatQarib("16", "", 5, 1, 1, 1).Affichage);
        Assert.Equal("Autres wilayas", new LigneWilayaStatQarib("", "", 5, 1, 1, 1).Affichage);
    }

    [FactBaseCentrale]
    public async Task Base_reelle_seuil_5_officines_code_et_nom_de_wilaya_et_erreurs()
    {
        using var b = BaseCentraleJetable.Creer();
        Assert.NotNull(b);
        await b.ExecuterAsync("SELECT cloud_compte_distant_creer('editeur.l4', 'Éditeur essai', 'editeur', $1, NULL, 'l4@exemple.invalid', 'tests')", BCrypt.Net.BCrypt.HashPassword("Essai-Passe-0123456", 12));
        await b.ExecuterAsync("INSERT INTO session_distante (empreinte_jeton, compte_id, etape, expire_le) SELECT repeat('4a', 32), c.id, 'ouverte', now() + interval '2 hours' FROM compte_distant c WHERE c.identifiant = 'editeur.l4'");
        var jeton = string.Concat(Enumerable.Repeat("4a", 32));
        // 4 officines d'abord : tout est masqué ; puis une cinquième : affiché
        for (var i = 1; i <= 4; i++)
            await b.ExecuterAsync("INSERT INTO patient_stat_jour (officine_id, wilaya_code, jour, indicateur, motif, nombre, montant) VALUES ($1, '16', DATE '2001-03-05', 'recue', '', 3, 0)", Guid.Parse($"c0000000-0000-0000-0000-00000000010{i}"));
        await using var db = NpgsqlDataSource.Create(b.ConnexionEcrans);
        var depot = new DepotEcrans(db);
        var du = new DateOnly(2001, 1, 1);
        var au = new DateOnly(2001, 12, 31);
        var quatre = await depot.PatientsStatistiquesAsync(jeton, du, au, null, "mois", CancellationToken.None);
        Assert.Equal(ResultatStatistiquesQarib.Lu, quatre.Etat);
        Assert.True(quatre.Lues!.Masquee);
        await b.ExecuterAsync("INSERT INTO patient_stat_jour (officine_id, wilaya_code, jour, indicateur, motif, nombre, montant) VALUES ($1, '16', DATE '2001-03-05', 'recue', '', 3, 0)", Guid.Parse("c0000000-0000-0000-0000-000000000105"));
        var cinq = await depot.PatientsStatistiquesAsync(jeton, du, au, null, "mois", CancellationToken.None);
        Assert.False(cinq.Lues!.Masquee);
        Assert.Equal(5, cinq.Lues.Officines);
        Assert.Equal(15, cinq.Lues.Compte("recue")!.Nombre);
        Assert.Contains(cinq.Lues.Wilayas, w => w.Code == "16" && w.Affichage.StartsWith("16 · ", StringComparison.Ordinal) && w.Nom.Length > 0);

        // Erreurs : 28000 (jeton inconnu) et 22023 (période de plus de 366 jours)
        Assert.Equal(ResultatStatistiquesQarib.SessionAbsente, (await depot.PatientsStatistiquesAsync("inconnu", du, au, null, "mois", CancellationToken.None)).Etat);
        Assert.Equal(ResultatStatistiquesQarib.ParametresInvalides, (await depot.PatientsStatistiquesAsync(jeton, du, du.AddDays(400), null, "mois", CancellationToken.None)).Etat);
        Assert.Equal(ResultatStatistiquesQarib.ParametresInvalides, (await depot.PatientsStatistiquesAsync(jeton, du, au, "7", "mois", CancellationToken.None)).Etat);
    }
}
