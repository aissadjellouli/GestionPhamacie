namespace Pharma.Architecture.Tests;

/// <summary>
/// Historique des achats d'un patient (2026-12-06, script 219) : écran ouvert depuis la fiche du patient, réservé au droit
/// « patients.historique » sur le poste comme sur l'API ; le droit est créé par le script 219 pour le titulaire seul, et la liste de départ
/// d'une base neuve dit la même chose.
/// </summary>
public class PatientsHistoriqueEcranTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([RacineDepot(), .. chemin]));

    [Fact]
    public void L_ecran_a_sa_route_et_reste_reserve_au_droit_de_l_historique()
    {
        Assert.StartsWith("@page \"/patients/historique\"", Lire("src", "Pharma.Desktop", "Composants", "Pages", "PatientsHistorique.razor"));
        // La règle propre passe AVANT celle du domaine Patients (droit de vendre), sinon un vendeur ouvrirait l'écran
        var acces = Lire("src", "Pharma.Desktop", "Composants", "Mise", "AccesEcrans.cs");
        var propre = acces.IndexOf("(\"patients/historique\", [\"patients.historique\"])", StringComparison.Ordinal);
        var domaine = acces.IndexOf("(\"patients\", [\"caisse.vendre\"])", StringComparison.Ordinal);
        Assert.True(propre >= 0 && propre < domaine, "AccesEcrans : « patients/historique » doit précéder la règle générale « patients »");
    }

    [Fact]
    public void Le_bouton_de_la_fiche_du_patient_n_apparait_qu_avec_le_droit()
    {
        var fiche = Lire("src", "Pharma.Desktop", "Composants", "Mise", "FenetreContact.razor");
        Assert.Contains("if (Session.A(\"patients.historique\")) liste.Add((\"Historique des achats\", $\"patients/historique?patient={fiche.Id}\"));", fiche);
    }

    [Theory]
    [InlineData("\"/patients/{id:long}/historique\"")]
    [InlineData("\"/patients/{id:long}/historique/{venteId:long}/ordonnance\"")]
    public void Les_routes_exigent_le_droit_et_ne_sont_jamais_gardees_en_cache(string route)
    {
        var api = Lire("src", "Pharma.Api", "Endpoints", "PatientsEndpoints.cs");
        var debut = api.IndexOf(route, StringComparison.Ordinal);
        Assert.True(debut >= 0, route + " introuvable");
        var corps = api[debut..];
        corps = corps[..corps.IndexOf("api.Map", StringComparison.Ordinal)];
        Assert.Contains(".ExigerPermission(Permissions.PatientsHistorique)", corps);
        Assert.Contains("CacheControl = \"no-store\"", corps);
    }

    [Fact]
    public void Le_script_219_et_la_liste_de_depart_donnent_le_droit_au_titulaire_seul()
    {
        var script = Lire("database", "migration", "officine", "219_droit_historique_patient.sql");
        Assert.Contains("WHERE r.code = 'titulaire'", script);
        Assert.DoesNotContain("'assistant'", script);
        Assert.True(File.Exists(Path.Combine(RacineDepot(), "database", "migration", "officine", "retour", "219_droit_historique_patient_retour.sql")));

        var depart = Lire("database", "init", "officine", "03_seed_referentiel.sql");
        Assert.Contains("('patients.historique', 'Patients', 'Consulter l''historique des achats d''un patient et rouvrir ses ordonnances scannées', true)", depart);
        Assert.Contains("('titulaire', 'patients.historique')", depart);
        Assert.DoesNotContain("('assistant', 'patients.historique')", depart);
        Assert.DoesNotContain("('vendeur', 'patients.historique')", depart);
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
