using System.Text.RegularExpressions;
using Pharma.Cloud.Web.Donnees;
using Pharma.Cloud.Web.Points;

namespace Pharma.Cloud.Web.Tests;

/// <summary>
/// Version légère, étape 1, sous-lot 1c (scripts centraux 110 et 112) : écrans du TITULAIRE (officine légère dans « Mes officines », sa fiche et
/// ses services en lecture à la place du tableau de bord, menu sans « Retirer ») et courriels de changement envoyés au titulaire après chaque
/// changement réussi de l'éditeur (nature et motif seulement, sort noté au journal, avertissement à l'éditeur s'il n'est pas parti).
/// </summary>
public class LegereTitulaireTests
{
    private static readonly Guid Legere = Guid.Parse("0c6f4d47-8c1d-4f68-9a52-0e2d3b9a1f10");
    private static readonly Guid Equipee = Guid.Parse("1d7a5e58-9d2e-4a79-8b63-1f3e4cab2a21");

    private static string Racine(params string[] chemin) => Path.Combine([Depot.Racine(), .. chemin]);
    private static string Source(params string[] chemin) => File.ReadAllText(Racine(["src", "Pharma.Cloud.Web", .. chemin]));
    private static string Script(string nom) => File.ReadAllText(Racine("database", "migration", "cloud", nom));

    private static TableEcran ListeTitulaire() => new(
        ["id", "libelle", "etat", "rattachee_le", "droits", "dernier_contact", "en_retard"],
        [
            [Legere, "Pharmacie légère", "en_attente", DateTime.UtcNow, "consulter", null, false],
            [Equipee, "Pharmacie équipée", "active", DateTime.UtcNow, "consulter,ordres", DateTime.UtcNow.AddDays(-2), true],
        ], 2);

    [Fact]
    public void Mes_officines_montre_l_etat_propre_d_une_officine_legere_marque_version_legere()
    {
        var t = LegereLibelles.PourTitulaire(ListeTitulaire(), new Dictionary<Guid, string> { [Legere] = "suspendue" });
        Assert.Equal(ListeTitulaire().Colonnes, t.Colonnes);   // aucune colonne de plus
        var legere = t.Lignes[0];
        var equipee = t.Lignes[1];
        Assert.Equal("Version légère · suspendue", Rubriques.Afficher("etat", t.Valeur(legere, "etat")));   // jamais « en attente d'activation »
        Assert.Null(t.Valeur(legere, "dernier_contact"));
        Assert.Equal(false, t.Valeur(legere, "en_retard"));
        // Officine équipée : inchangée
        Assert.Equal("active", t.Valeur(equipee, "etat"));
        Assert.Equal(true, t.Valeur(equipee, "en_retard"));
        foreach (var (cle, _) in LegereLibelles.Etats)
            Assert.True(Rubriques.Etats.ContainsKey(LegereLibelles.EtatListe(cle)), cle);
    }

