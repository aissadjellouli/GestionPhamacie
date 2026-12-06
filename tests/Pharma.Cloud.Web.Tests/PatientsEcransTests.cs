using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Npgsql;
using Pharma.Cloud.Web.Codes;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;
using Pharma.Cloud.Web.Securite;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Scripts centraux 091 et 092, lot C7 : écrans de l'ÉDITEUR « Tracodex Qarib, ordonnance et réservation » (interrupteur et ses cinq cases, délais et
/// seuils, charte Qarib, signalements, recours, sanctions, journal du relais) : accès réservé à l'éditeur, code de confirmation exigé, saisie gardée,
/// un message pour chaque statut de la base, bornes identiques à celles de la base, chaque tuile mène à un écran réel.
/// </summary>
public class PatientsEcransTests
{
    private static SessionEcran S(string role) => new(1, Guid.NewGuid(), "a.b", "A", role, "ouverte", DateTime.UtcNow.AddHours(1), false);

    private static readonly string[] Ecrans =
        ["/patients", "/patients/charte", "/patients/delais", "/patients/recours", "/patients/relais", "/patients/sanctions", "/patients/signalements", "/patients/statistiques"];

    private static readonly string[] Actions =
        ["/actions/patients/charte", "/actions/patients/couper", "/actions/patients/delais", "/actions/patients/recours/decider", "/actions/patients/regler", "/actions/patients/signalements/decider"];

