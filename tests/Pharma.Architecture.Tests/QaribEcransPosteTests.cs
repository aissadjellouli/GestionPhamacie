using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Ordonnances Qarib au poste (lots E1 et E3) : accès par les droits « patients.* » (pas par le droit de vendre), pastille de la barre d'état, flux
/// « qarib_file », photo jamais gardée, jugement (bascule psychotrope, confirmation), saisie gardée après un refus, aucune liste déroulante propre
/// aux écrans, champs désignés par le serveur, jetons de la charte seulement.
/// </summary>
public partial class QaribEcransPosteTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));
    private static string Desktop(params string[] chemin) => Lire(["src", "Pharma.Desktop", .. chemin]);
    private static string Composant(string nom) => Desktop("Composants", "Qarib", nom);
    private static string Page(string nom) => Desktop("Composants", "Pages", nom);

    private static readonly string[] Composants = ["QaribPhoto.razor", "QaribLignes.razor", "QaribProposition.razor", "QaribComplements.razor", "QaribActivation.razor", "QaribReglage.razor", "QaribAccord.razor"];
    private static readonly string[] Pages = ["PatientsQarib.razor", "PatientsQaribJugement.razor", "AdminQarib.razor"];

    [Fact]
    public void Les_ecrans_s_ouvrent_avec_les_droits_patients_et_pas_avec_le_droit_de_vendre()
    {
        var acces = Desktop("Composants", "Mise", "AccesEcrans.cs");
        var qarib = acces.IndexOf("(\"patients/qarib\", [\"patients.consulter\", \"patients.completer\", \"patients.activer\"])", StringComparison.Ordinal);
        var general = acces.IndexOf("(\"patients\", [\"caisse.vendre\"])", StringComparison.Ordinal);
        Assert.True(qarib > 0 && general > qarib, "La règle « patients/qarib » doit précéder la règle générale du domaine (premier trouvé)");
        Assert.Contains("new(\"Ordonnances Qarib\", \"patients/qarib\", [\"patients/qarib\"], [\"patients.consulter\", \"patients.completer\", \"patients.activer\"])", Desktop("Services", "Domaines.cs"));
        var nav = Desktop("Composants", "Mise", "NavAdmin.razor");
        Assert.Contains("(\"admin/qarib\", \"patients.consulter\")", nav);
        Assert.Contains("new(\"Ordonnances Qarib\", \"admin/qarib\", \"patients.consulter\"", nav);   // sans « ) » : suivi des mots-clés de la recherche des Réglages (S1)
        Assert.Contains("[\"admin/qarib\"] = [(\"reglage\", ", nav);
        Assert.Contains("@page \"/patients/qarib\"", Page("PatientsQarib.razor"));
        Assert.Contains("@page \"/patients/qarib/{DossierId}\"", Page("PatientsQaribJugement.razor"));
        Assert.Contains("@page \"/admin/qarib\"", Page("AdminQarib.razor"));
    }

    [Fact]
    public void Chaque_ecran_verifie_son_droit_avant_d_afficher_son_contenu()
    {
        var file = Page("PatientsQarib.razor");
        Assert.Contains("Session.A(\"patients.completer\")", file);
        Assert.Contains("Session.A(\"patients.activer\")", file);
        var jugement = Page("PatientsQaribJugement.razor");
        Assert.True(jugement.IndexOf("!Session.A(\"patients.juger\")", StringComparison.Ordinal) is > 0 and var g && g < jugement.IndexOf("<QaribPhoto", StringComparison.Ordinal));
        Assert.Contains("Session.A(\"patients.signaler\")", jugement);
        var admin = Page("AdminQarib.razor");
        Assert.True(admin.IndexOf("!Session.A(\"patients.consulter\")", StringComparison.Ordinal) is > 0 and var a && a < admin.IndexOf("<QaribReglage", StringComparison.Ordinal));
        // Réglage, clé et accord : titulaire seulement (contrôlé aussi par le serveur)
        Assert.Contains("Session.A(\"role.titulaire\")", Composant("QaribReglage.razor"));
        Assert.Contains("Session.A(\"role.titulaire\")", Composant("QaribAccord.razor"));
    }

    [Fact]
    public void La_pastille_de_la_barre_est_lue_avec_les_compteurs_et_le_flux_porte_la_sorte_qarib_file()
    {
        var barre = Desktop("Composants", "Mise", "BarreEtat.razor");
        Assert.Contains("Session.A(\"patients.consulter\")", barre);
        Assert.Contains("Api.EtatQaribAsync()", barre);
        Assert.Contains("connecte ? qaribAJuger : null", barre);
        Assert.Contains("e.QaribAJuger is > 0", Desktop("Services", "PastillesBarre.cs"));
        Assert.Contains("\"qarib_file\"", Desktop("Services", "LectureFlux.cs"));
        // La file et les compléments se relisent au signal, sans attendre la minuterie
        Assert.Contains("Ecoute.Signal += SurSignal", Page("PatientsQarib.razor"));
        Assert.Contains("Ecoute.Signal -= SurSignal", Page("PatientsQarib.razor"));
        Assert.Contains("Ecoute.Signal += SurSignal", Composant("QaribComplements.razor"));
    }

    [Fact]
    public void La_photo_n_est_jamais_gardee_ni_dans_le_navigateur_ni_dans_un_fichier()
    {
        var tout = string.Concat(Composants.Select(Composant)) + string.Concat(Pages.Select(Page)) + Desktop("Services", "QaribPoste.cs");
        foreach (var interdit in new[] { "localStorage", "sessionStorage", "File.Write", "WriteAllBytes", "download=", "indexedDB", "FileStream", "SaveAs" })
            Assert.DoesNotContain(interdit, tout);
        var photo = Composant("QaribPhoto.razor");
        Assert.Contains("@oncontextmenu:preventDefault", photo);   // pas de « Enregistrer l'image sous… »
        Assert.Contains("draggable=\"false\"", photo);
        Assert.Contains("qarib-filigrane", photo);
        Assert.Contains("aria-label=\"Photo de l’ordonnance\"", photo);
        var jugement = Page("PatientsQaribJugement.razor");
        // Quittée = oubliée : la photo est vidée à la fermeture de l'écran et la prise est rendue
        var dispose = jugement[jugement.IndexOf("public void Dispose()", StringComparison.Ordinal)..];
        Assert.Contains("ordonnance = null;", dispose);
        Assert.Contains("RelacherDemandeQaribAsync", dispose);
        // Aucune donnée de santé en clair dans les journaux : aucune écriture de journal dans ces écrans
        Assert.DoesNotMatch(@"Console\.Write|Debug\.Write|ILogger|LogInformation|LogWarning|LogError", tout);
    }

    [Fact]
    public void Le_jugement_bascule_en_refus_psychotrope_et_exige_la_confirmation()
    {
        var j = Page("PatientsQaribJugement.razor");
        Assert.Contains("ControlerLignesQaribAsync", j);
        Assert.Contains("if (basculer) (mode, motif) = (\"refus\", MotifPsychotrope);", j);
        Assert.Contains("disabled=\"@(enCours || basculer)\"", j);   // « Conforme » inactif pendant la bascule
        Assert.Contains("data-champ=\"confirme\"", j);
        Assert.Contains("(motif == MotifPsychotrope && !confirme)", j);
        Assert.Contains("new JugementQaribRequete(false, motif, null, confirme)", j);
        Assert.Contains("new JugementQaribRequete(true, null, requete, false)", j);
        // Le jugement conforme n'est pas envoyé tant qu'un produit sensible est désigné
        Assert.Contains("disabled=\"@(enCours || lignes.Count == 0 || basculer)\"", j);
    }

    [Fact]
    public void Un_refus_du_serveur_ne_vide_ni_les_produits_ni_le_motif_ni_le_signalement()
    {
        var j = Page("PatientsQaribJugement.razor");
        var envoi = j[j.IndexOf("private async Task EnvoyerJugementAsync", StringComparison.Ordinal)..j.IndexOf("private Task ApresProposition", StringComparison.Ordinal)];
        Assert.True(envoi.IndexOf("if (r is null) { erreur", StringComparison.Ordinal) < envoi.IndexOf("termine = true;", StringComparison.Ordinal), "le refus doit sortir avant la fin du jugement");
        Assert.DoesNotContain("lignes.Clear()", envoi);
        Assert.DoesNotContain("motif = null", envoi);
        var signaler = j[j.IndexOf("private async Task SignalerAsync", StringComparison.Ordinal)..j.IndexOf("// La photo ne survit pas", StringComparison.Ordinal)];
        Assert.True(signaler.IndexOf("if (r is null) { erreurSignalement", StringComparison.Ordinal) < signaler.IndexOf("(signalement, termine, conformeFait, ordonnance, tenue)", StringComparison.Ordinal));
        Assert.DoesNotContain("commentaire = null", signaler);
        // Réglage : refus = saisie gardée ; mot de passe seul à ressaisir
        var reglage = Composant("QaribReglage.razor");
        Assert.True(reglage.IndexOf("if (refus is not null) { erreur = refus; return; }", StringComparison.Ordinal) < reglage.IndexOf("Saisie.Charger(Etat.Reglage with", StringComparison.Ordinal));
        Assert.Contains("motDePasse = null;", reglage);
        // Complément et activation : le complément choisi, le motif et le code scanné restent
        Assert.True(Composant("QaribComplements.razor").IndexOf("if (e is not null) { erreurReponse = e; return; }", StringComparison.Ordinal) > 0);
        var activation = Composant("QaribActivation.razor");
        Assert.Contains("if (e is not null || r is null) { erreur = e ?? RoutesQaribAbsentes.Message; return; }", activation);
        Assert.True(activation.IndexOf("if (e is not null) { erreur = e; return; }", StringComparison.Ordinal) < activation.IndexOf("(lue, qr) = (null, \"\")", StringComparison.Ordinal));
        // Accord : au refus seul le mot de passe est effacé
        var accord = Composant("QaribAccord.razor");
        var debut = accord.IndexOf("private async Task DonnerAsync", StringComparison.Ordinal);
        var bloc = accord[debut..accord.IndexOf("private void OuvrirRetrait", StringComparison.Ordinal)];
        Assert.True(bloc.IndexOf("motDePasse = null;", StringComparison.Ordinal) < bloc.IndexOf("if (e is not null)", StringComparison.Ordinal));
        Assert.True(bloc.IndexOf("if (e is not null)", StringComparison.Ordinal) < bloc.IndexOf("(accepte, charte", StringComparison.Ordinal));
    }

    [Fact]
    public void L_activation_affiche_le_prenom_et_quatre_chiffres_jamais_le_numero_entier()
    {
        var activation = Composant("QaribActivation.razor");
        Assert.Contains("lue.Prenom", activation);
        Assert.Contains("lue.QuatreDerniers", activation);
        Assert.DoesNotContain("Telephone", activation);
        Assert.DoesNotContain("Numero", activation);
        Assert.Contains("data-champ=\"qr\"", activation);
        Assert.Contains("@onkeydown=\"ToucheAsync\"", activation);   // la douchette termine par Entrée
        // Aucun téléphone ni donnée de santé dans la file : pseudonyme et prénom seulement
        var file = Page("PatientsQarib.razor");
        Assert.DoesNotContain("elephone", file);
        Assert.Contains("d.Pseudonyme", file);
    }

    [Fact]
    public void Les_complements_ne_montrent_jamais_la_photo_et_les_wilayas_sont_code_et_nom()
    {
        Assert.DoesNotContain("QaribPhoto", Composant("QaribComplements.razor"));
        Assert.DoesNotContain("ImageDemandeQaribAsync", Composant("QaribComplements.razor"));
        Assert.Contains("La photo de l’ordonnance ne vous est jamais montrée.", Composant("QaribComplements.razor"));
        var prop = Composant("QaribProposition.razor");
        Assert.Contains("o.WilayaCode.ToString(\"00\") · @o.WilayaNom", prop);
        Assert.Contains("{o.WilayaCode:00} · {o.WilayaNom}", prop);
    }

    [Fact]
    public void Les_tableaux_sont_pagines_et_les_valeurs_bornees_sont_des_boutons_radio()
    {
        // Listes déroulantes : seulement celle du pied de pagination commun (Pagination)
        foreach (var f in Composants) Assert.DoesNotContain("<select", Composant(f));
        foreach (var f in Pages) Assert.DoesNotContain("<select", Page(f));
        var tableaux = new[] { (Page("PatientsQarib.razor"), "Pages des ordonnances"), (Composant("QaribComplements.razor"), "Pages des compléments"), (Composant("QaribProposition.razor"), "Pages des officines proposables") };
        foreach (var (source, libelle) in tableaux) Assert.Contains($"Libelle=\"{libelle}\"", source);
        Assert.Contains("role=\"radiogroup\" aria-label=\"Filtrer par état\"", Page("PatientsQarib.razor"));
        Assert.Contains("role=\"radiogroup\" aria-label=\"Motif du refus\"", Page("PatientsQaribJugement.razor"));
        Assert.Contains("role=\"radiogroup\" aria-label=\"Motif du signalement\"", Page("PatientsQaribJugement.razor"));
        Assert.Contains("role=\"radiogroup\" aria-label=\"Motif du refus\"", Composant("QaribComplements.razor"));
    }

    [Fact]
    public void Les_champs_designes_par_le_serveur_ont_leur_data_champ()
    {
        var tout = string.Concat(Composants.Select(Composant)) + string.Concat(Pages.Select(Page));
        // Refus du serveur de l'API locale Qarib (« champ » de l'erreur) : lignes, motif, confirme, active, charte, cle ; plus délai, réserve et commentaire (lot L1)
        foreach (var champ in new[] { "lignes", "motif", "confirme", "active", "charte", "cle", "delai", "reserve", "commentaire", "mot_de_passe" })
            Assert.Contains($"data-champ=\"{champ}\"", tout);
    }

    [Fact]
    public void Chaque_champ_obligatoire_des_ecrans_Qarib_peut_passer_en_rouge()
    {
        foreach (var source in Composants.Select(Composant))
            foreach (Match libelle in LibelleRequis().Matches(source))
            {
                var id = libelle.Groups["id"].Value;
                var champ = Regex.Match(source, $@"<(?:input|textarea)\b[^>]*\bid=""{Regex.Escape(id)}""[^>]*>", RegexOptions.Singleline);
                Assert.True(champ.Success && (champ.Value.Contains("aria-invalid") || champ.Value.Contains("data-champ")), $"champ « {id} » sans aria-invalid ni data-champ");
            }
    }

    [Fact]
    public void Les_styles_Qarib_n_emploient_que_les_jetons_de_la_charte()
    {
        var css = Desktop("wwwroot", "css", "app.css");
        var debut = css.IndexOf("Ordonnances Qarib (lots E1 et E3)", StringComparison.Ordinal);
        Assert.True(debut > 0);
        var bloc = css[debut..];
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b", bloc);
        Assert.DoesNotContain("rgb(", bloc);
        // Écran fixe : aucun défilement de page propre aux écrans (le cadre de la photo et les tableaux défilent dans leur cadre)
        Assert.DoesNotContain("overflow-y: scroll", bloc);
    }

    [Fact]
    public void Les_routes_non_encore_servies_sont_declarees_dans_un_seul_fichier_et_dites_en_clair()
    {
        var contrat = Desktop("Services", "QaribComplements.cs");
        Assert.Contains("CONTRAT À VÉRIFIER", contrat);
        Assert.Contains("pas encore disponible", contrat);
        var api = Desktop("Services", "ApiClient.cs");
        foreach (var route in new[] { "officines-proposables", "/proposer", "qarib/complements", "activation/lire", "activation/decider" })
            Assert.Contains(route, api);
        Assert.Contains("RoutesQaribAbsentes.Traduire", api);
    }

    [GeneratedRegex(@"<label\b(?=[^>]*\bclass=""[^""]*\brequis\b)[^>]*\bfor=""(?<id>[^""]+)""[^>]*>", RegexOptions.Singleline)] private static partial Regex LibelleRequis();
}
