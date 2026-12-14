namespace Pharma.Architecture.Tests;

/// <summary>
/// Droits des patients (script 243, loi 18-07 art. 35), n° d'attestation de classification des compléments alimentaires (script 242) et alerte de
/// la nomenclature ancienne (2026-12-13) : écran réservé au droit « patients.droits_personnes » sur le poste comme sur l'API, tuile et pastilles
/// navigables, scripts avec retour et test, table locale, droit donné au titulaire seul.
/// </summary>
public class DroitsPersonnesEcranTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([RacineDepot(), .. chemin]));

    [Fact]
    public void L_ecran_a_sa_route_son_droit_propre_avant_la_regle_du_domaine_et_son_entree_de_menu()
    {
        Assert.StartsWith("@page \"/patients/droits-personnes\"", Lire("src", "Pharma.Desktop", "Composants", "Pages", "PatientsDroitsPersonnes.razor"));
        var acces = Lire("src", "Pharma.Desktop", "Composants", "Mise", "AccesEcrans.cs");
        var propre = acces.IndexOf("(\"patients/droits-personnes\", [\"patients.droits_personnes\"])", StringComparison.Ordinal);
        var domaine = acces.IndexOf("(\"patients\", [\"caisse.vendre\"])", StringComparison.Ordinal);
        Assert.True(propre >= 0 && propre < domaine, "AccesEcrans : « patients/droits-personnes » doit précéder la règle générale « patients »");
        Assert.Contains("new(\"Droits des patients\", \"patients/droits-personnes\", [\"patients/droits-personnes\"], [\"patients.droits_personnes\"])",
            Lire("src", "Pharma.Desktop", "Services", "Domaines.cs"));
    }

    [Fact]
    public void Toutes_les_routes_de_l_api_exigent_le_droit_et_ne_sont_jamais_gardees_en_cache()
    {
        var api = Lire("src", "Pharma.Api", "Endpoints", "DroitsPersonnesEndpoints.cs");
        var routes = api.Split("groupe.Map", StringSplitOptions.RemoveEmptyEntries).Skip(1).ToList();
        Assert.Equal(6, routes.Count);
        foreach (var r in routes) Assert.Contains(".ExigerPermission(Permissions.PatientsDroitsPersonnes)", r);
        foreach (var r in routes.Where(r => r.StartsWith("Get", StringComparison.Ordinal))) Assert.Contains("CacheControl = \"no-store\"", r);
    }

    [Fact]
    public void Les_pastilles_de_la_barre_menent_a_l_ecran_et_a_la_nomenclature()
    {
        var pastilles = Lire("src", "Pharma.Desktop", "Services", "PastillesBarre.cs");
        Assert.Contains("\"patients/droits-personnes?retard=1\"", pastilles);
        Assert.Contains("\"patients/droits-personnes?statut=recue\"", pastilles);
        Assert.Contains("new(\"nomenclature-ancienne\", \"Nomenclature à mettre à jour\", Attention, \"admin/nomenclature\"", pastilles);
        Assert.Contains("c.NomenclatureJours > 0 && e.Droit(\"role.titulaire\")", pastilles);
    }

    [Theory]
    [InlineData("242_produit_numero_attestation_classification")]
    [InlineData("243_droits_des_personnes_acces_rectification")]
    public void Chaque_script_a_son_retour_et_son_test(string nom)
    {
        var dossier = Path.Combine(RacineDepot(), "database", "migration", "officine");
        Assert.True(File.Exists(Path.Combine(dossier, nom + ".sql")));
        Assert.True(File.Exists(Path.Combine(dossier, "retour", nom + "_retour.sql")));
        Assert.True(File.Exists(Path.Combine(dossier, "tests", nom + "_tests.sql")));
    }

    [Fact]
    public void La_table_des_demandes_est_locale_et_le_droit_va_au_titulaire_seul()
    {
        var script = Lire("database", "migration", "officine", "243_droits_des_personnes_acces_rectification.sql");
        Assert.Contains("('demande_droit_personne', 'jamais'", script);
        Assert.Contains("WHERE r.code = 'titulaire'", script);
        Assert.DoesNotContain("'assistant'", script);
    }

    [Fact]
    public void Le_n_d_attestation_n_est_propose_que_pour_les_complements_alimentaires()
    {
        var fiche = Lire("src", "Pharma.Desktop", "Composants", "Mise", "ModificationProduit.razor");
        var si = fiche.IndexOf("@if (f.Categorie == \"complement_alimentaire\")", StringComparison.Ordinal);
        Assert.True(si >= 0 && fiche.IndexOf("numero_attestation_classification", si, StringComparison.Ordinal) > si);
    }

    private static string RacineDepot()
    {
        if (Environment.GetEnvironmentVariable("PHARMA_RACINE_DEPOT") is { Length: > 0 } racine) return racine;
        var dossier = new DirectoryInfo(AppContext.BaseDirectory);
        while (dossier is not null && !File.Exists(Path.Combine(dossier.FullName, "PharmaOfficine.slnx")))
            dossier = dossier.Parent;
        return dossier?.FullName ?? throw new DirectoryNotFoundException("Racine du dépôt introuvable.");
    }
}
