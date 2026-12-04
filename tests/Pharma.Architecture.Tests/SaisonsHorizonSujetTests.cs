namespace Pharma.Architecture.Tests;

/// <summary>
/// Script 193 (décisions du titulaire du 2026-11-29) : horizon des commandes saisonnières réglable (30 jours) et sujet de notification
/// « Commandes et gardes » pour l'alerte avant saison et le rappel de garde. Contrôle des fichiers (script, retour, test, init, solutions,
/// écrans et règles métier) ; le rejeu réel est vérifié par le test psql du script et par l'équivalence init / suite des migrations.
/// </summary>
public class SaisonsHorizonSujetTests
{
    private const string Script = "193_saisons_horizon_sujet_commandes_gardes";

    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    [Fact]
    public void Le_script_193_a_son_retour_son_test_et_figure_dans_les_deux_solutions()
    {
        foreach (var chemin in new[] { $"database/migration/officine/{Script}.sql", $"database/migration/officine/retour/{Script}_retour.sql", $"database/migration/officine/tests/{Script}_tests.sql" })
        {
            Assert.True(File.Exists(Path.Combine(BaseJetableM4.RacineDepot(), chemin.Replace('/', Path.DirectorySeparatorChar))), chemin);
            Assert.Contains($"<File Path=\"{chemin}\" />", Lire("PharmaOfficine.slnx"));
            Assert.Contains(chemin.Replace('/', '\\') + " = " + chemin.Replace('/', '\\'), Lire("PharmaOfficine.sln"));
        }
        var test = Lire("database", "migration", "officine", "tests", $"{Script}_tests.sql");
        Assert.Contains("Tests 193 : OK", test);
        Assert.Contains("ROLLBACK;", test);
    }

    [Fact]
    public void Le_script_est_rejouable_garde_et_abonne_les_destinataires_de_la_synchronisation()
    {
        var sql = Lire("database", "migration", "officine", $"{Script}.sql");
        Assert.Contains("ADD COLUMN IF NOT EXISTS horizon_jours integer NOT NULL DEFAULT 30", sql);
        Assert.Contains("CHECK (horizon_jours BETWEEN 7 AND 90)", sql);
        Assert.Contains("'commandes_gardes'", sql);
        Assert.Contains("'second_serveur'", sql);   // le sujet du script 188 est conservé
        Assert.Contains("WHERE 'synchronisation' = ANY (types)", sql);
        Assert.Contains("NOT EXISTS (SELECT 1 FROM pg_constraint", sql);
        Assert.DoesNotContain("DROP TABLE", sql, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void L_init_porte_l_horizon_et_le_sujet()
    {
        var schema = Lire("database", "init", "officine", "01_schema.sql");
        Assert.Contains("horizon_jours integer DEFAULT 30 NOT NULL", schema);
        Assert.Contains("ck_parametre_saison_horizon CHECK (((horizon_jours >= 7) AND (horizon_jours <= 90)))", schema);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(schema, "'second_serveur'::text, 'commandes_gardes'::text").Count);   // destinataires et messages
    }

    [Fact]
    public void La_garde_et_la_saison_passent_par_le_sujet_commandes_gardes_et_l_ecran_le_propose()
    {
        var alertes = Lire("src", "Pharma.Application", "Notifications", "Notifications.cs");
        foreach (var methode in new[] { "public Task<int> GardeAsync", "public Task<int> SaisonAsync" })
        {
            var debut = alertes.IndexOf(methode, StringComparison.Ordinal);
            Assert.True(debut > 0, methode);
            var corps = alertes[debut..alertes.IndexOf("ct));", debut, StringComparison.Ordinal)];
            Assert.Contains("TypeNotification.CommandesGardes", corps);
            Assert.DoesNotContain("TypeNotification.Synchronisation", corps);
        }
        var ecran = Lire("src", "Pharma.Desktop", "Composants", "Pages", "AdminNotifications.razor");
        Assert.Contains("\"commandes_gardes\"", ecran);
        Assert.Contains("\"commandes_gardes\" => \"Commandes et gardes\"", ecran);
    }

    [Fact]
    public void Le_calcul_saisonnier_n_utilise_plus_le_delai_et_la_securite_comme_horizon_ni_la_vue_de_consommation()
    {
        var calcul = Lire("src", "Pharma.Application", "Achats", "Saisons.cs");
        Assert.Contains("var horizon = p.HorizonJours;", calcul);
        Assert.DoesNotContain("delai + stock.SecuriteJours", calcul);
        var sql = Lire("src", "Pharma.Infrastructure", "Achats", "SaisonsSql.cs");
        Assert.DoesNotContain("v_consommation", sql);
        Assert.Contains("horizon_jours", sql);
    }

    [Fact]
    public void Les_regles_metier_et_la_documentation_sont_a_jour()
    {
        var regles = Lire("docs", "regles-metier.md");
        Assert.Contains("**Horizon : 30 jours**", regles);
        Assert.Contains("la consommation moyenne annuelle", regles);
        Assert.Contains("au moins 60 jours", regles);
        Assert.Contains("chez TOUS ses grossistes connus en même temps", regles);
        Assert.Contains("« Commandes et gardes » (`commandes_gardes`, script 193", regles);
        Assert.Contains("193_saisons_horizon_sujet_commandes_gardes", Lire("docs", "base-de-donnees.md"));
        Assert.Contains("193_saisons_horizon_sujet_commandes_gardes", Lire("docs", "scripts-base-de-donnees.md"));
        Assert.Contains("Commandes et gardes", Lire("docs", "notifications.md"));
        Assert.Contains("Commandes et gardes", Lire("docs", "fonctionnalites.md"));
    }
}
