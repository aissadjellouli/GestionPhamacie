using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Tracodex Qarib, écran du poste (lot V2) : entrée de menu protégée par le droit « vitrine.regler » ; les quatre rubriques ; accord réservé
/// au titulaire avec lecture complète de la charte et mot de passe ressaisi ; aucune liste déroulante (valeurs bornées : boutons radio) ;
/// saisie gardée (un refus ne vide ni la grille, ni la fiche, ni la case d'accord) ; jetons de la charte graphique seulement.
/// </summary>
public class VitrineEcranPosteTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));
    private static string Composant(string nom) => Lire("src", "Pharma.Desktop", "Composants", "Mise", nom);
    private static string Page() => Lire("src", "Pharma.Desktop", "Composants", "Pages", "AdminVitrine.razor");
    private static readonly string[] Composants = ["VitrineHoraires.razor", "VitrineExceptions.razor", "VitrineFiche.razor", "VitrineApercu.razor", "VitrineAccord.razor"];

    [Fact]
    public void L_entree_de_menu_et_la_garde_de_l_ecran_exigent_le_droit_vitrine_regler()
    {
        var nav = Composant("NavAdmin.razor");
        Assert.Contains("(\"admin/vitrine\", \"vitrine.regler\")", nav);
        Assert.Contains("new(\"Tracodex Qarib\", \"admin/vitrine\", \"vitrine.regler\"", nav);   // sans « ) » : suivi des mots-clés de la recherche des Réglages (S1)
        var rubriques = Regex.Match(nav, @"\[""admin/vitrine""\] = \[[^\n]*\]").Value;
        foreach (var rubrique in new[] { "horaires", "exceptions", "fiche", "accord" })
            Assert.Contains($"(\"{rubrique}\", ", rubriques);
        var page = Page();
        Assert.Contains("@page \"/admin/vitrine\"", page);
        // Écran affiché seulement pour qui a le droit, même sans la garde de la mise en page
        Assert.True(page.IndexOf("!Session.A(\"vitrine.regler\")", StringComparison.Ordinal) is > 0 and var garde
                    && garde < page.IndexOf("<VitrineHoraires", StringComparison.Ordinal));
    }

    [Fact]
    public void L_accord_est_reserve_au_titulaire_charte_lue_jusqu_au_bout_et_mot_de_passe_ressaisi()
    {
        var accord = Composant("VitrineAccord.razor");
        Assert.Contains("Session.A(\"role.titulaire\")", accord);
        Assert.Contains("pharma.lecture.surveiller", accord);
        Assert.Contains("disabled=\"@(!lue || enCours)\"", accord);   // case inactive tant que la charte n'est pas lue
        Assert.Contains("disabled=\"@(enCours || !lue || !accepte || string.IsNullOrEmpty(motDePasse))\"", accord);
        Assert.Contains("type=\"password\" data-champ=\"mot_de_passe\"", accord);
        Assert.Contains("RetirerAccordVitrineAsync", accord);
        Assert.Contains("window.pharma.lecture", Lire("src", "Pharma.Desktop", "wwwroot", "js", "poste.js"));
    }

    [Fact]
    public void Aucune_liste_deroulante_les_valeurs_bornees_sont_des_boutons_radio()
    {
        foreach (var f in Composants) Assert.DoesNotContain("<select", Composant(f));
        Assert.DoesNotContain("<select", Page());
        foreach (var f in new[] { "VitrineHoraires.razor", "VitrineExceptions.razor", "VitrineApercu.razor" })
            Assert.Contains("role=\"radiogroup\"", Composant(f));
    }

    [Fact]
    public void Les_trois_langues_de_l_apercu_et_l_arabe_de_droite_a_gauche()
    {
        var apercu = Composant("VitrineApercu.razor");
        foreach (var texte in new[] { "[\"fr\"]", "[\"ar\"]", "[\"en\"]", "dir=\"@(langue == \"ar\" ? \"rtl\" : \"ltr\")\"", "تراكودكس قريب", "Tracodex Qarib" })
            Assert.Contains(texte, apercu);
    }

    [Fact]
    public void Un_refus_ne_vide_ni_la_grille_ni_la_fiche_ni_la_case_d_accord()
    {
        // Horaires et fiche : gardées par l'écran (SaisieVitrine), relues seulement après SON enregistrement réussi
        var page = Page();
        Assert.Contains("if (partie == \"horaires\") saisie.ChargerHoraires(d);", page);
        Assert.Contains("if (partie == \"fiche\") saisie.ChargerFiche(d);", page);
        foreach (var nom in new[] { "VitrineHoraires.razor", "VitrineFiche.razor" })
        {
            var source = Composant(nom);
            var refus = source.IndexOf("if (e is not null)", StringComparison.Ordinal);
            var reussite = source.IndexOf("OnEnregistre.InvokeAsync", StringComparison.Ordinal);
            Assert.True(refus > 0 && refus < reussite, nom + " : le refus doit sortir avant la relecture");
            Assert.DoesNotContain("Saisie.Charger", source);
        }
        // Accord : au refus, seul le mot de passe est effacé (case cochée, langue et charte restent)
        var accord = Composant("VitrineAccord.razor");
        var debut = accord.IndexOf("private async Task PublierAsync", StringComparison.Ordinal);
        var bloc = accord[debut..accord.IndexOf("private void OuvrirRetrait", StringComparison.Ordinal)];
        Assert.True(bloc.IndexOf("motDePasse = null;", StringComparison.Ordinal) < bloc.IndexOf("if (e is not null)", StringComparison.Ordinal));
        Assert.True(bloc.IndexOf("if (e is not null)", StringComparison.Ordinal) < bloc.IndexOf("(accepte, charte", StringComparison.Ordinal));
        // Exceptions : la fenêtre reste ouverte au refus, avec les valeurs saisies
        Assert.Contains("if (r is null) { erreurAjout = e; return; }", Composant("VitrineExceptions.razor"));
    }

    [Fact]
    public void Les_refus_du_serveur_et_les_champs_obligatoires_ont_leur_champ_sur_l_ecran()
    {
        var fiche = Composant("VitrineFiche.razor");
        foreach (var champ in new[] { "nom_public", "adresse_publique", "telephone_1", "telephone_2" })
            Assert.Contains($"data-champ=\"{champ}\"", fiche);
        var tout = string.Concat(Composants.Select(Composant)) + Page();
        foreach (var champ in new[] { "horaires", "feries", "du", "au", "nature", "plages", "note", "charte", "fiche", "mot_de_passe" })
            Assert.Contains($"data-champ=\"{champ}\"", tout);
    }

    [Fact]
    public void Les_styles_de_l_ecran_n_emploient_que_les_jetons_de_la_charte()
    {
        var css = Lire("src", "Pharma.Desktop", "wwwroot", "css", "app.css");
        var debut = css.IndexOf("Tracodex Qarib (lot V2", StringComparison.Ordinal);
        Assert.True(debut > 0);
        var bloc = css[debut..];
        Assert.DoesNotMatch(@"#[0-9A-Fa-f]{3,8}\b", bloc);
        Assert.DoesNotContain("rgb(", bloc);
    }
}

/// <summary>Accord ou retrait réussi : l'écran ne réaffiche pas l'état gardé d'avant, montre un message d'attente et relit sans bloquer.</summary>
public class VitrineAccordAttenteTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));

    [Fact]
    public void L_ecran_suit_l_accord_et_relit_l_etat_sans_bloquer()
    {
        var page = Lire("src", "Pharma.Desktop", "Composants", "Pages", "AdminVitrine.razor");
        Assert.Contains("OnChange=\"ApresAccordAsync\"", page);
        Assert.Contains("suivi.EnAttente(etat, DateTimeOffset.UtcNow)", page);
        Assert.Contains("etat = null;", page);                       // l'ancien état n'est jamais réaffiché
        Assert.Contains("_ = SuivreAsync();", page);                 // relecture en tâche de fond
        Assert.Contains("ChargerEtatAsync(silencieux: true)", page);
        Assert.Contains("@implements IDisposable", page);
        var accord = Lire("src", "Pharma.Desktop", "Composants", "Mise", "VitrineAccord.razor");
        Assert.Contains("OnChange.InvokeAsync(true)", accord);
        Assert.Contains("OnChange.InvokeAsync(false)", accord);
    }
}
