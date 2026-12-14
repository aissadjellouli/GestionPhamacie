using System.Text.RegularExpressions;

namespace Pharma.Architecture.Tests;

/// <summary>
/// Caisse, saisie du produit dans la zone patient (2026-12-14) : renvoi en un geste (« chercher le produit »), scan d'un code produit
/// renvoyé à la zone produit par le même chemin qu'un scan, distinction visuelle des deux zones, curseur ramené dans la zone produit.
/// Le nouveau comportement de ChoixPatient est éteint par défaut : seule la caisse l'active.
/// </summary>
public class ZonePatientCaisseTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([BaseJetableM4.RacineDepot(), .. chemin]));
    private static string Caisse => Lire("src", "Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
    private static string ChoixPatient => Lire("src", "Pharma.Desktop", "Composants", "Mise", "ChoixPatient.razor");
    private static string ChampSuggestions => Lire("src", "Pharma.Desktop", "Composants", "Mise", "ChampSuggestions.razor");

    /// <summary>Balise ChoixPatient complète (jusqu'au « /> ») qui porte l'identifiant donné.</summary>
    private static string BaliseChoixPatient(string texte, string id)
    {
        var m = Regex.Match(texte, @"<ChoixPatient\b(?:(?!/>).)*?Id=""" + Regex.Escape(id) + @"""(?:(?!/>).)*/>", RegexOptions.Singleline);
        Assert.True(m.Success, $"ChoixPatient « {id} » introuvable");
        return m.Value;
    }

    [Fact]
    public void Le_renvoi_vers_la_zone_produit_est_eteint_par_defaut_et_active_seulement_a_la_caisse()
    {
        Assert.Matches(@"\[Parameter\] public bool RenvoiProduit \{ get; set; \}\r?\n", ChoixPatient);   // pas de « = true »
        var balise = BaliseChoixPatient(Caisse, "caisse-patient");
        Assert.Contains("RenvoiProduit=\"true\"", balise);
        Assert.Contains("ProduitExiste=\"ProduitExisteAsync\"", balise);
        Assert.Contains("OnChercherProduit=\"ChercherProduitDepuisPatientAsync\"", balise);
        Assert.Contains("OnRenvoiProduit=\"RenvoyerScanPatientAsync\"", balise);
        // Ailleurs (factures, registre, fiches…) : comportement inchangé
        var racine = Path.Combine(BaseJetableM4.RacineDepot(), "src", "Pharma.Desktop", "Composants");
        var autres = Directory.EnumerateFiles(racine, "*.razor", SearchOption.AllDirectories)
            .Where(f => !f.EndsWith("Caisse.razor", StringComparison.Ordinal) && !f.EndsWith("ChoixPatient.razor", StringComparison.Ordinal))
            .Where(f => File.ReadAllText(f).Contains("RenvoiProduit=", StringComparison.Ordinal)).ToList();
        Assert.True(autres.Count == 0, $"Renvoi produit activé hors de la caisse : {string.Join(", ", autres)}");
    }

    [Fact]
    public void Le_scan_renvoye_suit_la_regle_partagee_et_le_chemin_d_un_scan_de_la_zone_produit()
    {
        Assert.Contains("RenvoyerALEntree=\"@(RenvoiProduit ? SaisieZonePatient.EstCodeProduit : null)\"", ChoixPatient);
        var renvoi = Caisse[Caisse.IndexOf("private async Task RenvoyerScanPatientAsync", StringComparison.Ordinal)..];
        renvoi = renvoi[..renvoi.IndexOf("\n    }", StringComparison.Ordinal)];
        Assert.Contains("await ValiderSaisieProduitAsync(", renvoi);
        var touche = Caisse[Caisse.IndexOf("private async Task ToucheAsync(KeyboardEventArgs e)", StringComparison.Ordinal)..];
        touche = touche[..touche.IndexOf("\n    }", StringComparison.Ordinal)];
        Assert.Contains("await ValiderSaisieProduitAsync(texte.Trim());", touche);
        // Le chemin commun garde le traitement des scans (volet, boîte, Data Matrix lu en partie) : TraiterCodeAsync, un scan à la fois
        var chemin = Caisse[Caisse.IndexOf("private async Task ValiderSaisieProduitAsync", StringComparison.Ordinal)..];
        chemin = chemin[..chemin.IndexOf("\n    }", StringComparison.Ordinal)];
        Assert.Contains("scansEnCours.WaitAsync()", chemin);
        Assert.Contains("TraiterCodeAsync(code, quantite, saisie)", chemin);
    }

    [Fact]
    public void La_proposition_chercher_le_produit_n_est_jamais_automatique()
    {
        // Seuls Entrée (liste ouverte, action affichée) et le clic sur la proposition la déclenchent
        Assert.Equal(2, Regex.Matches(ChampSuggestions, @"RenvoyerAsync\(OnActionSiAucun").Count);
        Assert.Contains("case \"Enter\" when Ouverte && ActionVisible:", ChampSuggestions);
        Assert.Contains("@onmousedown=\"() => RenvoyerAsync(OnActionSiAucun, texte.Trim())\"", ChampSuggestions);
        // Chaque frappe retire la proposition jusqu'à la réponse suivante
        Assert.Contains("(ouverte, erreur, actionAucun) = (true, null, null);", ChampSuggestions);
        Assert.Contains("Aucun patient « {t} » : chercher le produit « {t} » (Entrée)", ChoixPatient);
    }

    [Fact]
    public void Les_deux_zones_sont_distinctes_sans_style_en_ligne()
    {
        Assert.Contains("<label for=\"caisse-patient\" class=\"libelle-zone-patient\" data-champ=\"libelle_zone_patient\"><IconeMenu Cle=\"caisse:patient\" Classe=\"icone-zone\" />Patient", Caisse);
        Assert.Contains("<label for=\"scan\"><IconeMenu Cle=\"caisse:produit\" Classe=\"icone-zone\" />Produit, code-barres ou QR du volet", Caisse);
        var icones = Lire("src", "Pharma.Desktop", "Services", "IconesMenu.cs");
        Assert.Contains("[\"caisse:patient\"] = Patient", icones);
        Assert.Contains("[\"caisse:produit\"] = Cartons", icones);
        foreach (var ligne in Caisse.Split('\n').Where(l => l.Contains("libelle_zone_patient") || l.Contains("renvoi_produit")))
            Assert.DoesNotContain("style=", ligne);
        Assert.DoesNotContain("style=", ChampSuggestions.Split('\n').Single(l => l.Contains("action-aucun")));
        var css = Lire("src", "Pharma.Desktop", "wwwroot", "css", "app.css");
        Assert.Contains(".caisse-a > .ligne-patient {", css);
        Assert.Contains(".libelle-zone-patient {", css);
        Assert.Contains(".icone-zone {", css);
    }

    [Fact]
    public void Le_curseur_revient_dans_la_zone_produit_a_la_fermeture_de_chaque_fenetre()
    {
        var c = Caisse;
        var prop = c[c.IndexOf("private bool FenetreOuRubriqueOuverte =>", StringComparison.Ordinal)..];
        prop = prop[..prop.IndexOf(';')];
        // Chaque fenêtre de l'écran de vente (ou sa condition d'affichage) et le retour des parties « Annulation » / « Dette »
        foreach (var f in new[] { "rubrique != \"\"", "FenetreSurLaVente", "nouveauPatient", "nouveauMedecin", "ligneAnnulation", "receptionConfrere",
                                  "equivalentAilleurs", "instanceOuverte", "reprisesOuvertes", "restesOuverts", "anciennesOuvertes", "controleChifaOuvert", "listeChifaOuverte" })
            Assert.Contains(f, prop);
        var surLaVente = c[c.IndexOf("private bool FenetreSurLaVente =>", StringComparison.Ordinal)..];
        surLaVente = surLaVente[..surLaVente.IndexOf(';')];
        foreach (var f in new[] { "imageAgrandie", "cameraOuverte", "prestationsOuvert", "motifAttenteOuvert", "patientsAttenteOuvert", "patientVoletOuvert",
                                  "controlePsy", "rapprochement", "retraitPropose" })
            Assert.Contains(f, surLaVente);
        Assert.Contains("if (fenetreOuverteAvant && !fenetreOuverte && !focaliserFond && !focaliserRecu && !focaliserPorteur) focaliserScan = true;", c);
        // Vente encaissée, mise en attente, panier vidé : ViderPanier ramène le curseur dans la zone produit
        var vider = c[c.IndexOf("private void ViderPanier()", StringComparison.Ordinal)..];
        Assert.Contains("focaliserScan = true;", vider[..vider.IndexOf("\n    }", StringComparison.Ordinal)]);
        // Arrivée sur l'écran : poste.js place le curseur dans la recherche « autofocus » (zone produit) avant la recherche du patient
        Assert.Contains("'.page input[type=\"search\"][autofocus]'", Lire("src", "Pharma.Desktop", "wwwroot", "js", "poste.js"));
        Assert.Matches(@"<input id=""scan""[^>]*\bautofocus\b", c);
    }
}
