namespace Pharma.Architecture.Tests;

/// <summary>
/// Caisse, correctifs de la revue du lot B et part par ligne (go du titulaire du 2026-12-01) : pastille « MC » violette, part de chaque
/// ligne en tiers payant Chifa, F5 qui ouvre sans refermer, panneaux jamais vides, contrôle CHIFA hors du chemin critique, fenêtres
/// fermées par Échap, erreur propre à « Nouveau patient », ligne d'informations figée pendant un encaissement en suspens.
/// </summary>
public class CaisseCorrectifsRevueLotBTests
{
    private static string Lire(params string[] chemin) => File.ReadAllText(Path.Combine([RacineDepot(), "src", .. chemin])).Replace("\r\n", "\n");
    private static string Caisse() => Lire("Pharma.Desktop", "Composants", "Pages", "Caisse.razor");
    private static string Css() => Lire("Pharma.Desktop", "wwwroot", "css", "app.css");

    [Fact]
    public void Pastille_MC_violette_de_la_maquette_dans_les_deux_themes()
    {
        Assert.Contains("<span class=\"pastille pastille-mc pastille-patient\" data-champ=\"pastille_mc\"", Caisse());
        var css = Css();
        Assert.Contains(".pastille.pastille-mc { background: var(--mc-fond); color: var(--mc-texte);", css);
        Assert.Contains("--mc-texte: #FFFFFF; --mc-fond: #5B3FA8;", css);   // thème clair : violet de la maquette
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(css, "--mc-texte: #FFFFFF; --mc-fond: #6A4FC0;").Count);   // sombre (auto et choisi)
    }

    [Fact]
    public void Part_par_ligne_sous_le_produit_sans_nouvelle_colonne()
    {
        var caisse = Caisse();
        Assert.Contains("avecLot[i].Part = resultat.PartsLignes is { } pl && i < pl.Count ? pl[i] : null;", caisse);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(caisse, @"@PartsDeLaLigne\(l\)").Count);   // produit et prestation
        Assert.Contains("if (!OrganismeChifa || l.Part is not { } p) return null;", caisse);   // CNAS ou CASNOS
        foreach (var note in new[] { "majorable 20 %", "exclu de la 10 %", "écart au tarif de référence" }) Assert.Contains(note, caisse);
        // En-tête du panier inchangé : cinq colonnes (maquette A)
        Assert.Contains("<span role=\"columnheader\" class=\"droite\">Prix</span><span role=\"columnheader\" class=\"droite\">Montant</span>\n                    </div>", caisse);
        Assert.Contains("grid-template-columns: minmax(0, 1fr) 128px 104px 100px 120px;", Css());
    }

    [Fact]
    public void F5_ouvre_le_panneau_du_medecin_sans_jamais_le_refermer()
    {
        var js = Lire("Pharma.Desktop", "wwwroot", "js", "poste.js");
        Assert.Contains("if (cible.getAttribute('aria-expanded') !== 'true') cible.click();", js);
        Assert.DoesNotContain("\n    cible.click();\n", js);
        var caisse = Caisse();
        Assert.Contains("private void OuvrirPanneau(string nom) => panneauCaisse = nom;", caisse);
        Assert.Contains("OuvrirPanneau(\"medecin\");", caisse);   // F12 refusé : ouvrir, jamais basculer
    }

    [Fact]
    public void Panneau_et_detail_des_informations_remis_a_zero_jamais_vides()
    {
        var caisse = Caisse();
        Assert.Contains("@if (PanneauAffiche is { } panneauAffiche)", caisse);
        Assert.DoesNotContain("@if (panneauCaisse is not null)", caisse);
        Assert.Contains("\"patient\" when !avecPatient => null,", caisse);
        Assert.Contains("\"volet\" when !avecVolet => null,", caisse);
        Assert.Contains("(panneauCaisse, infosOuvertes) = (null, false);   // revue : nouvelle vente", caisse);
        Assert.Contains("if (panneauCaisse == \"patient\") panneauCaisse = null;", caisse);
        Assert.Contains("if (panneauCaisse == \"volet\") panneauCaisse = null;", caisse);
        Assert.Contains("NettoyerPanneaux();", caisse);
    }

    [Fact]
    public void Controle_CHIFA_lance_sans_attendre_reponses_perimees_ignorees_et_indisponible_affiche()
    {
        var caisse = Caisse();
        Assert.DoesNotContain("await ControlerChifaAsync(", caisse);
        Assert.Equal(2, System.Text.RegularExpressions.Regex.Matches(caisse, @"LancerControleChifa\(\);").Count);
        Assert.Contains("_ = ControlerChifaAsync(numero, calcul, envoi);", caisse);
        Assert.Contains("if (numero != requeteControle || calcul != requeteCalcul) return;", caisse);
        Assert.Contains("data-champ=\"controle_chifa_indisponible\"", caisse);
        Assert.Contains("<span class=\"controle-chifa-nombre\">indisponible</span>", caisse);
    }

    [Fact]
    public void Fenetres_controle_CHIFA_et_nouveau_patient_fermees_par_Echap()
    {
        var caisse = Caisse();
        Assert.Contains("aria-labelledby=\"t-controle-chifa\" @onkeydown=\"ToucheControleChifa\"", caisse);
        Assert.Contains("<section class=\"panneau\" tabindex=\"-1\" @ref=\"fenetreControleChifa\"", caisse);
        Assert.Contains("try { await fenetreControleChifa.FocusAsync(); }", caisse);
        Assert.Contains("aria-labelledby=\"t-nouveau-patient\" @onkeydown=\"ToucheNouveauPatient\"", caisse);
    }

    [Fact]
    public void Nouveau_patient_avec_sa_propre_erreur()
    {
        var caisse = Caisse();
        var fenetre = caisse[caisse.IndexOf("aria-labelledby=\"t-nouveau-patient\"", StringComparison.Ordinal)..caisse.IndexOf("@if (nouveauMedecin is { } nm)", StringComparison.Ordinal)];
        Assert.Contains("@erreurNouveauPatient", fenetre);
        Assert.DoesNotContain("erreurEncaissement", fenetre);
        var creation = caisse[caisse.IndexOf("private async Task CreerPatientUneFoisAsync()", StringComparison.Ordinal)..];
        creation = creation[..creation.IndexOf("\n    }\n", StringComparison.Ordinal)];
        Assert.DoesNotContain("erreurEncaissement", creation);
    }

    [Fact]
    public void Ligne_d_informations_figee_pendant_un_encaissement_en_suspens()
    {
        Assert.Contains("<footer class=\"ligne-infos\" aria-label=\"Informations\" data-champ=\"ligne_infos\" inert=\"@(renvoi is not null || enCours)\">", Caisse());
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
