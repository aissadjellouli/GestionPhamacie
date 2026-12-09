namespace Pharma.Architecture.Tests;

/// <summary>
/// Caisse, maquette A (validée par le titulaire le 2026-12-01, docs/charte-graphique.md et docs/regles-metier.md) : une ligne patient,
/// le panier à gauche seul à défiler, la colonne Paiement à droite (montant reçu en vert, rendu en bronze, ENCAISSER toujours en bas),
/// une ligne d'informations en bas, le menu de la caisse repliable. Puis les écrans du central sans défilement (en-tête sur une ligne,
/// formulaires longs en fenêtre).
/// </summary>
public class CaisseMaquetteATests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([RacineDepot(), "src", .. chemin]));
    private static string Caisse() => Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor").Replace("\r\n", "\n");
    private static string Css() => Lire("Pharma.Desktop", "wwwroot", "css", "app.css").Replace("\r\n", "\n");

    [Fact]
    public void Ligne_patient_avec_pastilles_organisme_medecin_et_volet_cliquables()
    {
        var caisse = Caisse();
        var ligne = caisse[caisse.IndexOf("<section class=\"ligne-patient", StringComparison.Ordinal)..caisse.IndexOf("</section>\n\n        @* Fiche du nouveau patient", StringComparison.Ordinal)];
        Assert.Contains("data-champ=\"pastille_75_ans\"", ligne);
        Assert.Contains("data-champ=\"pastille_mc\"", ligne);
        Assert.Contains("data-champ=\"type_vente\"", ligne);           // « CNAS 100 % ▾ » : organisme, taux, reste, facture Chifa
        Assert.Contains("data-champ=\"etiquette_medecin\"", ligne);    // un clic : la recherche du médecin (F5 aussi)
        Assert.Contains("data-raccourci=\"medecin-ouvrir\"", ligne);
        Assert.Contains("data-champ=\"volet_ligne\"", ligne);          // « Volet Chifa scanné »
        Assert.Contains("data-champ=\"modifier_patient\"", ligne);     // fiche du patient en fenêtre
        // Sans patient : la recherche du patient sur la ligne (F6), « Nouveau patient » en fenêtre
        Assert.Contains("<ChoixPatient @key=\"cleSaisieClient\" Id=\"caisse-patient\" Cadre=\"false\" data-raccourci=\"patient\"", ligne);
        // Médecin exigé et absent : étiquette rouge, règles inchangées (RaisonBlocage, F12)
        Assert.Contains("etiquette-medecin @(MedecinManquant || DureeManquante || PorteurIncomplet ? \"exige\" : null)", ligne);
        Assert.Contains("(MedecinObligatoire ? \"Médecin à choisir (exigé)\" : \"Médecin (facultatif)\")", caisse);
        Assert.Contains(".etiquette-caisse.exige { border: 2px solid var(--urgent-vif); background: var(--urgent-fond); color: var(--urgent);", Css());
    }

    [Fact]
    public void Champs_exiges_des_panneaux_ouverts_par_F12_pour_la_bulle()
    {
        var caisse = Caisse();
        Assert.Contains("if (!alerterPatient && (alerterMedecin || alerterPorteur || alerterDuree)) OuvrirPanneau(\"medecin\");", caisse);
        Assert.Contains("else if (!alerterPatient && alerterChifa) OuvrirPanneau(\"type\");", caisse);
        // Les champs exigés gardent leur repère (data-champ) pour la bulle « À renseigner »
        foreach (var champ in new[] { "facture_chifa", "motif_sans_volet", "duree_traitement", "nom_medecin", "reste_a_charge", "facturee_chifa" })
            Assert.Contains($"data-champ=\"{champ}\"", caisse);
        // F5 : le panneau du médecin s'ouvre puis le curseur va dans la recherche
        Assert.Contains("document.querySelector('[data-raccourci=\"' + nom + '-ouvrir\"]')", Lire("Pharma.Desktop", "wwwroot", "js", "poste.js"));
    }

    [Fact]
    public void Nouveau_patient_et_nouveau_medecin_en_fenetre()
    {
        var caisse = Caisse();
        Assert.Contains("<div class=\"voile\" role=\"dialog\" aria-modal=\"true\" aria-labelledby=\"t-nouveau-patient\" @onkeydown=\"ToucheNouveauPatient\">", caisse);
        Assert.Contains("<div class=\"voile\" role=\"dialog\" aria-modal=\"true\" aria-labelledby=\"t-nouveau-medecin\">", caisse);
        Assert.DoesNotContain("sous-formulaire fiche-medecin large", caisse);   // plus de fiche sur toute la largeur de la caisse
    }

    [Fact]
    public void Paiement_recu_en_vert_rendu_en_bronze_et_encaisser_en_bas_dans_les_deux_themes()
    {
        var caisse = Caisse();
        var paiement = caisse[caisse.IndexOf("<!-- Paiement : totaux", StringComparison.Ordinal)..];
        Assert.Contains("<div class=\"champ champ-recu\">", paiement);
        Assert.Contains("<div class=\"rendu-bloc @(Rendu > 0 ? \"a-rendre\" : null)\" data-champ=\"rendu\">", paiement);
        // Raison du bouton grisé au-dessus d'ENCAISSER, le tout dans le pied de la colonne
        var pied = paiement[paiement.IndexOf("<div class=\"pied-paiement\">", StringComparison.Ordinal)..];
        Assert.True(pied.IndexOf("id=\"raison-encaisser\"", StringComparison.Ordinal) < pied.IndexOf("bouton-encaisser", StringComparison.Ordinal));
        var css = Css();
        Assert.Contains(".champ-recu #recu:not(.champ-invalide) { border: 2px solid var(--recu-trait); background: var(--recu-fond); color: var(--recu-texte); }", css);
        Assert.Contains("border: 2px solid var(--rendu-trait); background: var(--rendu-fond); color: var(--rendu-texte); }", css);
        Assert.Contains(".caisse-a .pied-paiement { margin-top: auto; position: sticky; bottom: 0;", css);
        // Couleurs de la maquette, thème clair puis sombre (deux blocs sombres : automatique et choisi)
        Assert.Contains("--rendu-texte: #6B3F14; --rendu-fond: #F6E6D4; --rendu-trait: #A86A32;", css);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(css, "--rendu-texte: #F0C08A; --rendu-fond: #3A2615; --rendu-trait: #A86A32;").Count);
        Assert.Contains("--recu-texte: #14532D; --recu-fond: #E3F4E8; --recu-trait: #1F7A43;", css);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(css, "--recu-texte: #9FF0B8; --recu-fond: #173B26; --recu-trait: #2F7A4A;").Count);
    }

    [Fact]
    public void Ligne_d_informations_regroupe_les_bandeaux_mais_pas_ce_qui_exige_une_action()
    {
        var caisse = Caisse();
        var infos = caisse[caisse.IndexOf("<footer class=\"ligne-infos\"", StringComparison.Ordinal)..caisse.IndexOf("</footer>", StringComparison.Ordinal)];
        foreach (var champ in new[] { "patients_a_prevenir", "volet_rattache", "catalogue_chifa" })
            Assert.Contains($"data-champ=\"{champ}\"", infos);
        // Revue n° 19 : session bientôt expirée et encaissement retardé au démarrage, en bandeau au-dessus du panier, jamais dans la ligne
        foreach (var champ in new[] { "session_bientot_expiree", "attente_encaissement" })
        {
            Assert.DoesNotContain($"data-champ=\"{champ}\"", infos);
            Assert.True(caisse.IndexOf($"data-champ=\"{champ}\"", StringComparison.Ordinal) < caisse.IndexOf("<section class=\"colonne-principale caisse-panier\"", StringComparison.Ordinal));
        }
        Assert.Contains("Ouvrir le détail", infos);
        // Consigne « en doute » : hors de la ligne d'informations, ne se ferme qu'avec ✕ ; renvoi en suspens et volet d'un autre assuré aussi
        Assert.Contains("@if (messageRetour is not null && messageRetour == MessagePanierEnDouteRendu)", caisse);
        Assert.Contains("@if (messageRetour is not null && messageRetour != MessagePanierEnDouteRendu)", infos);
        Assert.DoesNotContain("data-champ=\"renvoi_encaissement\"", infos);
        Assert.DoesNotContain("data-champ=\"assure_volet\"", infos);
    }

    [Fact]
    public void Ecran_de_vente_a_la_hauteur_de_la_fenetre_seul_le_panier_defile()
    {
        var js = Lire("Pharma.Desktop", "wwwroot", "js", "poste.js");
        Assert.Contains("const caisse = document.querySelector(\".caisse-a\");", js);
        Assert.Contains("const bas = (page ? parseFloat(getComputedStyle(page).paddingBottom) || 0 : 0) + BAS;", js);
        // BAS : barre d'état, plus le bandeau du bas quand il est affiché (sa place est réservée, il ne couvre plus l'écran)
        Assert.Contains("const BAS = BARRE_ETAT + (bandeauBas ? Math.ceil(bandeauBas.offsetHeight) : 0);", js);
        var css = Css();
        Assert.Contains(".caisse-a > .caisse-corps { flex: 1 1 auto; min-height: 0;", css);
        Assert.Contains("overflow-x: hidden; overflow-y: auto; gap: 7px;", css);   // colonne Paiement : jamais de défilement horizontal
    }

    [Fact]
    public void Menu_de_la_caisse_repliable_retenu_pour_l_employe()
    {
        var nav = Lire("Pharma.Desktop", "Composants", "Caisse", "NavCaisse.razor");
        Assert.Contains("protected override void OnParametersSet() => replie = !Etat.Ouvert(CleRepli, true, false, Nav.Uri);", nav);
        Assert.Contains("Etat.Choisir(CleRepli, !replie, Nav.Uri);", nav);   // EtatMenus : par employé, tant que le poste est ouvert
        Assert.Contains("<NavDomaine Libelle=\"Actions de caisse\" Classe=\"@(replie ? \"nav-replie\" : null)\" AvecRepli=\"false\">", nav);
        Assert.Contains("data-champ=\"replier_menu\"", nav);
        Assert.Contains("@Icone(adresse)<span class=\"libelle-nav\">@libelle</span>", nav);
        Assert.Contains(".page.avec-menu:has(> .nav-laterale.nav-replie) { --largeur-menu: 64px;", Css());
    }

    [Fact]
    public void Central_en_tete_sur_une_ligne_et_formulaires_longs_en_fenetre()
    {
        var mise = Lire("Pharma.Cloud.Web", "Composants", "Mise", "MiseEnPage.razor");
        Assert.Contains("<details class=\"utilisateur menu-compte\">", mise);
        Assert.Contains("id=\"form-deconnexion\"", mise);   // la déconnexion après inactivité (ecrans.js) garde son formulaire
        var css = Lire("Pharma.Cloud.Web", "wwwroot", "css", "app.css");
        Assert.Contains(".entete .entete-interieur { flex-wrap: nowrap; }", css);
        foreach (var (page, fenetre, formulaire) in new[]
        {
            ("FautesReseau.razor", "decider", "faute-decision"), ("DossiersReseau.razor", "decider", "dossier-decision"),
            ("Gardes.razor", "rejeter", "gardes-import-rejeter"), ("EntraideVotes.razor", "voter", "vote-voter"),
            ("EntraideVotes.razor", "repondre", "vote-repondre"), ("EntraideVotes.razor", "plainte", "plainte-porter"),
            ("EntraideVotes.razor", "faute", "faute-grave"),
        })
            Assert.Contains($"FenetreFormulaire.Ouverte(Fenetre, \"{fenetre}\", Saisie, \"{formulaire}\")",
                Lire("Pharma.Cloud.Web", "Composants", "Pages", page));
        Assert.Contains("window.location.assign(fermer.href);", Lire("Pharma.Cloud.Web", "wwwroot", "js", "ecrans.js"));   // Échap ferme
    }

    [Fact]
    public void Central_en_tete_sans_debordement_a_1536_px_boutons_de_44_px_et_nom_du_compte_coupe()
    {
        // Mesuré le 2026-12-01 : à 1 536 × 890, l'en-tête de l'éditeur (8 domaines) débordait de 65 px (domaines resserrés seulement sous 1 500 px)
        var css = Lire("Pharma.Cloud.Web", "wwwroot", "css", "app.css");
        Assert.Contains("@media (max-width: 1700px) {", css);
        Assert.DoesNotContain("@media (max-width: 1500px) {", css);
        Assert.Contains(".entete .nav a { min-height: 44px; box-sizing: border-box; }", css);
        Assert.Contains("min-height: 44px; padding: 7px 14px;", css);   // bouton du compte : 44 px (charte)
        Assert.Contains(".menu-compte { position: relative; display: block; flex: 0 1 auto; min-width: 110px; margin-left: auto; }", css);
        Assert.Contains(".menu-compte .nom-compte { overflow: hidden; text-overflow: ellipsis; white-space: nowrap; min-width: 0; }", css);
        Assert.Contains(".entete .marque { flex: 0 100 240px; min-width: 150px; }", css);   // la marque se réduit avant le compte
        var mise = Lire("Pharma.Cloud.Web", "Composants", "Mise", "MiseEnPage.razor");
        Assert.Contains("<summary title=\"@($\"{Session.Nom} · {Session.Identifiant}\")\">", mise);   // nom complet au survol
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
