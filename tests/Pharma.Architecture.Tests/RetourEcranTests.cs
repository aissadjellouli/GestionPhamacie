namespace Pharma.Architecture.Tests;

/// <summary>
/// « ← Retour » (docs/navigation.md) : un tableau paginé retrouve ses filtres et sa page quand on revient sur son écran.
/// Tout composant qui affiche une pagination doit donc dire à l'historique quoi retenir (Historique.Suivre) et le relire
/// (Historique.Restaurer). Un nouveau tableau qui l'oublierait reviendrait toujours en page 1, filtres effacés.
/// </summary>
public class RetourEcranTests
{
    /// <summary>
    /// Écrans jamais rouverts par « ← Retour » (HistoriqueNavigation.JamaisRouverts) : l'historique n'y retient rien,
    /// un Suivre/Restaurer y serait du code sans effet. Composant → raison.
    /// </summary>
    private static readonly Dictionary<string, string> JamaisRouverts = new()
    {
        ["Pages/AdminRestauration.razor"] = "restauration de la base : écran jamais rouvert",
        ["Pages/AdminReprise.razor"] = "reprise de données : écran jamais rouvert",
    };

    [Fact]
    public void Chaque_tableau_pagine_est_retenu_par_l_historique()
    {
        var composants = Path.Combine(RacineDepot(), "src", "Pharma.Desktop", "Composants");
        var oublis = Directory.GetFiles(composants, "*.razor", SearchOption.AllDirectories)
            .Where(f => !JamaisRouverts.ContainsKey(Path.GetRelativePath(composants, f).Replace('\\', '/')))
            .Where(f => File.ReadAllText(f) is var t && t.Contains("<Pagination ", StringComparison.Ordinal)
                && !(t.Contains("Historique.Suivre(", StringComparison.Ordinal) && t.Contains("Historique.Restaurer(", StringComparison.Ordinal)))
            .Select(f => Path.GetRelativePath(composants, f))
            .ToList();
        Assert.True(oublis.Count == 0, "Tableaux paginés sans état retenu pour « ← Retour » : " + string.Join(", ", oublis));
    }

    [Fact]
    public void Les_ecrans_jamais_rouverts_sont_ceux_de_l_historique()
    {
        var racine = RacineDepot();
        var navigation = File.ReadAllText(Directory.GetFiles(Path.Combine(racine, "src", "Pharma.Desktop"), "HistoriqueNavigation.cs", SearchOption.AllDirectories).Single());
        foreach (var composant in JamaisRouverts.Keys)
        {
            var texte = File.ReadAllText(Path.Combine(racine, "src", "Pharma.Desktop", "Composants", composant));
            var route = texte.Split('\n')[0].Trim().Replace("@page \"/", "").TrimEnd('"');
            Assert.True(navigation.Contains($"\"{route}\"", StringComparison.Ordinal), $"{composant} ({route}) n'est pas dans HistoriqueNavigation.JamaisRouverts");
        }
    }