    [Fact]
    public void L_officine_legere_ouvre_sa_fiche_et_ses_services_a_la_place_du_tableau_de_bord()
    {
        var tableau = Source("Composants", "Pages", "TableauBord.razor");
        Assert.Contains("<FicheLegereTitulaire Id=\"@Id\" />", tableau);
        // Le tableau de bord n'est pas lu (ni noté au journal) pour une officine légère
        Assert.True(tableau.IndexOf("if (Legere) return;", StringComparison.Ordinal) < tableau.IndexOf("Depot.TitulaireTableauAsync", StringComparison.Ordinal));
        var fiche = Source("Composants", "Partages", "FicheLegereTitulaire.razor");
        Assert.Contains("Depot.TitulaireLegereAsync", fiche);
        Assert.Contains("Depot.TitulaireLegereServicesAsync", fiche);
        // Fiche et services en lecture seule (décision B3) : seuls formulaires permis, ceux du passage au logiciel complet (script 115 :
        // « Plus tard », cookie seul ; demande de démonstration, aucune donnée de l'officine modifiée)
        var actions = System.Text.RegularExpressions.Regex.Matches(fiche, @"<form method=""post"" action=""([^""]+)""").Select(m => m.Groups[1].Value).Order();
        Assert.Equal(["actions/mes-officines/passage/demander", "actions/mes-officines/passage/plus-tard"], actions);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(fiche, "<form").Count);
        Assert.Contains("LegereLibelles.PourTitulaire(", Source("Composants", "Pages", "MesOfficines.razor"));
    }

    [Fact]
    public void Le_menu_d_une_officine_legere_n_a_ni_tableau_de_bord_ni_retrait()
    {
        var mise = Source("Composants", "Mise", "MiseEnPage.razor");
        Assert.Contains("Info.Legere ? \"Fiche et services\" : \"Tableau de bord\"", mise);
        Assert.Contains("@if (!Info.Legere)", mise);
        Assert.Contains("Depot.TitulaireLegereEtatsAsync", mise);
        var retirer = Source("Composants", "Pages", "RetirerOfficine.razor");
        var bloc = retirer[retirer.IndexOf("else if (Legere)", StringComparison.Ordinal)..retirer.IndexOf("    else\n", retirer.IndexOf("else if (Legere)", StringComparison.Ordinal), StringComparison.Ordinal)];
        Assert.DoesNotContain("<form", bloc);
        Assert.False(new InfoOfficine("x", "consulter").Legere);
    }

    [Fact]
    public void Les_services_et_leurs_etats_correspondent_a_la_base()
    {
        var socle = Script("110_version_legere_socle.sql");
        var insertion = socle[socle.IndexOf("INSERT INTO legere_service (service, libelle, ordre) VALUES", StringComparison.Ordinal)..];
        insertion = insertion[..insertion.IndexOf("ON CONFLICT", StringComparison.Ordinal)];
        var base_ = Regex.Matches(insertion, @"\('([a-z_]+)', '((?:[^']|'')+)', \d+\)").Select(m => (m.Groups[1].Value, m.Groups[2].Value.Replace("''", "'"))).ToArray();
        Assert.Equal(base_, LegereLibelles.Services);
        var etats = Regex.Matches(socle, @"THEN '(ouvert|suspendu|a_venir)'|ELSE '(suspendu)'").Select(m => m.Groups[1].Value + m.Groups[2].Value).Distinct().Order();
        Assert.Equal(LegereLibelles.EtatsTitulaire.Select(e => e.Cle).Order(), etats);
    }

    [Fact]
    public void Les_courriels_disent_le_changement_et_le_motif_sans_donnee_d_un_tiers()
    {
        AvisLegereTexte[] textes =
        [
            AvisLegere.Fiche("Pharmacie Essai", "https://central.exemple", "adresse corrigée"),
            AvisLegere.Etat("Pharmacie Essai", "https://central.exemple", "suspendue", "impayé"),
            AvisLegere.Etat("Pharmacie Essai", "https://central.exemple", "resiliee", "demande du titulaire"),
            AvisLegere.Service("Pharmacie Essai", null, "reseaux", true, "ouverture"),
            AvisLegere.General("Pharmacie Essai", "https://central.exemple/", "gardes", false, "maintenance"),
        ];
        Assert.Equal(["fiche", "etat", "etat", "service", "general"], textes.Select(t => t.Sujet));
        Assert.All(textes, t => Assert.Contains("Pharmacie Essai", t.Corps));
        Assert.All(textes, t => Assert.Contains("Motif : ", t.Corps));
        Assert.All(textes, t => Assert.DoesNotContain("@", t.Corps));   // aucune adresse de courriel
        Assert.Contains("suspendue", textes[1].Objet);
        Assert.Contains("https://central.exemple/mes-officines", textes[0].Corps);
        Assert.DoesNotContain("mes-officines", textes[2].Corps);          // résiliée : plus d'accès, aucun lien
        Assert.DoesNotContain("https://", textes[3].Corps);               // adresse des écrans non réglée : aucun lien
        Assert.Contains("Réseaux d'officines", textes[3].Objet);
        Assert.Contains("https://central.exemple/mes-officines", textes[4].Corps);
        Assert.Contains("toutes les officines", textes[4].Corps);
    }

    [Fact]
    public void Le_courriel_ne_part_qu_apres_un_changement_reussi_et_son_echec_est_signale()
    {
        var actions = Source("Points", "ActionsLegere.cs");
        Assert.Equal(3, Regex.Matches(actions, @"statut == ""ok""[^;]*\?\s*await AvisLegere\.EnvoyerAsync\(", RegexOptions.Singleline).Count);
        Assert.Equal("&avis=echec", ActionsLegere.AvisParametre("echec"));
        Assert.Equal("&avis=sans_reglage", ActionsLegere.AvisParametre("sans_reglage"));
        Assert.Equal("", ActionsLegere.AvisParametre("ok"));
        Assert.Equal("", ActionsLegere.AvisParametre("aucun"));
        Assert.Equal("", ActionsLegere.AvisParametre("<script>"));
        Assert.Equal("/legeres?page=2", ActionsLegere.ListeSans("/legeres?page=2&avis=echec&officine=x&rubrique=fiche"));
        Assert.NotNull(LegereLibelles.AvisNonParti("legere_etat_change", "echec"));
        Assert.NotNull(LegereLibelles.AvisNonParti("legere_service_regle", "sans_reglage"));
        Assert.Null(LegereLibelles.AvisNonParti(null, "echec"));      // pas de réussite : rien
        Assert.Null(LegereLibelles.AvisNonParti("legere_etat_change", "autre"));
        foreach (var page in new[] { "Legeres.razor", "LegereServices.razor" })
            Assert.Contains("LegereLibelles.AvisNonParti(Ok, Avis)", Source("Composants", "Pages", page));
        // Sort noté au journal (listes fermées du script 112), jamais l'adresse
        var avis = Source("Points", "AvisLegere.cs");
        Assert.Contains("depot.LegereNoterAvisAsync(jeton, officine, sujet, \"sans_reglage\", ct)", avis);
        Assert.Contains("depot.LegereNoterAvisAsync(jeton, officine is null ? null : off, sujet, resultat, ct)", avis);
        Assert.DoesNotContain("LogWarning(\"Version légère : courriel de changement non parti ({Type}) {", avis);
        var script = Script("112_version_legere_titulaire.sql");
        Assert.Contains("p_sujet NOT IN ('fiche', 'etat', 'service', 'general')", script);
        Assert.Contains("p_resultat NOT IN ('ok', 'echec', 'sans_reglage')", script);
    }
}
