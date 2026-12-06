using System.Text.Json;
using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Tracodex Qarib, ticket de préparation, annulation sans encaissement et réservations non retirées (« go ticket préparation » du titulaire, 2026-12-05) : droit de retrait pour
/// toutes les routes du poste, jamais le code entier au poste ni dans un journal, compteur séparé des refus, numéros de scripts réservés respectés (officine 213 et qarib 002),
/// init de chaque application à jour, textes de la PWA dans les trois langues.
/// </summary>
public class TicketPreparationQaribTests
{
    private static string Racine => BaseJetableM4.RacineDepot();
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([Racine, .. chemin]));

    // ---------------------------------------------------------------- poste : droits, aucune fuite du code

    [Fact]
    public void Les_routes_du_poste_pour_les_reservations_exigent_le_droit_de_retrait_comme_le_retrait_par_code()
    {
        var routes = Lire("src", "Pharma.Api", "Endpoints", "PatientsQaribEndpoints.cs");
        foreach (var route in new[] { "/demandes/{IdDossier}/reservations", "\"/reservations\"", "/reservations/{IdReservation}/annuler" })
        {
            var i = routes.IndexOf(route, StringComparison.Ordinal);
            Assert.True(i > 0, route);
            var fin = routes.IndexOf(".ExigerPermission(", i, StringComparison.Ordinal);
            Assert.StartsWith(".ExigerPermission(Permissions.PatientsRetirer)", routes[fin..]);
        }
        // Les cas d'usage revérifient le droit eux-mêmes (défense en profondeur)
        var cas = Lire("src", "Pharma.Application", "Patients", "Qarib", "ReservationsQarib.cs");
        Assert.Equal(2, Regex.Matches(cas, @"droits\.ExigerAsync\(utilisateurId, Permissions\.PatientsRetirer").Count);
    }

    [Fact]
    public void Le_code_complet_n_existe_pas_au_poste_ni_dans_les_dto_ni_dans_les_journaux()
    {
        var shared = Lire("src", "Pharma.Shared", "DtosQarib.cs");
        var res = shared[shared.IndexOf("public sealed record ReservationQaribDto(", StringComparison.Ordinal)..];
        res = res[..res.IndexOf(';', StringComparison.Ordinal)];
        Assert.Contains("string? CodeFin", res);
        Assert.DoesNotMatch(@"string\??\s+Code[,)]", res);   // jamais un champ « Code »
        var central = Lire("src", "Pharma.Shared", "DtosQaribCentral.cs");
        var resC = central[central.IndexOf("public sealed record ReservationQaribCentralDto(", StringComparison.Ordinal)..];
        resC = resC[..resC.IndexOf(';', StringComparison.Ordinal)];
        Assert.Contains("string? CodeFin", resC);
        Assert.DoesNotMatch(@"string\??\s+Code[,)]", resC);
        // Journal de l'annulation : réservation et suite seulement
        var cas = Lire("src", "Pharma.Application", "Patients", "Qarib", "ReservationsQarib.cs");
        var journal = cas[cas.IndexOf("journal.EcrireAsync(", StringComparison.Ordinal)..];
        journal = journal[..journal.IndexOf("Permissions.PatientsRetirer", StringComparison.Ordinal)];
        Assert.DoesNotContain("CodeFin", journal);
        Assert.DoesNotContain("Prenom", journal);
        Assert.DoesNotContain("Lignes", journal);
        // Le ticket : aucune donnée en dehors de la liste fermée du record
        var ticket = Lire("src", "Pharma.Shared", "TicketPreparationQarib.cs");
        var signature = ticket[ticket.IndexOf("public sealed record TicketPreparationQarib(", StringComparison.Ordinal)..];
        signature = signature[..signature.IndexOf(')', StringComparison.Ordinal)];
        foreach (var champ in new[] { "string Officine", "string? Prenom", "string Dossier", "string? CodeFin", "DateTime LimiteLocale", "IReadOnlyList<LigneTicketPreparationQarib> Lignes" }) Assert.Contains(champ, signature);
        Assert.Equal(5, signature.Count(c => c == ','));   // six champs : rien d'autre
    }

    [Fact]
    public void Le_ticket_est_imprime_par_le_service_d_impression_des_tickets_du_poste()
    {
        var imp = Lire("src", "Pharma.Desktop", "Services", "ImprimanteTickets.cs");
        Assert.Contains("public Task<string?> ImprimerPreparationAsync(TicketPreparationQarib ticket)", imp);
        Assert.Contains("TrouverFile(out var erreur)", imp[imp.IndexOf("ImprimerPreparationAsync", StringComparison.Ordinal)..]);   // même imprimante que le ticket de caisse
        var composant = Lire("src", "Pharma.Desktop", "Composants", "Qarib", "QaribReservations.razor");
        Assert.Contains("Imprimer le ticket de préparation", composant);
        Assert.Contains("Annuler : le patient n’est pas venu", composant);
        Assert.Contains("role=\"alertdialog\"", composant);   // confirmation avant d'annuler
        Assert.Contains("patients.retirer", composant);
        var jugement = Lire("src", "Pharma.Desktop", "Composants", "Pages", "PatientsQaribJugement.razor");
        Assert.Contains("<QaribReservations DossierId=\"@demande.DossierId\"", jugement);
        Assert.Contains("<QaribReservations DossierId=\"@s.DossierId\"", Lire("src", "Pharma.Desktop", "Composants", "Qarib", "QaribComplements.razor"));
        Assert.Contains("<QaribReservations />", Lire("src", "Pharma.Desktop", "Composants", "Pages", "PatientsQarib.razor"));
    }

    // ---------------------------------------------------------------- central : compteur séparé, suspension des réservations

    [Fact]
    public void Le_compteur_des_non_retirees_est_separe_des_refus_et_la_suspension_garde_le_compte_ouvert()
    {
        var sql = Lire("database", "migration", "cloud", "096_patient_ticket_non_retiree.sql");
        Assert.Contains("CREATE TABLE IF NOT EXISTS patient_non_retiree_compte", sql);
        var fonction = sql[sql.IndexOf("FUNCTION cloud_patient_non_retiree_enregistrer(", StringComparison.Ordinal)..];
        fonction = fonction[..fonction.IndexOf("END $$;", StringComparison.Ordinal)];
        Assert.DoesNotContain("patient_refus_compte", fonction);               // jamais comptée parmi les refus
        Assert.DoesNotContain("'cloture'", fonction);                          // jamais la clôture du compte
        Assert.DoesNotContain("'suspension_signalement'", fonction);           // jamais la suspension du compte
        Assert.Contains("'suspension_reservations'", fonction);
        Assert.Contains("non_retiree_seuil_rappel", fonction);
        Assert.Contains("non_retiree_seuil_suspension", fonction);
        // Valeurs validées par défaut : 3, 5, 30 jours, 30 jours
        Assert.Matches(@"non_retiree_seuil_rappel smallint NOT NULL DEFAULT 3\b", sql);
        Assert.Matches(@"non_retiree_seuil_suspension smallint NOT NULL DEFAULT 5\b", sql);
        Assert.Matches(@"non_retiree_periode_jours integer NOT NULL DEFAULT 30\b", sql);
        Assert.Matches(@"non_retiree_suspension_jours integer NOT NULL DEFAULT 30\b", sql);
        // Annulation et échéance posent le même motif
        Assert.Contains("motif_fin = 'non_retiree'", sql[sql.IndexOf("FUNCTION cloud_poste_patient_reservation_annuler(", StringComparison.Ordinal)..]);
        var minuteurs = sql[sql.IndexOf("FUNCTION cloud_patient_minuteurs(", StringComparison.Ordinal)..];
        Assert.Contains("SET etat = 'expiree', motif_fin = 'non_retiree'", minuteurs);
        Assert.Contains("cloud_patient_non_retiree_enregistrer(r.pseudonyme, r.dossier_id)", minuteurs);
        // Aucun journal avec pseudonyme, prénom, produit ou code
        var annuler = sql[sql.IndexOf("FUNCTION cloud_poste_patient_reservation_annuler(", StringComparison.Ordinal)..];
        var journalise = annuler[annuler.IndexOf("cloud_journaliser(", StringComparison.Ordinal)..];
        journalise = journalise[..journalise.IndexOf(");", StringComparison.Ordinal)];
        Assert.DoesNotMatch(@"pseudonyme|prenom|libelle|\|\|", journalise);
    }

    [Fact]
    public void Les_scripts_ont_leur_retour_leur_test_leur_place_dans_les_solutions_et_les_numeros_reserves_sont_intacts()
    {
        foreach (var f in new[]
        {
            ("cloud", "096_patient_ticket_non_retiree"), ("qarib", "004_reservations_non_retirees"),
        })
        {
            Assert.True(File.Exists(Path.Combine(Racine, "database", "migration", f.Item1, f.Item2 + ".sql")), f.Item2);
            Assert.True(File.Exists(Path.Combine(Racine, "database", "migration", f.Item1, "retour", f.Item2 + "_retour.sql")), f.Item2 + " retour");
            Assert.True(File.Exists(Path.Combine(Racine, "database", "migration", f.Item1, "tests", f.Item2 + "_tests.sql")), f.Item2 + " tests");
            Assert.Contains($"database/migration/{f.Item1}/{f.Item2}.sql", Lire("PharmaOfficine.slnx"));
            Assert.Contains($"database/migration/{f.Item1}/retour/{f.Item2}_retour.sql", Lire("PharmaOfficine.slnx"));
            Assert.Contains($"database/migration/{f.Item1}/tests/{f.Item2}_tests.sql", Lire("PharmaOfficine.slnx"));
            var sln = Lire("PharmaOfficine.sln");
            Assert.Contains($@"database\migration\{f.Item1}\{f.Item2}.sql", sln);
            Assert.Contains($@"database\migration\{f.Item1}\retour\{f.Item2}_retour.sql", sln);
            Assert.Contains($@"database\migration\{f.Item1}\tests\{f.Item2}_tests.sql", sln);
        }
        // Numéros réservés aux promotions : officine 213, qarib 002 (le 215, stock réservé, est venu après ce lot)
        Assert.Empty(Directory.GetFiles(Path.Combine(Racine, "database", "migration", "officine"), "213_*"));
        Assert.Empty(Directory.GetFiles(Path.Combine(Racine, "database", "migration", "qarib"), "002_*"));
        // Dernier test SQL : annonce « tous réussis » en dernier
        Assert.Contains("tous réussis", File.ReadAllLines(Path.Combine(Racine, "database", "migration", "qarib", "tests", "004_reservations_non_retirees_tests.sql")).Last(l => l.TrimStart().StartsWith(@"\echo", StringComparison.Ordinal)));
    }

    [Fact]
    public void L_init_central_et_l_init_qarib_contiennent_le_nouveau_script()
    {
        var central = Lire("database", "init", "cloud", "02_schema_central.sql");
        Assert.Matches(@"scripts 001 à (09[6-9]|1\d\d)", central);   // 096 ou plus récent (097 : effacement du choix expiré ; 100 : statistiques)
        Assert.Contains("patient_non_retiree_compte", central);
        Assert.Contains("cloud_poste_patient_reservation_annuler", central);
        var init = Lire("database", "init", "qarib", "01_schema_patient.sql");
        Assert.Contains(Lire("database", "migration", "qarib", "004_reservations_non_retirees.sql"), init);   // 005 (limites d'envoi) vient après
        Assert.Contains("suspension_reservation", init);
    }

    [Fact]
    public void Le_relais_porte_un_evenement_non_retiree_et_le_motif_de_vue_sans_etre_un_refus()
    {
        var relais = Lire("src", "Pharma.Shared", "Patient", "RelaisPatientV1.cs");
        Assert.Contains("[JsonDerivedType(typeof(EvenementNonRetireeV1), \"non_retiree\")]", relais);
        var motifs = relais[relais.IndexOf("public static class MotifsRelais", StringComparison.Ordinal)..];
        motifs = motifs[..motifs.IndexOf("public static class SuitesNonRetireeV1", StringComparison.Ordinal)];
        Assert.Matches(@"Tous = \[Illisible, PsychotropeSensible, Expiree, Incomplete, Falsification\]", motifs);   // non_retiree n'est jamais un motif de refus
        Assert.Contains("NonRetiree = \"non_retiree\"", motifs);
        // Le service patient ne compte rien : il applique la décision du central
        var sanctions = Lire("src", "Pharma.Patient", "Comptes", "ServiceSanctions.cs");
        var corps = sanctions[sanctions.IndexOf("EnregistrerNonRetireeAsync(", StringComparison.Ordinal)..];
        corps = corps[..corps.IndexOf("Suspension immédiate", StringComparison.Ordinal)];
        Assert.DoesNotContain("AjouterRefusAsync", corps);
        Assert.DoesNotContain("CompterRefusAsync", corps);
        Assert.DoesNotContain("ChangerEtatAsync", corps);   // le compte reste ouvert
    }

    // ---------------------------------------------------------------- PWA : trois langues

    [Fact]
    public void La_pwa_dit_annulee_non_retiree_le_rappel_et_la_suspension_en_trois_langues()
    {
        var cles = new[] { "pat.etat.non_retiree", "pat.msg.non_retiree", "pat.msg.rappel_non_retiree", "pat.msg.reservations_suspendues", "pat.compte.reservations_suspendues", "pat.err.reservations_suspendues" };
        foreach (var langue in new[] { "fr", "ar", "en" })
        {
            var json = JsonDocument.Parse(Lire("src", "Pharma.Vitrine", "wwwroot", "i18n", langue + ".json")).RootElement;
            foreach (var cle in cles) Assert.True(json.TryGetProperty(cle, out var v) && v.GetString() is { Length: > 5 }, $"{langue} : {cle}");
            Assert.Contains("{date}", json.GetProperty("pat.msg.reservations_suspendues").GetString());
            Assert.Contains("{restants}", json.GetProperty("pat.msg.rappel_non_retiree").GetString());
        }
        // Le texte exact du message de l'annulation (décision du titulaire) en français
        Assert.Contains("Réservation annulée : vous n'êtes pas venu la retirer.", Lire("src", "Pharma.Vitrine", "wwwroot", "i18n", "fr.json"));
        var js = Lire("src", "Pharma.Vitrine", "wwwroot", "js", "patient.js");
        Assert.Contains("case 'non_retiree'", js);
        Assert.Contains("case 'rappel_non_retiree'", js);
        Assert.Contains("case 'reservations_suspendues'", js);
        Assert.Contains("nonRetiree(d)", js);
        // Simulateur aligné : mêmes seuils que le central (3, 5, 30 jours) et même code d'erreur que le service
        var sim = Lire("src", "Pharma.Vitrine", "wwwroot", "js", "simule.js");
        Assert.Contains("SEUIL_NR_RAPPEL = 3", sim);
        Assert.Contains("SEUIL_NR_SUSPENSION = 5", sim);
        Assert.Contains("SUSPENSION_NR_MS = 30 * JOUR", sim);
        Assert.Contains("'reservations_suspendues'", sim);
        Assert.Contains("motif = 'non_retiree'", sim);
        // Le service patient rend le même code d'erreur, en trois langues
        var problemes = Lire("src", "Pharma.Patient", "Api", "Problemes.cs");
        Assert.Equal(2, Regex.Matches(problemes, "\\[\"reservations_suspendues\"\\]").Count);
        var textes = Lire("src", "Pharma.Patient", "Comptes", "Textes.cs");
        foreach (var type in new[] { "\"non_retiree\"", "\"rappel_non_retiree\"", "\"reservations_suspendues\"" }) Assert.Contains(type + " => Choisir(langue,", textes);
    }
}