    /// <summary>
    /// « Disponible ailleurs » (2026-12-01) : la Caisse dit à l'écran Réseau si un panier était en cours (panier=1) ; l'écran Réseau
    /// affiche « Revenir à la caisse », qui revient au dernier passage sur la Caisse par l'historique (vente mise en attente reprise).
    /// </summary>
    [Fact]
    public void Disponible_ailleurs_propose_de_revenir_a_la_caisse_avec_la_vente()
    {
        var pages = Path.Combine(RacineDepot(), "src", "Pharma.Desktop", "Composants", "Pages");
        var caisse = File.ReadAllText(Path.Combine(pages, "Caisse.razor"));
        var reseau = File.ReadAllText(Path.Combine(pages, "ReseauStock.razor"));
        var historique = File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Desktop", "Services", "HistoriqueNavigation.cs"));
        Assert.Contains("&orientation=1", caisse);
        Assert.Contains("(lignes.Any(l => l.Quantite > 0) ? \"&panier=1\" : \"\")", caisse);
        Assert.Contains("Historique.AvantDeQuitter(\"caisse\", QuitterAsync)", caisse);   // la vente part en attente en quittant la Caisse
        Assert.Contains("[SupplyParameterFromQuery(Name = \"panier\")]", reseau);
        Assert.Contains("← Revenir à la caisse", reseau);
        Assert.Contains("Historique.RevenirA(\"caisse\")", reseau);
        // Reprise promise seulement par le bouton ; historique vidé : Caisse ouverte sur « En attente » (revue du 2026-12-01)
        Assert.Contains("elle est reprise par « ← Revenir à la caisse » ; sinon elle vous attend dans « En attente ».", reseau);
        Assert.DoesNotContain("reprise telle quelle au retour", reseau);
        Assert.Contains("Nav.NavigateTo(PanierUrl == \"1\" ? \"caisse?attentes=1\" : \"caisse\")", reseau);
        Assert.Contains("public bool RevenirA(string chemin)", historique);
        // Message « Vente reprise… » : ✕ pour le fermer, et il part seul dès la première saisie dans la caisse (2026-12-01)
        Assert.Contains("aria-label=\"Fermer le message de reprise\" @onclick=\"() => messageRetour = null\"", caisse);
        Assert.Contains("@oninput=\"FermerRetourALaSaisie\"", caisse);
        Assert.Contains("private EventCallback<ChangeEventArgs> FermerRetourALaSaisie => messageRetour is null", caisse);
    }

    /// <summary>
    /// Décision du titulaire du 2026-12-01 : la consigne « en doute » (« Encaissez-la de nouveau sans rien changer… ») ne part pas à la
    /// saisie : seulement avec le ✕, ou quand le panier est vidé (encaissement, attente, panier vidé à la main) ou sa clé renouvelée.
    /// </summary>
    [Fact]
    public void La_consigne_en_doute_ne_se_ferme_qu_avec_la_croix_ou_un_nouveau_panier()
    {
        var caisse = File.ReadAllText(Path.Combine(RacineDepot(), "src", "Pharma.Desktop", "Composants", "Pages", "Caisse.razor"));
        Assert.Contains("FermerRetourALaSaisie => messageRetour is null || messageRetour == MessagePanierEnDouteRendu\n        ? default", caisse.Replace("\r\n", "\n"));
        Assert.Contains("if (messageRetour == MessagePanierEnDouteRendu) messageRetour = null;", caisse);
        // Les deux endroits où la clé d'encaissement est renouvelée oublient la consigne
        var viderPanier = Methode(caisse, "private void ViderPanier()");
        Assert.Contains("cleEncaissement = Guid.NewGuid();", viderPanier);
        Assert.Contains("OublierConsigneEnDoute();", viderPanier);
        var recalculer = Methode(caisse, "private async Task RecalculerAsync()");
        Assert.Matches(@"\(cleEncaissement, cleEnDoute\) = \(Guid\.NewGuid\(\), false\);[^\n]*\n\s*OublierConsigneEnDoute\(\);", recalculer.Replace("\r\n", "\n"));
        // Aucun autre renouvellement de la clé (hors déclaration du champ) qui garderait la consigne d'une autre vente
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(caisse,
            @"(?<!Guid )cleEncaissement = Guid\.NewGuid\(\)|\(cleEncaissement, cleEnDoute\) = \(Guid\.NewGuid\(\)").Count);
    }

    /// <summary>Corps d'une méthode, de sa signature à la méthode suivante (texte indenté de 4 espaces).</summary>
    private static string Methode(string texte, string signature)
    {
        var debut = texte.IndexOf(signature, StringComparison.Ordinal);
        Assert.True(debut >= 0, signature + " introuvable");
        var fin = texte.IndexOf("\n    }", debut, StringComparison.Ordinal);
        return texte[debut..fin];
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
