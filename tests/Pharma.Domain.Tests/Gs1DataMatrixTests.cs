using Pharma.Domain.Commun;

namespace Pharma.Domain.Tests;

public class Gs1DataMatrixTests
{
    private const char Gs = (char)29;

    [Fact]
    public void Lit_gtin_peremption_lot_et_serie()
    {
        var brut = "]d2" + "01" + "03400000000017" + "17" + "270131" + "10" + "G7710" + Gs + "21" + "ABC123";
        Assert.True(Gs1DataMatrix.TryParse(brut, out var dm));
        Assert.Equal("03400000000017", dm!.Gtin);
        Assert.Equal(new DateOnly(2027, 1, 31), dm.Peremption);
        Assert.Equal("G7710", dm.Lot);
        Assert.Equal("ABC123", dm.NumeroSerie);
    }

    [Fact]
    public void Gs_perdu_lot_trop_long_refuse_au_lieu_d_avaler_la_serie()
    {
        // Revue : sans le GS, « 10LOT77121SERIE1234567890 » donnait un lot de 23 caractères et aucune série
        var brut = "01" + "03400000000017" + "10" + "LOT771" + "21" + "SERIE123456789012";
        Assert.False(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out _));
    }

    [Fact]
    public void Gs_en_fin_de_code_ignore_sans_toucher_la_serie()
    {
        // Certaines douchettes ajoutent un GS après le dernier champ variable : il ne doit pas entrer dans la série
        var brut = "01" + "03400000000017" + "17" + "270131" + "10" + "G7710" + Gs + "21" + "ABC123" + Gs;
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal(("G7710", "ABC123"), (dm!.Lot, dm.NumeroSerie));
    }

    [Fact]
    public void Gs_en_fin_de_code_apres_un_champ_de_longueur_fixe_ignore()
    {
        var brut = "10" + "G7710" + Gs + "01" + "03400000000017" + Gs;
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal(("03400000000017", "G7710"), (dm!.Gtin, dm.Lot));
    }

    [Fact]
    public void Caractere_isole_apres_le_dernier_gs_refuse()
    {
        // Un reste qui n'est pas un identifiant d'application : code illisible, plutôt qu'une lecture partielle
        var brut = "01" + "03400000000017" + "10" + "G7710" + Gs + "21" + "ABC123" + Gs + "9";
        Assert.False(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out _));
    }

    [Fact]
    public void Gs_apres_un_champ_de_longueur_fixe_ignore()
    {
        var brut = "01" + "03400000000017" + Gs + "17" + "270131" + Gs + "10" + "G7710" + Gs + "21" + "ABC123";
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal(("G7710", "ABC123"), (dm!.Lot, dm.NumeroSerie));
    }

    [Fact]
    public void Jour_00_signifie_fin_de_mois()
    {
        Assert.True(Gs1DataMatrix.TryParse("01034000000000171728020010L1", out var dm));
        Assert.Equal(new DateOnly(2028, 2, 29), dm!.Peremption);
    }

    // ---- Norme paramétrable (script 120) : par défaut, lecture identique à l'existant ----

    [Theory]
    [InlineData("]d201034000000000171727013110G7710\u001d21ABC123")]
    [InlineData("01034000000000171728020010L1")]
    [InlineData("0103400000000017")]
    [InlineData("01034000")]                      // GTIN tronqué : illisible
    [InlineData("0103400000000017991234")]        // AI 99 interne : ignoré (2026-12-13)
    [InlineData("17270131")]                      // sans GTIN : illisible
    [InlineData("\u001d\u001d0103400000000017211234567890\u001d10LOT")]
    public void Norme_par_defaut_identique_a_la_lecture_courante(string brut)
    {
        var courant = Gs1DataMatrix.TryParse(brut, out var a);
        var parDefaut = Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var b);
        Assert.Equal(courant, parDefaut);
        Assert.Equal(a, b);
    }

    [Fact]
    public void Norme_par_defaut_porte_01_17_10_21()
    {
        Assert.Equal(["01", "10", "17", "21"], Gs1Norme.ParDefaut.Identifiants.Select(i => i.Code).Order());
    }

    [Fact]
    public void Identifiant_ajoute_par_parametrage_est_lu()
    {
        // Ex. un AI de 3 chiffres ajouté par une norme nationale [À VÉRIFIER IANOR] : porte ici le lot
        var norme = new Gs1Norme([.. Gs1Norme.ParDefaut.Identifiants.Where(i => i.Code != "10"), new Gs1Identifiant("710", ChampGs1.Lot, null)]);
        Assert.True(Gs1DataMatrix.TryParse("0103400000000017710LOTX" + Gs + "21S1", norme, out var dm));
        Assert.Equal("LOTX", dm!.Lot);
        Assert.Equal("S1", dm.NumeroSerie);
        // 10 retiré de la norme : ignoré (en dernier, sans rien pouvoir cacher), jamais repris comme lot
        Assert.True(Gs1DataMatrix.TryParse("010340000000001710LOTX", norme, out var sans10));
        Assert.Null(sans10!.Lot);
        Assert.Equal("10", sans10.IdentifiantsIgnores);
    }

    [Fact]
    public void Longueur_max_d_une_donnee_variable_est_controlee()
    {
        var norme = new Gs1Norme(Gs1Norme.ParDefaut.Identifiants.Select(i => i.Code == "21" ? i with { LongueurMax = 5 } : i));
        Assert.True(Gs1DataMatrix.TryParse("01034000000000172112345", norme, out _));
        Assert.False(Gs1DataMatrix.TryParse("010340000000001721123456", norme, out _));
    }

    [Fact]
    public void Norme_sans_gtin_retombe_sur_la_norme_par_defaut()
    {
        var avant = Gs1Norme.Courante;
        Gs1Norme.Courante = new Gs1Norme([new Gs1Identifiant("10", ChampGs1.Lot, null)]);
        Assert.Same(Gs1Norme.ParDefaut, Gs1Norme.Courante);
        Gs1Norme.Courante = avant;
    }

    // ---- Données en plus (2026-12-13) : identifiants non gérés ignorés proprement, jamais inventés en données ----

    private const string Gtin = "03400936614116";

    [Fact]
    public void Ai_240_et_91_interne_ignores_les_donnees_connues_restent_lues()
    {
        var brut = "]d2" + "01" + Gtin + "17" + "270630" + "10" + "LOTA1" + Gs + "240" + "REF-42" + Gs + "21" + "SN12345" + Gs + "91" + "XYZ";
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal((Gtin, new DateOnly(2027, 6, 30), "LOTA1", "SN12345"), (dm!.Gtin, dm.Peremption, dm.Lot, dm.NumeroSerie));
        Assert.Equal("240,91", dm.IdentifiantsIgnores);
        Assert.False(dm.DonneesNonLues);
    }

    [Theory]
    [InlineData("714", "5012345")]     // NHRN AIM (Portugal)
    [InlineData("712", "7123456")]     // NHRN CN (code national espagnol)
    [InlineData("241", "CLIENT-7")]    // référence client
    [InlineData("92", "INTERNE99")]    // donnée interne 91-99
    public void Ai_national_ou_interne_entre_deux_champs_ignore(string ai, string donnee)
    {
        var brut = "01" + Gtin + "10" + "L1" + Gs + ai + donnee + Gs + "21" + "S9" + Gs + "17" + "280229";
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal(("L1", "S9", new DateOnly(2028, 2, 29)), (dm!.Lot, dm.NumeroSerie, dm.Peremption));
        Assert.Equal(ai, dm.IdentifiantsIgnores);
        Assert.False(dm.DonneesNonLues);
    }

    [Theory]
    [InlineData("91")]
    [InlineData("93")]
    [InlineData("94")]
    [InlineData("95")]
    [InlineData("96")]
    [InlineData("97")]
    [InlineData("98")]
    [InlineData("99")]
    public void Ai_internes_91_a_99_avec_separateur_ignores(string ai)
    {
        // Données internes du fabricant (91-99, X..90) : usage sur les boîtes vendues en Algérie [À VÉRIFIER sur boîtes réelles]
        var brut = "]d2" + "01" + Gtin + "17" + "290831" + ai + "Q7-ZONE/B" + Gs + "10" + "B24K031" + Gs + "21" + "7H2KQ9XW3M";
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal((new DateOnly(2029, 8, 31), "B24K031", "7H2KQ9XW3M"), (dm!.Peremption, dm.Lot, dm.NumeroSerie));
        Assert.Equal(ai, dm.IdentifiantsIgnores);
        Assert.False(dm.DonneesNonLues);
    }

    [Fact]
    public void Plusieurs_ai_en_plus_dont_717_et_7003_ignores()
    {
        // 717 (NHRN, X..20) et 7003 (heure de péremption, N10, toujours suivi d'un GS) : jamais repris en données
        var brut = "01" + Gtin + "7003" + "2706301200" + Gs + "717" + "SRN0001" + Gs + "10" + "LOTZ" + Gs + "21" + "S77";
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal(((DateOnly?)null, "LOTZ", "S77"), (dm!.Peremption, dm.Lot, dm.NumeroSerie));
        Assert.Equal("7003,717", dm.IdentifiantsIgnores);
        Assert.False(dm.DonneesNonLues);
    }

    [Fact]
    public void Ai_a_longueur_predefinie_saute_sans_separateur()
    {
        // 11 date de fabrication (6), 3103 poids net (6) : longueur fixe GS1, pas de GS après
        var brut = "01" + Gtin + "11" + "250101" + "3103" + "000250" + "17" + "270131" + "10" + "LOT7";
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal((new DateOnly(2027, 1, 31), "LOT7"), (dm!.Peremption, dm.Lot));
        Assert.Equal("11,3103", dm.IdentifiantsIgnores);
        Assert.False(dm.DonneesNonLues);
    }

    [Fact]
    public void Ai_inconnu_en_dernier_sans_separateur_ignore_proprement()
    {
        var brut = "01" + Gtin + "17" + "270131" + "10" + "LOT7" + Gs + "21" + "SER1" + Gs + "714" + "5012345";
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal(("LOT7", "SER1", "714"), (dm!.Lot, dm.NumeroSerie, dm.IdentifiantsIgnores));
        Assert.False(dm.DonneesNonLues);
    }

    [Fact]
    public void Ai_variable_sans_separateur_avant_un_ai_connu_lecture_prudente()
    {
        // 240 sans GS : « REF21SER9 » peut cacher la série (21) : on ne l'invente pas, on signale les données non lues
        var brut = "01" + Gtin + "17" + "270131" + "10" + "LOT7" + Gs + "240" + "REF" + "21" + "SER9";
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal((Gtin, "LOT7"), (dm!.Gtin, dm.Lot));
        Assert.Null(dm.NumeroSerie);
        Assert.Equal("240", dm.IdentifiantsIgnores);
        Assert.True(dm.DonneesNonLues);
    }

    [Fact]
    public void Ai_variable_trop_long_signale_un_separateur_perdu()
    {
        var brut = "01" + Gtin + "91" + new string('A', 91) + Gs + "10" + "LOT7";
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal("LOT7", dm!.Lot);
        Assert.True(dm.DonneesNonLues);
    }

    [Fact]
    public void Prefixe_sans_ai_gs1_arrete_la_lecture_en_gardant_le_sur()
    {
        // 05 : aucun AI GS1 ; on ne sait pas où il finit : la suite n'est pas lue (pas de lot inventé)
        var brut = "01" + Gtin + "17" + "270131" + "05" + "ABC" + "10" + "LOT7";
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal((Gtin, new DateOnly(2027, 1, 31)), (dm!.Gtin, dm.Peremption));
        Assert.Null(dm.Lot);
        Assert.Null(dm.IdentifiantsIgnores);
        Assert.True(dm.DonneesNonLues);
    }

    [Fact]
    public void Ai_predefini_tronque_arrete_la_lecture_en_gardant_le_sur()
    {
        Assert.True(Gs1DataMatrix.TryParse("01" + Gtin + "10" + "LOT7" + Gs + "11" + "2501", Gs1Norme.ParDefaut, out var dm));
        Assert.Equal("LOT7", dm!.Lot);
        Assert.True(dm.DonneesNonLues);
    }

    [Theory]
    [InlineData("0103400936614116" + "1X")]        // AI qui n'est pas fait de chiffres
    [InlineData("0103400936614116" + "24")]        // AI de 3 chiffres tronqué
    [InlineData("24012" + "\u001d" + "17270131")] // sans GTIN : illisible même avec un AI ignoré
    public void Syntaxe_cassee_ou_sans_gtin_reste_illisible(string brut)
    {
        Assert.False(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out _));
    }

    [Fact]
    public void Code_sans_donnees_en_plus_inchange()
    {
        Assert.True(Gs1DataMatrix.TryParse("01" + Gtin + "17" + "270131" + "10" + "L1", Gs1Norme.ParDefaut, out var dm));
        Assert.Equal(new Gs1DataMatrix(Gtin, new DateOnly(2027, 1, 31), "L1", null), dm);
        Assert.Null(dm!.IdentifiantsIgnores);
        Assert.False(dm.DonneesNonLues);
    }
    [Fact]
    public void Peremption_cachee_dans_un_ai_inconnu_jamais_deduite()
    {
        // 240 sans GS : « REF17270131 » peut cacher la péremption (17) : elle reste inconnue, le lot lu avant est gardé
        var brut = "01" + Gtin + "10" + "LOT7" + Gs + "240" + "REF" + "17" + "270131";
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal(("LOT7", (DateOnly?)null, (string?)null), (dm!.Lot, dm.Peremption, dm.NumeroSerie));
        Assert.True(dm.DonneesNonLues);
    }

    [Fact]
    public void Lot_cache_dans_un_ai_inconnu_jamais_deduit()
    {
        var brut = "01" + Gtin + "17" + "270131" + "240" + "REF" + "10" + "LOT7";
        Assert.True(Gs1DataMatrix.TryParse(brut, Gs1Norme.ParDefaut, out var dm));
        Assert.Equal(((string?)null, (DateOnly?)new DateOnly(2027, 1, 31)), (dm!.Lot, dm.Peremption));
        Assert.True(dm.DonneesNonLues);
    }

    [Fact]
    public void Alerte_donnees_non_lues_texte_et_aide_aux_refus()
    {
        Assert.Equal("Données en plus non lues : vérifiez le lot, la série et la péremption sur la boîte.", Gs1DataMatrix.AlerteDonneesNonLues);
        Assert.Equal("Refus. " + Gs1DataMatrix.AlerteDonneesNonLues, Gs1DataMatrix.AvecAlerte("Refus.", true));
        Assert.Equal("Refus.", Gs1DataMatrix.AvecAlerte("Refus.", false));
        Assert.True(Gs1DataMatrix.DonneesNonLuesDans(" 01" + Gtin + "10" + "LOT7" + Gs + "240" + "REF" + "17" + "270131 "));
        Assert.False(Gs1DataMatrix.DonneesNonLuesDans("01" + Gtin + "17" + "270131" + "10" + "L1"));
        Assert.False(Gs1DataMatrix.DonneesNonLuesDans("2000000000077"));   // étiquette interne : pas un Data Matrix
        Assert.False(Gs1DataMatrix.DonneesNonLuesDans(null));
        Assert.False(Gs1DataMatrix.DonneesNonLuesDans("   "));
    }
}