    private static string Racine(params string[] chemin) => Path.Combine([Depot.Racine(), .. chemin]);
    private static string Page(string nom) => File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Composants", "Pages", nom + ".razor"));
    private static string Sql(string script) => File.ReadAllText(Racine("database", "migration", "cloud", script));
    private static IEnumerable<string> Pages() => Directory.GetFiles(Racine("src", "Pharma.Cloud.Web", "Composants", "Pages"), "Patients*.razor");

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
    public void Chaque_page_est_dans_la_liste_fermee_et_chaque_action_est_mappee()
    {
        var routes = Pages().SelectMany(f => Regex.Matches(File.ReadAllText(f), @"@page ""([^""]+)""").Select(m => m.Groups[1].Value)).Order().ToList();
        Assert.Equal(Ecrans.Order(), routes);
        var posts = Regex.Matches(File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Points", "ActionsPatients.cs")), @"MapPost\(""(/[^""]+)""").Select(m => "/actions" + m.Groups[1].Value).Order();
        Assert.Equal(Actions.Order(), posts);
        Assert.Contains("ActionsPatients.Mapper(g);", File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Points", "ActionsEcrans.cs")));
    }

    [Fact]
    public void Chaque_action_verifie_la_session_de_l_editeur_limite_le_debit_et_n_envoie_que_l_empreinte_du_code()
    {
        var source = File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Points", "ActionsPatients.cs"));
        Assert.Equal(Actions.Length, Regex.Matches(source, @"ctx\.Session\(\) is not \{ Editeur: true \}\) return Results\.Redirect\(""/acces-refuse""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"\.RequireRateLimiting\(""code""\)").Count);
        Assert.Equal(Actions.Length, Regex.Matches(source, @"codes\.EmpreinteAction\(ActionsCode\.Editeur, ").Count);
    }

    [Fact]
    public void Chaque_formulaire_a_son_jeton_son_champ_de_code_et_un_formulaire_gardable()
    {
        foreach (var f in Pages())
        {
            var page = File.ReadAllText(f);
            Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<AntiforgeryToken />").Count);
            Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<ChampCode Action=\"editeur\"").Count);
            Assert.Equal(Regex.Matches(page, "<form method=\"post\"").Count, Regex.Matches(page, "<SoumissionParDefaut />").Count);
            foreach (Match m in Regex.Matches(page, "Formulaire=\"([a-z0-9-]+)\"")) Assert.True(SaisiesGardees.FormulaireValide(m.Groups[1].Value));
            // Chaque champ du formulaire (hors code, retour et formulaire) peut être gardé après un refus : un nom comme « code_faux_max » ne le serait pas
            foreach (Match m in Regex.Matches(page, @"<(?:input|select|textarea)\b[^>]*\bname=""([^""@]+)"""))
                if (m.Groups[1].Value is not ("code" or "retour" or "formulaire" or "action"))
                    Assert.True(SaisiesGardees.Gardable(m.Groups[1].Value), $"{Path.GetFileName(f)} : champ « {m.Groups[1].Value} » jamais gardé");
        }
        Assert.True(SaisiesGardees.Gardable(PatientsLibelles.PrefixeChamp + "code_faux_max"));
        Assert.False(SaisiesGardees.Gardable("code_faux_max"));   // la raison du préfixe
        foreach (var r in PatientsLibelles.Delais) Assert.True(SaisiesGardees.Gardable(PatientsLibelles.PrefixeChamp + r.Cle));
    }

    [Fact]
    public void Aucune_page_n_a_de_style_en_ligne_ni_de_valeur_de_vue_dans_l_adresse()
    {
        foreach (var f in Pages())
        {
            var page = File.ReadAllText(f);
            Assert.DoesNotContain("style=\"", page);
            Assert.DoesNotContain("@onclick", page);
        }
    }

    // ------------------------------------------------------------------ navigation : domaine « Tracodex Qarib »

    [Fact]
    public void Domaine_qarib_porte_les_huit_rubriques_et_garde_cinq_domaines()
    {
        Assert.Equal(5, Navigation.Editeur.Count);
        var qarib = Navigation.Editeur.Single(d => d.Cle == "vitrine");
        Assert.Equal(["vitrine", "patients", "patients/delais", "patients/charte", "patients/signalements", "patients/statistiques", "patients/recours", "patients/sanctions", "patients/relais"], qarib.Rubriques.Select(r => r.Adresse));
        foreach (var e in Ecrans) Assert.Equal("vitrine", Navigation.DomaineEditeur(e)?.Cle);
        foreach (var e in Ecrans) Assert.True(Navigation.MenuLateral(Navigation.DomaineEditeur(e), e), e);
        Assert.True(Navigation.MenuLateral(Navigation.DomaineEditeur("vitrine"), "vitrine"));
        // Les écrans de l'annuaire (sous-pages) gardent leur fil d'Ariane, sans menu latéral
        Assert.False(Navigation.MenuLateral(Navigation.DomaineEditeur("vitrine/seuils"), "vitrine/seuils"));
        Assert.Equal(["Tracodex Qarib", "Signalements"], Navigation.FilEditeur("patients/signalements").Select(m => m.Libelle));
        Assert.Equal(["Tracodex Qarib", "Ordonnance et réservation"], Navigation.FilEditeur("patients").Select(m => m.Libelle));
        Assert.Empty(Navigation.FilEditeur("vitrine"));
        // Un chemin voisin n'est pas un écran du domaine
        Assert.Null(Navigation.DomaineEditeur("patientsxx"));
    }

    // ------------------------------------------------------------------ bornes et clés fermées : identiques à la base

    [Fact]
    public void Reglages_memes_cles_et_memes_bornes_que_la_fonction_de_la_base()
    {
        // Dernière définition de la fonction : script 098 (limites d'envoi ajoutées aux réglages du 096)
        var sql = Sql("098_patient_limites_envoi.sql");
        var corps = sql[sql.IndexOf("FUNCTION cloud_ecran_patient_delais(", StringComparison.Ordinal)..];
        corps = corps[..corps.IndexOf("END $$;", StringComparison.Ordinal)];
        var cles = Regex.Matches(Regex.Match(corps, @"v_cles text\[\] := ARRAY\[(.*?)\];", RegexOptions.Singleline).Groups[1].Value, "'([a-z_]+)'").Select(m => m.Groups[1].Value).ToList();
        Assert.Equal(cles.Order(), PatientsLibelles.Delais.Select(r => r.Cle).Order());
        Assert.Equal(cles.Count, PatientsLibelles.Delais.Count);
        foreach (var r in PatientsLibelles.Delais)
            Assert.Matches($@"n\.{r.Cle} NOT BETWEEN {r.Min} AND {r.Max}", corps);
        // Les clés envoyées par l'écran sont celles de la liste fermée du dépôt
        var depot = File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Donnees", "DepotEcrans.cs"));
        Assert.Contains("PatientsLibelles.Delais.Any(d => d.Cle == cle)", depot);
        Assert.All(PatientsLibelles.Delais, r => Assert.False(string.IsNullOrWhiteSpace(r.Detail)));
    }

    [Theory]
    [InlineData("08:00", 480)]
    [InlineData("8:00", 480)]
    [InlineData("07:30", 450)]
    [InlineData("00:00", 0)]
    [InlineData("24:00", 1440)]
    [InlineData(" 20:15 ", 1215)]
    public void Horaire_saisi_en_minutes(string texte, int minutes) => Assert.Equal(minutes, PatientsLibelles.Minutes(texte));

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("800")]
    [InlineData("8:5")]
    [InlineData("08:60")]
    [InlineData("-1:30")]
    [InlineData("08:00:00")]
    [InlineData("ab:cd")]
    public void Horaire_illisible_donne_null_et_la_base_refuse(string? texte) => Assert.Null(PatientsLibelles.Minutes(texte));

    [Fact]
    public void Valeurs_saisies_et_affichees_des_reglages()
    {
        var horaire = PatientsLibelles.Delais.Single(r => r.Cle == "horaire_defaut_debut_min");
        var jours = PatientsLibelles.Delais.Single(r => r.Cle == "refus_periode_jours");
        Assert.Equal(450, PatientsLibelles.Valeur(horaire, "07:30"));
        Assert.Equal(30, PatientsLibelles.Valeur(jours, " 30 "));
        Assert.Null(PatientsLibelles.Valeur(jours, "3x"));
        Assert.Null(PatientsLibelles.Valeur(jours, "-3"));
        Assert.Null(PatientsLibelles.Valeur(jours, ""));
        Assert.Equal("07:30", PatientsLibelles.Afficher(horaire, 450));
        Assert.Equal("30", PatientsLibelles.Afficher(jours, 30));
        Assert.Equal("", PatientsLibelles.Afficher(jours, null));
        Assert.Equal("00:00–23:59", PatientsLibelles.Bornes(horaire));
        Assert.Equal("1–365 j", PatientsLibelles.Bornes(jours));
        Assert.Equal("24:00", PatientsLibelles.Heure(1440));
    }

    // ------------------------------------------------------------------ messages : un pour chaque statut de la base

    [Fact]
    public void Chaque_statut_de_la_base_a_un_message_propre()
    {
        var sql = Sql("091_patient_ordonnance_reservation.sql") + Sql("094_patient_coupure_motif.sql");
        string Statuts(string fonction)
        {
            var corps = sql[sql.IndexOf("FUNCTION " + fonction + "(", StringComparison.Ordinal)..];
            corps = corps[..corps.IndexOf("END $$;", StringComparison.Ordinal)];
            var avantCode = corps[..corps.IndexOf("cloud_ecran_controler_code", StringComparison.Ordinal)];
            return avantCode;
        }
        void Controler(string prefixe, string fonction, params string[] attendus)
        {
            var statuts = Regex.Matches(Statuts(fonction), @"(?:THEN|r :=) '([a-z_]+)'").Select(m => m.Groups[1].Value).Distinct().ToList();
            foreach (var a in attendus) Assert.Contains(a, statuts);
            foreach (var s in statuts) Assert.True(Messages.Erreur(prefixe + s) is not null, $"message manquant : {prefixe}{s}");
            Assert.NotNull(Messages.Erreur(prefixe + "refuse"));
        }
        Controler("patient_", "cloud_ecran_patient_regler", "format", "charte", "conditions", "inchange");
        Controler("patientcoupure_", "cloud_ecran_patient_couper", "format", "inchange");
        Controler("patientdelais_", "cloud_ecran_patient_delais", "format", "bornes", "inchange");
        Controler("patientcharte_", "cloud_ecran_patient_charte_publier", "format", "texte", "identique");
        Controler("patientsignal_", "cloud_ecran_patient_signalement_decider", "format", "inconnu", "deja");
        Controler("patientrecours_", "cloud_ecran_patient_recours_decider", "format", "inconnu", "deja");
        foreach (var s in new[] { "patient_active", "patient_desactive_maintenance", "patient_desactive_conformite", "patient_delais", "patient_charte", "patient_signalement_confirme", "patient_signalement_infirme", "patient_recours_accepte", "patient_recours_rejete" })
            Assert.NotNull(Messages.Reussite(s));
        // Statut inconnu : refus générique ; statut du code de confirmation : son propre message
        Assert.Equal("patient_refuse", ActionsPatients.Cle("patient_", "imprevu"));
        Assert.Equal("faux", ActionsPatients.Cle("patient_", "faux"));
        Assert.Equal("patientdelais_bornes", ActionsPatients.Cle("patientdelais_", "bornes"));
        Assert.Equal("expire", ActionsPatients.Cle("patientcharte_", "expire"));
    }

    [Fact]
    public void Messages_courts_pour_ne_pas_faire_defiler_l_ecran()
    {
        var cles = new[] { "patient_refuse", "patient_format", "patient_charte", "patient_conditions", "patient_inchange", "patientdelais_format", "patientdelais_bornes",
            "patientsignal_format", "patientrecours_format" };
        foreach (var k in cles) Assert.InRange(Messages.Erreur(k)!.Length, 20, 150);
        foreach (var k in new[] { "patient_active", "patient_desactive_maintenance", "patient_desactive_conformite", "patient_delais", "patient_signalement_confirme", "patient_signalement_infirme", "patient_recours_accepte", "patient_recours_rejete" })
            Assert.InRange(Messages.Reussite(k)!.Length, 20, 125);
    }

    // ------------------------------------------------------------------ libellés et listes fermées

    [Fact]
    public void Listes_fermees_des_filtres()
    {
        Assert.Equal("ouvert", PatientsLibelles.EtatSignalement("ouvert"));
        Assert.Null(PatientsLibelles.EtatSignalement("x' OR 1=1"));
        Assert.Null(PatientsLibelles.EtatSignalement(""));
        Assert.Equal("rejete", PatientsLibelles.EtatRecours("rejete"));
        Assert.Null(PatientsLibelles.EtatRecours("ouvert; drop"));
        Assert.Equal("cloture", PatientsLibelles.TypeSanction("cloture"));
        Assert.Null(PatientsLibelles.TypeSanction("autre"));
        Assert.Equal(["cloture", "suspension_signalement", "blocage_signalement", "suspension_reservations", "rappel", "dernier"], PatientsLibelles.TypesSanction.Select(t => t.Cle));
        // Les types de la base sont ceux de l'écran
        var sql = Sql("091_patient_ordonnance_reservation.sql");
        Assert.Contains("CHECK (type IN ('rappel', 'dernier', 'cloture', 'suspension_signalement', 'blocage_signalement'))", sql);
        Assert.Contains("CHECK (type IN ('rappel', 'dernier', 'cloture', 'suspension_signalement', 'blocage_signalement', 'suspension_reservations'))", Sql("096_patient_ticket_non_retiree.sql"));   // + réservations suspendues (096)
        Assert.Contains("etat IN ('ouvert', 'confirme', 'infirme')", sql);
        Assert.Contains("etat IN ('ouvert', 'accepte', 'rejete')", sql);
    }

    [Fact]
    public void Etats_motifs_et_types_libelles_sans_valeur_brute()
    {
        Assert.Equal("À décider", PatientsLibelles.LibelleEtatSignalement("ouvert"));
        Assert.Equal("Confirmé", PatientsLibelles.LibelleEtatSignalement("confirme"));
        Assert.Equal("Infirmé", PatientsLibelles.LibelleEtatSignalement("infirme"));
        Assert.Equal("À trancher", PatientsLibelles.LibelleEtatRecours("ouvert"));
        Assert.Equal("Accepté", PatientsLibelles.LibelleEtatRecours("accepte"));
        Assert.Equal("Aucun", PatientsLibelles.LibelleRecoursDeSanction(null));
        Assert.Equal("Falsification", PatientsLibelles.LibelleMotifSignalement("falsification"));
        Assert.Equal("Clôture du compte", PatientsLibelles.LibelleTypeSanction("cloture"));
        foreach (var t in new[] { "dossier", "code", "message", "sanction", "sanction_levee", "effacement", "activation", "recours" })
            Assert.NotEqual(t, PatientsLibelles.LibelleTypeRelais(t));
        // Les types du relais sont ceux de la base
        var sql = Sql("091_patient_ordonnance_reservation.sql");
        Assert.Contains("('dossier', 'code', 'message', 'sanction', 'sanction_levee', 'effacement', 'activation', 'recours')", sql);
    }

    [Fact]
    public void Etat_d_une_sanction_levee_en_cours_ou_terminee()
    {
        var maintenant = new DateTime(2026, 12, 4, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal("Levée", PatientsLibelles.EtatSanction(maintenant.AddDays(-1), maintenant.AddYears(2), maintenant));
        Assert.Equal("En cours", PatientsLibelles.EtatSanction(null, null, maintenant));
        Assert.Equal("En cours", PatientsLibelles.EtatSanction(null, maintenant.AddDays(1), maintenant));
        Assert.Equal("Terminée", PatientsLibelles.EtatSanction(null, maintenant.AddDays(-1), maintenant));
    }

    [Fact]
    public void Wilaya_toujours_avec_son_nom_et_durees_en_annees_rondes()
    {
        Assert.Equal("16 · Alger", PatientsLibelles.Wilaya("16", "Alger"));
        Assert.Equal("16", PatientsLibelles.Wilaya("16", null));   // référentiel non lu : le code reste, jamais un nom inventé
        Assert.Equal("—", PatientsLibelles.Wilaya(null, null));
        Assert.Equal("2 ans", PatientsLibelles.Duree(730));
        Assert.Equal("1 an", PatientsLibelles.Duree(365));
        Assert.Equal("90 jours", PatientsLibelles.Duree(90));
        Assert.Equal("400 jours", PatientsLibelles.Duree(400));
        Assert.Contains("PatientsLibelles.Wilaya(Table.Valeur(l, \"wilaya_code\"), Table.Valeur(l, \"wilaya_nom\"))", Page("PatientsSignalements"));
    }

    [Fact]
    public void Charte_paragraphes_gardes_et_saisie_longue_gardee_en_entier()
    {
        Assert.Equal("a\n\nb", ActionsPatients.Paragraphes("  a\r\n\r\nb \r\n"));
        Assert.Equal("a\nb", ActionsPatients.Paragraphes("a\rb"));
        Assert.Null(ActionsPatients.Paragraphes(null));
        var saisies = new SaisiesGardees(TimeProvider.System);
        var longue = new string('x', 15_000);
        var champs = new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { ["charte_fr"] = longue, ["texte"] = longue, ["formulaire"] = "patients-charte" };
        var reference = saisies.Garder(7, "/patients/charte", "patients-charte", champs);
        var lue = saisies.Lire(reference, 7, "/patients/charte");
        Assert.Equal(15_000, lue.Texte("patients-charte", "charte_fr")!.Length);   // la charte n'est pas tronquée
        Assert.Equal(1100, lue.Texte("patients-charte", "texte")!.Length);          // les autres textes gardent leur limite
        var tropLongue = saisies.Lire(saisies.Garder(7, "/patients/charte", "patients-charte", new Dictionary<string, Microsoft.Extensions.Primitives.StringValues> { ["charte_fr"] = new string('y', 25_000) }), 7, "/patients/charte");
        Assert.Equal(20_000, tropLongue.Texte("patients-charte", "charte_fr")!.Length);   // au-delà de la limite de la base, la saisie reste bornée
    }

    [Fact]
    public void Retour_d_une_decision_garde_la_page_et_retire_la_fenetre()
    {
        Assert.Equal("/patients/signalements?etat=ouvert&page=2",
            RetourEcran.Origine("/patients/signalements?etat=ouvert&page=2&decider=5&fenetre=decider&erreur=x&s=ab", ActionsPatients.PageSignalements, "/patients/signalements?page=1"));
        Assert.Equal("/patients/signalements?page=1", RetourEcran.Origine("//autre.example/x", ActionsPatients.PageSignalements, "/patients/signalements?page=1"));
        Assert.Equal("/patients/recours?etat=ouvert", RetourEcran.Origine("/patients/recours?etat=ouvert&decider=9&fenetre=decider", ActionsPatients.PageRecours, "/patients/recours?page=1"));
        Assert.Equal("/patients/recours?page=1", RetourEcran.Origine("/patients/signalements?etat=ouvert", ActionsPatients.PageRecours, "/patients/recours?page=1"));
    }

    // ------------------------------------------------------------------ tuiles : chacune mène à un écran réel permis à l'éditeur

    [Fact]
    public void Chaque_tuile_de_l_accueil_mene_a_un_ecran_reel_permis_a_l_editeur_jamais_au_titulaire()
    {
        var accueil = Page("Patients");
        var tuiles = Regex.Matches(accueil, @"<TuileTableau\b[^>]*", RegexOptions.Singleline).Select(m => m.Value).ToList();
        Assert.Equal(12, tuiles.Count);   // dont « Non retirées » (ticket de préparation, 2026-12-05)
        foreach (var t in tuiles) Assert.Contains("Lien=", t);
        var liens = Regex.Matches(accueil, @"new LienTuile\(""([^""]+)"", ""([^""]+)""\)").ToList();
        Assert.Equal(tuiles.Count, liens.Count);
        foreach (Match l in liens)
        {
            var chemin = "/" + l.Groups[1].Value.Split('?')[0];
            Assert.Contains(chemin, Ecrans);
            Assert.Null(ControleAcces.Redirection(chemin, S("editeur")));
            Assert.Equal("/acces-refuse", ControleAcces.Redirection(chemin, S("titulaire")));
            Assert.False(string.IsNullOrWhiteSpace(l.Groups[2].Value));
        }
        // Les filtres des tuiles sont des états de la liste fermée
        Assert.Contains("patients/signalements?etat=ouvert", accueil);
        Assert.Contains("patients/signalements?etat=infirme", accueil);
        Assert.Contains("patients/recours?etat=ouvert", accueil);
        foreach (var f in Regex.Matches(accueil, @"\?etat=([a-z]+)").Select(m => m.Groups[1].Value)) Assert.True(f is "ouvert" or "infirme");
    }

    [Fact]
    public void Interrupteur_coupe_par_defaut_cinq_cases_obligatoires_et_code_exige()
    {
        var sql = Sql("091_patient_ordonnance_reservation.sql");
        Assert.Matches(@"active\s+boolean\s+NOT NULL DEFAULT false", sql);
        var page = Page("Patients");
        Assert.Contains("name=\"active\" value=\"oui\"", page);   // le formulaire d'ouverture n'envoie jamais « non » : la coupure a son action
        foreach (var c in new[] { "r1", "r4", "r7", "juriste", "anpdp" }) Assert.Matches($"name=\"{c}\" value=\"oui\" required", page);
        Assert.Contains("<ChampCode ", page);
        var action = File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Points", "ActionsPatients.cs"));
        foreach (var c in new[] { "r1", "r4", "r7", "juriste", "anpdp" }) Assert.Contains($"{c} == \"oui\"", action);
    }

    [Fact]
    public void Coupure_avec_motif_obligatoire_maintenance_ou_conformite_et_cases_relues_apres_maintenance()
    {
        var page = Page("Patients");
        // Fenêtre de coupure : deux motifs obligatoires (radio required), code, saisie gardée
        Assert.Matches("name=\"motif\" value=\"maintenance\" required", page);
        Assert.Matches("name=\"motif\" value=\"conformite\" required", page);
        Assert.Contains("Formulaire=\"patients-couper\"", page);
        Assert.Contains("FenetreFormulaire.Ouverte(Fenetre, \"couper\", Saisie, \"patients-couper\")", page);
        Assert.Contains("action=\"actions/patients/couper\"", page);
        // Après une coupure pour maintenance, les cinq cases se rouvrent cochées (valeurs enregistrées) ; après un refus, la saisie gardée
        Assert.Equal(5, Regex.Matches(page, @"checked=""@Case\(").Count);
        var action = File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Points", "ActionsPatients.cs"));
        Assert.Contains("motif is \"maintenance\" or \"conformite\" ? motif : null", action);
        Assert.Contains("patient_desactive_maintenance", action);
        Assert.Contains("patient_desactive_conformite", action);
        Assert.Contains("cloud_ecran_patient_couper", File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Donnees", "DepotEcrans.cs")));
        var sql = Sql("094_patient_coupure_motif.sql");
        Assert.Contains("p_motif NOT IN ('maintenance', 'conformite')", sql);
        // Contrôles de forme avant le code ; motif journalisé ; la coupure ne modifie aucune table de plus que le réglage de l'éditeur
        Assert.True(sql.IndexOf("'format'", StringComparison.Ordinal) < sql.IndexOf("cloud_ecran_controler_code", StringComparison.Ordinal));
        Assert.Contains("'desactive:' || p_motif", sql);
        Assert.True(File.Exists(Racine("database", "migration", "cloud", "retour", "094_patient_coupure_motif_retour.sql")));
        Assert.True(File.Exists(Racine("database", "migration", "cloud", "tests", "094_patient_coupure_motif_tests.sql")));
    }

    // ------------------------------------------------------------------ dépôt : fonctions de l'éditeur seulement

    [Fact]
    public void Depot_n_appelle_que_des_fonctions_patient_de_l_editeur_dont_les_droits_sont_au_role_des_ecrans()
    {
        var depot = File.ReadAllText(Racine("src", "Pharma.Cloud.Web", "Donnees", "DepotEcrans.cs"));
        var appels = Regex.Matches(depot, @"cloud_ecran_patient_[a-z_]+").Select(m => m.Value).Distinct().Order().ToList();
        Assert.Equal(13, appels.Count);   // 11 du script 091 + cloud_ecran_patient_couper (script 094) + cloud_ecran_patient_statistiques (script 100)
        var sql = Sql("091_patient_ordonnance_reservation.sql") + Sql("094_patient_coupure_motif.sql") + Sql("100_patient_statistiques.sql");
        foreach (var f in appels)
        {
            Assert.Matches(@"FUNCTION " + f + @"\(", sql);
            Assert.Matches(@"GRANT EXECUTE ON FUNCTION [^;]*" + f + @"\([^;]* TO pharma_cloud_ecrans;", sql);
            Assert.DoesNotMatch(@"GRANT EXECUTE ON FUNCTION [^;]*" + f + @"\([^;]* TO pharma_cloud_api;", sql);
            // Session de l'éditeur revérifiée par la base
            var corps = sql[sql.IndexOf("FUNCTION " + f + "(", StringComparison.Ordinal)..];
            Assert.Contains("cloud_ecran_editeur(p_empreinte_jeton)", corps[..corps.IndexOf("END $$;", StringComparison.Ordinal)]);
        }
        Assert.DoesNotContain("cloud_poste_patient_", depot);
        Assert.DoesNotMatch(@"FROM patient_", depot);
        // Aucune demande de ces écrans n'a de colonne de pseudonyme, de produit ou de photo
        foreach (var f in appels)
        {
            var corps = sql[sql.IndexOf("FUNCTION " + f + "(", StringComparison.Ordinal)..];
            var signature = corps[..corps.IndexOf("LANGUAGE", StringComparison.Ordinal)];
            Assert.DoesNotContain("pseudonyme", signature);
            Assert.DoesNotContain("contenu", signature);
            Assert.DoesNotContain("produit", signature);
        }
    }

    // ------------------------------------------------------------------ base jetable : toutes les fonctions par le dépôt, rôle des écrans

    private const string MotDePasse = "Essai-Ecrans-2026";

    private static async Task<(DepotEcrans Depot, string Empreinte, string Code, CodesSecondFacteur Codes, BaseCentraleJetable Base)> PreparerAsync(BaseCentraleJetable b)
    {
        var o = Guid.NewGuid();
        await b.ExecuterAsync("INSERT INTO officine (id, libelle) VALUES ($1, 'Essai patients')", o);
        await b.ExecuterAsync("SELECT cloud_compte_distant_creer('editeur.patients', 'Éditeur essai', 'editeur', $1, NULL, 'e@exemple.invalid', 'tests')", BCrypt.Net.BCrypt.HashPassword(MotDePasse, 12));
        await b.ExecuterAsync("UPDATE compte_distant SET mot_de_passe_provisoire = false WHERE identifiant = 'editeur.patients'");
        var source = NpgsqlDataSource.Create(b.ConnexionEcrans);
        var depot = new DepotEcrans(source);
        var ct = CancellationToken.None;
        var codes = new CodesSecondFacteur();
        var (compte, _) = await depot.DebutConnexionAsync("editeur.patients", ct);
        var j1 = Jetons.Nouveau();
        await depot.FinConnexionAsync(compte, true, Jetons.Empreinte(j1), ct);
        await depot.CreerCodeAsync(Jetons.Empreinte(j1), "connexion", codes.Empreinte("connexion", "111111")!, "fichier", null, ct);
        var j2 = Jetons.Nouveau();
        Assert.Equal(("ok", "ouverte"), await depot.ValiderCodeConnexionAsync(Jetons.Empreinte(j1), codes.Empreinte("connexion", "111111"), Jetons.Empreinte(j2), ct));
        return (depot, Jetons.Empreinte(j2), "", codes, b);
    }

    /// <summary>Code de confirmation de l'action « editeur » : demandé puis rendu sous forme d'empreinte (un code par action, usage unique).</summary>
    private static async Task<string> CodeAsync(DepotEcrans depot, string empreinte, CodesSecondFacteur codes, string chiffres, BaseCentraleJetable b)
    {
        await b.ExecuterAsync("DELETE FROM code_second_facteur");   // limite de 5 codes par quart d'heure : base jetable
        // La base garde l'empreinte seule du code ; l'action est notée à part, et l'empreinte « étiquetée » n'est formée qu'au contrôle (comme l'application)
        Assert.Equal("envoye", (await depot.CreerCodeAsync(empreinte, "action", codes.Empreinte(ActionsCode.ObjetEmpreinte(ActionsCode.Editeur), chiffres)!, "fichier", ActionsCode.Editeur, CancellationToken.None)).Statut);
        return codes.EmpreinteAction(ActionsCode.Editeur, chiffres)!;
    }

    [FactBaseCentrale]
    public async Task Base_toutes_les_fonctions_de_l_editeur_par_le_depot_avec_codes_bornes_et_decisions()
    {
        using var b = BaseCentraleJetable.Creer();
        Assert.NotNull(b);
        var (depot, jeton, _, codes, _) = await PreparerAsync(b);
        var ct = CancellationToken.None;
        var n = 100000;
        Task<string> Code() => CodeAsync(depot, jeton, codes, (++n).ToString(), b);

        // Lectures : une ligne d'état, aucune colonne de pseudonyme
        var etat = await depot.PatientsEtatAsync(jeton, ct);
        Assert.Single(etat.Lignes);
        Assert.Equal(false, etat.Valeur(etat.Lignes[0], "active"));
        Assert.Null(etat.Valeur(etat.Lignes[0], "charte_version_exigee"));
        foreach (var t in new[] { etat, await depot.PatientsChartesAsync(jeton, ct), await depot.PatientsSignalementsAsync(jeton, null, 1, 20, ct), await depot.PatientsRecoursAsync(jeton, null, 1, 20, ct),
                     await depot.PatientsSanctionsAsync(jeton, null, 1, 20, ct), await depot.PatientsRelaisAsync(jeton, ct) })
            Assert.DoesNotContain(t.Colonnes, c => c.Contains("pseudonyme", StringComparison.Ordinal));

        // Interrupteur : refusé sans charte, puis charte publiée, puis refusé sans une case, puis ouvert, puis coupé
        Assert.Equal("format", await depot.PatientsReglerAsync(jeton, null, true, true, true, true, true, "x", ct));
        Assert.Equal("charte", await depot.PatientsReglerAsync(jeton, true, true, true, true, true, true, "x", ct));
        var texte = "Charte Qarib de l'essai : trois langues, vingt caractères au moins.";
        Assert.Equal("texte", (await depot.PatientsCharteAsync(jeton, "court", texte, texte, false, "x", ct)));
        await Code();
        Assert.Equal("faux", await depot.PatientsCharteAsync(jeton, texte, texte, texte, false, codes.EmpreinteAction(ActionsCode.Editeur, "999999"), ct));
        var c1 = await Code();
        Assert.Equal("ok", await depot.PatientsCharteAsync(jeton, texte + "\n\nSecond paragraphe.", texte, texte, false, c1, ct));
        var chartes = await depot.PatientsChartesAsync(jeton, ct);
        Assert.Single(chartes.Lignes);
        Assert.Equal(1, chartes.Valeur(chartes.Lignes[0], "version"));
        Assert.Equal(true, chartes.Valeur(chartes.Lignes[0], "exigee"));
        Assert.Equal("identique", await depot.PatientsCharteAsync(jeton, texte + "\n\nSecond paragraphe.", texte, texte, false, "x", ct));
        Assert.Equal("conditions", await depot.PatientsReglerAsync(jeton, true, true, true, true, true, false, "x", ct));
        Assert.Equal("inchange", await depot.PatientsReglerAsync(jeton, false, false, false, false, false, false, "x", ct));
        Assert.Equal("ok", await depot.PatientsReglerAsync(jeton, true, true, true, true, true, true, await Code(), ct));
        etat = await depot.PatientsEtatAsync(jeton, ct);
        Assert.Equal(true, etat.Valeur(etat.Lignes[0], "active"));
        Assert.Equal("Éditeur essai", etat.Valeur(etat.Lignes[0], "active_par_libelle"));
        Assert.Equal("format", await depot.PatientsCouperAsync(jeton, null, "x", ct));
        Assert.Equal("format", await depot.PatientsCouperAsync(jeton, "autre", "x", ct));
        Assert.Equal("ok", await depot.PatientsCouperAsync(jeton, "maintenance", await Code(), ct));
        etat = await depot.PatientsEtatAsync(jeton, ct);
        Assert.Equal(false, etat.Valeur(etat.Lignes[0], "active"));
        Assert.Equal(true, etat.Valeur(etat.Lignes[0], "case_r1") is true && etat.Valeur(etat.Lignes[0], "case_anpdp") is true);   // maintenance : les cinq cases restent
        Assert.Equal("inchange", await depot.PatientsCouperAsync(jeton, "maintenance", "x", ct));
        Assert.Equal("ok", await depot.PatientsReglerAsync(jeton, true, true, true, true, true, true, await Code(), ct));   // réouverture avec le code
        Assert.Equal("ok", await depot.PatientsCouperAsync(jeton, "conformite", await Code(), ct));
        etat = await depot.PatientsEtatAsync(jeton, ct);
        Assert.Equal(false, etat.Valeur(etat.Lignes[0], "case_r1") is true || etat.Valeur(etat.Lignes[0], "case_anpdp") is true);   // conformité : tout effacé

        // Délais : tous les champs envoyés, bornes, format, inchangé, valeur enregistrée relue
        var valeurs = PatientsLibelles.Delais.ToDictionary(r => r.Cle, r => (int?)Convert.ToInt32(etat.Valeur(etat.Lignes[0], r.Cle)));
        Assert.Equal(25, valeurs.Count);   // 23 + les deux limites d'envoi (script 098)
        Assert.Equal("inchange", await depot.PatientsDelaisAsync(jeton, valeurs, "x", ct));
        var hors = new Dictionary<string, int?>(valeurs) { ["delai_choix_minutes"] = 999 };
        Assert.Equal("bornes", await depot.PatientsDelaisAsync(jeton, hors, "x", ct));
        var illisible = new Dictionary<string, int?>(valeurs) { ["delai_choix_minutes"] = null };
        Assert.Equal("format", await depot.PatientsDelaisAsync(jeton, illisible, "x", ct));
        var fermeture = new Dictionary<string, int?>(valeurs) { ["horaire_defaut_fin_min"] = valeurs["horaire_defaut_debut_min"] };
        Assert.Equal("bornes", await depot.PatientsDelaisAsync(jeton, fermeture, "x", ct));
        var nouveau = new Dictionary<string, int?>(valeurs) { ["delai_choix_minutes"] = 45, ["horaire_defaut_debut_min"] = 450, ["code_faux_max"] = 12 };
        Assert.Equal("ok", await depot.PatientsDelaisAsync(jeton, nouveau, await Code(), ct));
        etat = await depot.PatientsEtatAsync(jeton, ct);
        Assert.Equal(45, etat.Valeur(etat.Lignes[0], "delai_choix_minutes"));
        Assert.Equal(450, etat.Valeur(etat.Lignes[0], "horaire_defaut_debut_min"));
        Assert.Equal(12, etat.Valeur(etat.Lignes[0], "code_faux_max"));
        foreach (var r in PatientsLibelles.Delais) Assert.Equal(nouveau[r.Cle], Convert.ToInt32(etat.Valeur(etat.Lignes[0], r.Cle)));   // chaque réglage a le bon nom de colonne

        // Signalements : un ouvert, décision confirmée (blocage), un second infirmé (compté contre l'officine), décision déjà prise
        await b.ExecuterAsync("INSERT INTO patient_signalement (officine_id, employe_id, pseudonyme, motif, commentaire) SELECT id, 1, 'pseudonyme01', 'falsification', 'Signature différente de celle du médecin' FROM officine LIMIT 1");
        await b.ExecuterAsync("INSERT INTO patient_signalement (officine_id, employe_id, pseudonyme, motif, commentaire) SELECT id, 1, 'pseudonyme02', 'trafic', 'Ordonnance présentée plusieurs fois' FROM officine LIMIT 1");
        await b.ExecuterAsync("INSERT INTO patient_sanction (pseudonyme, type, signalement_id) SELECT pseudonyme, 'suspension_signalement', id FROM patient_signalement");
        var liste = await depot.PatientsSignalementsAsync(jeton, "ouvert", 1, 20, ct);
        Assert.Equal(2, liste.Total);
        Assert.Equal("Essai patients", liste.Valeur(liste.Lignes[0], "officine_nom"));
        var ids = liste.Lignes.Select(l => (long)liste.Valeur(l, "signalement_id")!).Order().ToList();
        Assert.Equal("format", await depot.PatientsSignalementDeciderAsync(jeton, ids[0], "peutetre", "Texte de la décision", "x", ct));
        Assert.Equal("format", await depot.PatientsSignalementDeciderAsync(jeton, ids[0], "confirme", "", "x", ct));
        Assert.Equal("inconnu", await depot.PatientsSignalementDeciderAsync(jeton, 987654321, "confirme", "Texte de la décision", "x", ct));
        Assert.Equal("ok", await depot.PatientsSignalementDeciderAsync(jeton, ids[0], "confirme", "Confirmé après vérification", await Code(), ct));
        Assert.Equal("deja", await depot.PatientsSignalementDeciderAsync(jeton, ids[0], "infirme", "Texte de la décision", "x", ct));
        Assert.Equal("ok", await depot.PatientsSignalementDeciderAsync(jeton, ids[1], "infirme", "Infirmé : ordonnance authentique", await Code(), ct));
        Assert.Equal(0, (await depot.PatientsSignalementsAsync(jeton, "ouvert", 1, 20, ct)).Total);
        var infirmes = await depot.PatientsSignalementsAsync(jeton, "infirme", 1, 20, ct);
        Assert.Single(infirmes.Lignes);
        Assert.Equal(1L, infirmes.Valeur(infirmes.Lignes[0], "signalements_infirmes"));
        var sanctions = await depot.PatientsSanctionsAsync(jeton, "blocage_signalement", 1, 20, ct);
        Assert.Single(sanctions.Lignes);
        Assert.NotNull(sanctions.Valeur(sanctions.Lignes[0], "fin"));
        var suspensions = await depot.PatientsSanctionsAsync(jeton, "suspension_signalement", 1, 20, ct);
        Assert.Equal(2, suspensions.Lignes.Count);
        Assert.All(suspensions.Lignes, l => Assert.NotNull(suspensions.Valeur(l, "levee_le")));   // la décision lève la suspension

        // Recours : déposé par le service patient, tranché par l'éditeur
        await b.ExecuterAsync("INSERT INTO patient_recours (sanction_id, pseudonyme, texte, echeance) SELECT id, pseudonyme, 'Je conteste cette décision', now() + interval '7 days' FROM patient_sanction WHERE type = 'blocage_signalement'");
        var recours = await depot.PatientsRecoursAsync(jeton, "ouvert", 1, 20, ct);
        Assert.Single(recours.Lignes);
        var idRecours = (long)recours.Valeur(recours.Lignes[0], "recours_id")!;
        Assert.Equal("blocage_signalement", recours.Valeur(recours.Lignes[0], "type_sanction"));
        Assert.Equal("format", await depot.PatientsRecoursDeciderAsync(jeton, idRecours, "accepte", "", "x", ct));
        Assert.Equal("inconnu", await depot.PatientsRecoursDeciderAsync(jeton, 987654321, "accepte", "Réponse motivée", "x", ct));
        Assert.Equal("ok", await depot.PatientsRecoursDeciderAsync(jeton, idRecours, "accepte", "Recours accepté : ordonnance confirmée", await Code(), ct));
        Assert.Equal("deja", await depot.PatientsRecoursDeciderAsync(jeton, idRecours, "rejete", "Réponse motivée", "x", ct));
        Assert.Equal(1, (await depot.PatientsRecoursAsync(jeton, "accepte", 1, 20, ct)).Total);
        var levees = await depot.PatientsSanctionsAsync(jeton, "blocage_signalement", 1, 20, ct);
        Assert.NotNull(levees.Valeur(levees.Lignes[0], "levee_le"));
        Assert.Equal("accepte", levees.Valeur(levees.Lignes[0], "recours_etat"));

        // Relais : nombres par type, jamais le contenu
        var relais = await depot.PatientsRelaisAsync(jeton, ct);
        Assert.Equal(["type_message", "en_attente", "accuses", "plus_ancien", "essais_max"], relais.Colonnes);
        Assert.Contains(relais.Lignes, l => relais.Valeur(l, "type_message") as string == "recours");
        Assert.Contains(relais.Lignes, l => relais.Valeur(l, "type_message") as string == "sanction_levee");

        // Rôle : une session de titulaire n'aurait aucun accès (les fonctions exigent l'éditeur) ; sans session, la base refuse
        await Assert.ThrowsAsync<PostgresException>(() => depot.PatientsEtatAsync("inconnue" + new string('a', 40), ct));
    }
}
