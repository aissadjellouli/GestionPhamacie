namespace Pharma.Architecture.Tests;

/// <summary>
/// Obligations de caisse (décisions du titulaire, 2026-12-01) rappelées à l'écran : n° et image d'ordonnance d'un psychotrope, wilaya du
/// médecin, ordonnance en tiers payant sans volet, date de fin de droits CNAS ou CASNOS. Le serveur reste celui qui refuse.
/// </summary>
public class CaisseObligationsTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([RacineDepot(), "src", .. chemin]));
    private static string Caisse() => Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor").Replace("\r\n", "\n");

    [Fact]
    public void Numero_image_wilaya_et_fin_de_droits_exiges_a_l_ecran()
    {
        var caisse = Caisse();
        // Champs rouges, bulle « À renseigner » à F12, saisie jamais vidée
        Assert.Contains("private bool NumeroOrdonnanceManquant => OrdonnanceObligatoire && string.IsNullOrWhiteSpace(numeroOrdonnance);", caisse);
        Assert.Contains("private bool ImageOrdonnanceManquante => OrdonnanceObligatoire && jetonScan is null;", caisse);
        Assert.Contains("private bool WilayaMedecinManquante => medecin is { } m && string.IsNullOrEmpty(m.Wilaya) && (OrdonnanceObligatoire || tiersPayant);", caisse);
        Assert.Contains("private bool FinDroitAbsente =>", caisse);
        foreach (var repere in new[] { "numero_ordonnance", "wilaya_medecin", "fin_droit_caisse", "image_ordonnance", "date_prescription" })
            Assert.Contains($"data-champ=\"{repere}", caisse);
        Assert.Contains("alerterNumero = true", caisse);
        Assert.Contains("alerterWilaya = true", caisse);
        Assert.Contains("alerterFinDroit = true", caisse);
        // Le bouton « Encaisser » est grisé, avec sa raison, tant que n°, wilaya et fin de droits manquent ; l'image se règle par « Faire autoriser »
        Assert.Contains(": WilayaMedecinManquante ? \"Médecin sans wilaya", caisse);
        Assert.Contains(": NumeroOrdonnanceManquant ? \"Psychotrope ou stupéfiant : indiquez le n° de l’ordonnance\"", caisse);
        Assert.Contains(": FinDroitAbsente ? \"Tiers payant CNAS ou CASNOS", caisse);
        Assert.DoesNotContain("ImageOrdonnanceManquante ? \"", caisse[caisse.IndexOf("private string? RaisonBlocage", StringComparison.Ordinal)..caisse.IndexOf("/// <summary>Produit bloqué à la vente au panier", StringComparison.Ordinal)]);
        // La date lue sur la carte part avec la commande : le serveur la contrôle
        Assert.Contains("FinDroit: FinDroitEnvoyee", caisse);
    }

    [Fact]
    public void Tiers_payant_sans_volet_exige_l_ordonnance_quelle_que_soit_la_part()
    {
        var caisse = Caisse();
        Assert.Contains("private bool MedecinParLeTaux => tiersPayant && volet is null;", caisse);
        Assert.DoesNotContain("TiersSansPart", caisse);
    }

    [Fact]
    public void Wilaya_du_medecin_obligatoire_a_la_creation_et_a_la_modification()
    {
        var caisse = Caisse();
        Assert.Contains("La wilaya d’exercice du médecin est obligatoire.", caisse);
        Assert.Contains("La wilaya du médecin est obligatoire : choisissez-en une.", caisse);   // jamais retirée de la fiche
        var panneau = Lire("Pharma.Desktop", "Composants", "Factures", "PanneauMedecins.razor");
        Assert.Contains("La wilaya d’exercice du médecin est obligatoire.", panneau);
        Assert.Contains("Wilaya (obligatoire) *", panneau);
    }

    [Fact]
    public void Actions_accordables_par_code_comptoir_nommees_et_libellees()
    {
        var libelles = Lire("Pharma.Desktop", "Services", "Libelles.cs");
        foreach (var action in new[] { "caisse.vendre_sans_ordonnance:ordonnance_sans_image", "caisse.vendre_sans_ordonnance:droits_chifa_expires" })
        {
            Assert.Contains($"[\"{action}\"]", libelles);
            Assert.Contains($"\"{action}\"", Lire("Pharma.Domain", "Securite", "CodeComptoir.cs"));
        }
        Assert.Contains("\"vente_ordonnance_sans_image\"", libelles);
        Assert.Contains("\"vente_droits_chifa_expires_valides\"", libelles);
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
