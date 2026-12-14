using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Écran poste « Pilotage › Tracodex Qarib » (lot 5, 2026-12-06) : route /pilotage-qarib, pack Pilotage (vérifié par l'API) et droits
/// « role.titulaire » ou « rapports.ventes », aucun style en ligne, tuiles cliquables vers le détail, aucune donnée du patient affichée,
/// explications de l'attribution partielle et des noms réservés au titulaire.
/// </summary>
public class PilotageQaribEcranTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", .. chemin]));

    private static string Page() => Lire("Composants", "Pages", "PilotageQarib.razor");

    [Fact]
    public void La_page_a_sa_route_et_ses_entrees_dans_le_menu_Pilotage_avec_les_bons_droits()
    {
        Assert.StartsWith("@page \"/pilotage-qarib\"", Page());
        var domaines = Lire("Services", "Domaines.cs");
        var pilotage = domaines[domaines.IndexOf("new(\"pilotage\", \"Pilotage\"", StringComparison.Ordinal)..];
        Assert.Contains("new(\"Tracodex Qarib\", \"pilotage-qarib\", [\"pilotage-qarib\"], [\"role.titulaire\", \"rapports.ventes\"])", pilotage);
        Assert.Contains("(\"pilotage-qarib\", [\"role.titulaire\", \"rapports.ventes\"])", Lire("Composants", "Mise", "AccesEcrans.cs"));
        Assert.Contains("\"pilotage-qarib\" => \"Tracodex Qarib\"", Lire("Services", "HistoriqueNavigation.cs"));
        // Pack Pilotage : option signalée sans lecture seule (l'API refuse sans le pack) ; la route de l'API l'exige aussi
        Assert.Contains("<OptionNonIncluse Pack=\"E\" />", Page());
        Assert.DoesNotContain("LectureSeule", Page());
        // Menu de gauche du domaine Pilotage
        Assert.Contains("<div class=\"page avec-menu qarib-stat\">", Page());
        Assert.Contains("<NavDomaine ", Page());
        Assert.Contains("PacksOffre.Pilotage", File.ReadAllText(Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Api", "Endpoints", "PilotageQaribEndpoints.cs")));
    }

    [Fact]
    public void Le_client_http_appelle_les_deux_routes_du_contrat()
    {
        var api = Lire("Services", "ApiClient.cs");
        Assert.Contains("api/pilotage/qarib?", api);
        Assert.Contains("api/pilotage/qarib/detail?", api);
        Assert.Contains("StatistiquesQaribAsync(DateOnly du, DateOnly au, long? utilisateurId, string? grain)", api);
        Assert.Contains("DetailStatQaribAsync(string indicateur", api);
    }

    [Fact]
    public void Aucun_style_en_ligne_et_les_classes_sont_dans_app_css()
    {
        var page = Page();
        Assert.DoesNotContain("style=", page);
        var css = Lire("wwwroot", "css", "app.css");
        var classes = Regex.Matches(page, @"qarib-stat[\w-]*").Select(m => m.Value).ToHashSet();
        Assert.NotEmpty(classes);
        foreach (var c in classes) Assert.Contains("." + c, css);
        // Charte : variables de couleur seulement dans le bloc de l'écran (clair et sombre suivent les variables)
        var bloc = css[css.IndexOf("Statistiques Tracodex Qarib (lot 5", StringComparison.Ordinal)..];
        Assert.Empty(Regex.Matches(bloc, @":\s*#[0-9A-Fa-f]{3,8}\b"));
    }

    [Fact]
    public void Les_tuiles_de_l_entonnoir_sont_des_boutons_qui_ouvrent_le_detail_pagine_a_10_lignes()
    {
        var page = Page();
        Assert.Contains("class=\"tuile tuile-lien qarib-stat-tuile", page);
        Assert.Contains("aria-pressed=", page);
        foreach (var code in new[] { "recues", "conformes", "non_conformes", "signalees", "declinees", "reservees", "retirees", "annulees", "echues" })
            Assert.Contains($"(\"{code}\", ", page);
        Assert.Contains("<Pagination ", page);
        Assert.Contains("Pagination.TailleParDefaut", page);
        Assert.Contains("qarib-stat-detail-cadre", page);
        // Seul le tableau de détail défile
        var css = Lire("wwwroot", "css", "app.css");
        Assert.Matches(@"\.qarib-stat-detail-cadre \{[^}]*overflow: auto", css);
        Assert.Matches(@"\.page\.qarib-stat \{[^}]*overflow: hidden", css);
    }

    [Fact]
    public void Les_explications_et_mentions_obligatoires_sont_affichees()
    {
        var page = Page();
        Assert.Contains("Mise de côté sans prix ni engagement : la boîte reste en stock, pas une perte.", page);
        Assert.DoesNotContain("MontantAnnonce", page);   // aucun prix Qarib (2026-12-13)
        Assert.Contains("s.AttributionPartielle", page);
        Assert.Contains("n’ont pas d’employé", page);
        Assert.Contains("s.RejetsNominatifsMasques", page);
        Assert.Contains("réservés au titulaire", page);
        Assert.Contains("DonneesDepuis", page);
        // Colonne et listes d'employés seulement si l'API rend les noms
        Assert.Contains("@if (!s.RejetsNominatifsMasques) { <th scope=\"col\">Employé</th> }", page);
        Assert.Contains("Session.A(\"role.titulaire\")", page);
    }

    [Fact]
    public void Aucune_donnee_du_patient_n_est_affichee_et_les_montants_suivent_la_regle_DA()
    {
        var page = Page();
        foreach (var interdit in new[] { "pseudonyme", "Pseudonyme", "prenom", "Prenom", "Dossier", "DossierId", "PatientId", "photo" })
            Assert.DoesNotContain(interdit, page);
        // Tuiles et tableau de comparaison : DA sans décimales ; détail : 2 décimales
        Assert.DoesNotContain("MontantAnnonceNonVendu", page);   // aucun prix Qarib (2026-12-13) : plus de montant annoncé
        Assert.Contains("Libelles.Dinars(m, 2)", page);
        // Graphique : SVG simple, sans bibliothèque
        Assert.Contains("<svg class=\"qarib-stat-graphique\"", page);
        Assert.DoesNotContain("<script", page);
    }

    [Fact]
    public void Une_saisie_refusee_est_gardee_et_le_detail_ne_garde_que_la_derniere_demande()
    {
        var page = Page();
        // Période invalide ou refus de l'API : message sous la barre, champs et statistiques déjà affichées conservés
        Assert.Contains("if (au < du) { erreur =", page);
        Assert.Contains("if (s is null) { erreur = e; return; }", page);
        // Détail et pagination reprennent les critères du dernier chargement réussi, jamais la barre ; employé jamais envoyé au non-titulaire
        Assert.Contains("criteres.Du, criteres.Au, f.Employe ?? criteres.UtilisateurId", page);
        Assert.Contains("Session.A(\"role.titulaire\") ? utilisateurId : null", page);
        Assert.Contains("if (grainDemande is not null) grain = grainDemande;", page);
        Assert.DoesNotContain("du = default", page);
        Assert.Contains("if (demande != demandeDetail) return;", page);
        // Les codes de motif et d'auteur envoyés à l'API sont des codes courts (sans « : »)
        Assert.Contains("m.Code.Split(':', 2)", page);
    }
}
