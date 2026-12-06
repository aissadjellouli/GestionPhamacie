using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Tracodex Qarib, étape « Ordonnance et réservation », lot L1 (script 212) : l'init contient le script, la clé privée n'est jamais en base ni dans le dépôt,
/// les enveloppes reçues sont hors sauvegardes et hors synchronisation, chaque route locale exige un droit, le signal de la file passe par le flux existant,
/// la relève est désactivée par défaut.
/// </summary>
public partial class QaribReceptionLocaleTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    private const string Script = "212_ordonnances_patients_reception_locale.sql";

    [Fact]
    public void Le_script_212_a_son_retour_son_test_et_sa_place_dans_l_init()
    {
        var script = Lire("database", "migration", "officine", Script);
        Assert.Contains("CREATE TABLE IF NOT EXISTS patient_ordonnance_locale", script);
        Assert.Contains("('patient_ordonnance_locale', 'jamais'", script);          // jamais synchronisée
        Assert.Contains("('patient_reglage', 'montante'", script);
        Assert.Contains("('patient_cle', 'montante'", script);
        Assert.DoesNotContain("CREATE UNLOGGED", script);   // table ordinaire : répliquée vers le 2e serveur
        Assert.Contains("extract(epoch FROM (efface_avant - recu_le)) <= 604800", script);                      // 7 jours au plus
        Assert.Contains("DROP TABLE IF EXISTS patient_ordonnance_locale", Lire("database", "migration", "officine", "retour", "212_ordonnances_patients_reception_locale_retour.sql"));
        Assert.Contains("Tests 212 : OK", Lire("database", "migration", "officine", "tests", "212_ordonnances_patients_reception_locale_tests.sql"));
        Assert.Contains("001 à 218", Lire("database", "init", "officine", "01_schema.sql"));   // 213 réservé aux promotions Qarib, 215 : stock réservé ; 214 : droit de retrait du vendeur
        Assert.Contains("212 : droits patients.consulter", Lire("database", "init", "officine", "03_seed_referentiel.sql"));
        Assert.Contains("('patient_ordonnance_locale', 'jamais'", Lire("database", "init", "officine", "03_seed_referentiel.sql"));
        Assert.Contains("CREATE TABLE public.patient_cle", Lire("database", "init", "officine", "01_schema.sql"));
    }

    [Fact]
    public void Aucune_colonne_ne_peut_porter_la_cle_privee_ni_la_photo_en_clair()
    {
        var script = Lire("database", "migration", "officine", Script);
        var colonnes = Regex.Matches(script, @"(?m)^\s{4}([a-z_]+)\s+(text|bytea|integer|bigint|smallint|boolean|uuid|timestamptz)\b").Select(m => m.Groups[1].Value).ToList();
        Assert.DoesNotContain(colonnes, c => c.Contains("privee") || c.Contains("secret") || c.Contains("photo") || c.Contains("image") || c.Contains("telephone") || c.Contains("nom_patient"));
        Assert.Contains("JAMAIS en base", Lire("src", "Pharma.Infrastructure", "Patients", "Qarib", "CleQaribFichier.cs"));
    }

    [Fact]
    public void Les_enveloppes_recues_sont_hors_des_sauvegardes_de_l_application_et_de_l_outil_en_ligne_de_commande()
    {
        Assert.Contains("--exclude-table-data=public.patient_ordonnance_locale", Lire("src", "Pharma.Infrastructure", "Sauvegardes", "SauvegardesSql.cs"));
        Assert.Contains("--exclude-table-data=public.patient_ordonnance_locale", Lire("src", "Pharma.Outils", "CommandesSauvegarde.cs"));
    }

    [Fact]
    public void Chaque_route_locale_exige_un_droit_et_la_photo_n_est_jamais_mise_en_cache()
    {
        var source = Lire("src", "Pharma.Api", "Endpoints", "PatientsQaribEndpoints.cs");
        var routes = Regex.Matches(source, @"g\.Map(Get|Post|Put|Delete)\(").Count;
        Assert.True(routes >= 14, $"{routes} routes");
        // Une seule exception, le compteur pour tous les postes (2026-12-05) : connexion exigée, aucune donnée du patient
        Assert.Contains("g.MapGet(\"/compteur\"", source);
        Assert.Contains("g.MapPost(\"/relancer\"", source);   // relance urgente (2026-12-05), signal seul
        Assert.Equal(2, Regex.Matches(source, @"\.ExigerConnexion\(\)").Count);
        Assert.Equal(routes - 2, Regex.Matches(source, @"\.ExigerPermission\(Permissions\.Patients(Consulter|Juger|Signaler|Completer|Retirer|Activer)\)").Count);
        Assert.Contains("Cache-Control", source.Replace("CacheControl", "Cache-Control"));
        Assert.Contains("\"no-store\"", source);
        Assert.Contains("api.MapPatientsQarib();", Lire("src", "Pharma.Api", "Endpoints", "PharmaEndpoints.cs"));
    }

    [Fact]
    public void La_releve_est_desactivee_par_defaut_et_le_signal_de_la_file_passe_par_le_flux_des_postes()
    {
        var tache = Lire("src", "Pharma.Api", "Taches", "ReleveQarib.cs");
        Assert.Contains("c.GetValue<bool>(Reglage)", tache);                      // faux sans réglage
        Assert.Contains("\"Qarib:Releve:Actif\"", tache);
        Assert.Contains("ReleveQaribTache.Active(builder.Configuration)", Lire("src", "Pharma.Api", "Program.cs"));
        Assert.DoesNotContain("Qarib", Lire("src", "Pharma.Api", "appsettings.json"));   // aucun réglage posé : désactivée
        Assert.Contains("QaribFile = \"qarib_file\"", Lire("src", "Pharma.Application", "Caisse", "SignauxCaisse.cs"));
    }

    [Fact]
    public void Les_six_droits_patients_sont_dans_l_init_et_dans_le_code()
    {
        var seed = Lire("database", "init", "officine", "03_seed_referentiel.sql");
        var permissions = Lire("src", "Pharma.Domain", "Securite", "Permissions.cs");
        foreach (var d in new[] { "patients.consulter", "patients.juger", "patients.signaler", "patients.completer", "patients.retirer", "patients.activer" })
        {
            Assert.Contains($"('{d}', 'Patients'", seed);
            Assert.Contains($"('titulaire', '{d}')", seed);
            Assert.Contains($"('assistant', '{d}')", seed);
            Assert.Contains($"\"{d}\"", permissions);
        }
    }

    [Fact]
    public void Les_vecteurs_de_chiffrement_communs_avec_la_PWA_sont_au_depot()
    {
        var vecteurs = Lire("docs", "qarib-vecteurs-enveloppe-v1.json");
        Assert.Contains("\"cas_valides\"", vecteurs);
        Assert.Contains("\"cas_invalides\"", vecteurs);
        Assert.Contains("qarib-ordonnance-v1", vecteurs);
    }
}
