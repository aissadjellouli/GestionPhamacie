using Pharma.Domain.Reprise;

namespace Pharma.Domain.Tests;

public class DetectionRepriseTests
{
    private static ColonneSource C(string nom, params string?[] ex) => new(nom, "VARCHAR", ex);

    private static readonly TableSource Articles = new("ARTICLES", 1200,
    [
        C("CODE_ART", "A001", "A002", "A003"), C("DESIGNATION", "DOLIPRANE 500MG", "AMOXIL 1G", "SINTROM 4MG"),
        C("CB", "6130000000015", "6130000000022", "6130000000107"), C("PV", "120,00", "350,50", "300"), C("PA", "90", "250", "200")
    ]);
    private static readonly TableSource Lots = new("STOCK_LOTS", 3000,
    [
        C("CODE_ART", "A001", "A001", "A002"), C("N_LOT", "L23", "L24", "AMX9"), C("DATE_EXP", "31/12/2027", "30/06/2028", "15/01/2027"),
        C("QTE", "12", "40", "3"), C("CODE_FRS", "F1", "F2", "F1")
    ]);
    private static readonly TableSource Frs = new("FOURNISSEURS", 4, [C("CODE_FRS", "F1", "F2"), C("RAISON_SOC", "Grossiste A", "Grossiste B"), C("SOLDE", "12500,00", "0")]);
    private static readonly TableSource Clients = new("CLIENTS", 900,
        [C("NUM_CLI", "C1", "C2"), C("NOM", "Patient Un", "Patient Deux"), C("TEL", "0550123456", "0661234567"), C("CREDIT", "1500", "0")]);
    private static readonly TableSource Journal = new("JOURNAL_CONNEXIONS", 50000, [C("ID", "1", "2"), C("UTILISATEUR", "admin", "caisse"), C("DATE_HEURE", "2026-01-01 08:00:00")]);

    [Fact]
    public void Chaque_table_utile_est_reconnue_avec_ses_colonnes()
    {
        var p = DetectionReprise.Proposer([Journal, Clients, Lots, Frs, Articles]).ToDictionary(x => x.Cible);
        var prod = p[CibleReprise.Produits];
        Assert.Equal("ARTICLES", prod.Table);
        Assert.Equal(("CODE_ART", "DESIGNATION", "CB", "PV", "PA"),
            (prod.Colonnes["ref_source"], prod.Colonnes["nom"], prod.Colonnes["code_barre"], prod.Colonnes["prix_vente"], prod.Colonnes["prix_achat"]));
        var stock = p[CibleReprise.Stock];
        Assert.Equal("STOCK_LOTS", stock.Table);
        Assert.Equal(("N_LOT", "DATE_EXP", "QTE", "CODE_FRS"),
            (stock.Colonnes["numero_lot"], stock.Colonnes["date_peremption"], stock.Colonnes["quantite"], stock.Colonnes["fournisseur_ref"]));
        Assert.Equal(("FOURNISSEURS", "RAISON_SOC", "SOLDE"),
            (p[CibleReprise.Fournisseurs].Table, p[CibleReprise.Fournisseurs].Colonnes["raison_sociale"], p[CibleReprise.Fournisseurs].Colonnes["solde"]));
        Assert.Equal(("CLIENTS", "NOM", "CREDIT"),
            (p[CibleReprise.Clients].Table, p[CibleReprise.Clients].Colonnes["nom"], p[CibleReprise.Clients].Colonnes["solde_credit"]));
    }

    [Fact]
    public void Table_sans_rapport_non_proposee() =>
        Assert.Null(DetectionReprise.ProposerPour(CibleReprise.Produits, [Journal]).Table);

    [Fact]
    public void Code_barre_reconnu_par_ses_valeurs_meme_sous_un_nom_inattendu()
    {
        var champ = DetectionReprise.Champs[CibleReprise.Produits].First(c => c.Code == "code_barre");
        Assert.True(DetectionReprise.Score(champ, C("ZONE7", "6130000000015", "6130000000022")) >= 0.4);
        Assert.True(DetectionReprise.Score(champ, C("ZONE8", "123", "456")) < 0.4);
    }

    [Theory]
    [InlineData("6130000000107", true)]
    [InlineData("6130000000108", false)]
    [InlineData("613000000010", false)]
    public void Cle_EAN13_verifiee(string code, bool attendu) => Assert.Equal(attendu, DetectionReprise.EstEan13(code));

    [Theory]
    [InlineData("CLIENTS", "NOM", true)]
    [InlineData("CLIENTS", "TEL", true)]
    [InlineData("ARTICLES", "NOM", false)]          // nom d'un produit : visible pour vérifier la correspondance
    [InlineData("FOURNISSEURS", "TELEPHONE", true)]
    public void Donnees_personnelles_masquees(string table, string colonne, bool attendu) =>
        Assert.Equal(attendu, DetectionReprise.EstPersonnelle(table, colonne));

    [Fact]
    public void Lectures_tolerantes()
    {
        Assert.Equal(new DateOnly(2027, 12, 31), DetectionReprise.LireDate("31/12/2027"));
        Assert.Equal(1234.5m, DetectionReprise.LireNombre("1 234,50"));
        Assert.Equal("prix_d_achat_ht", DetectionReprise.Normaliser("Prix d'achat HT"));
    }

    [Fact]
    public void Classe_du_produit_et_prix_d_achat_du_lot_reconnus()
    {
        var articles = new TableSource("ARTICLES", 10,
            [C("CODE_ART", "A001", "A002"), C("DESIGNATION", "LYRICA 150MG", "DOLIPRANE 500MG"), C("CLASSE", "Psychotrope", "Libre")]);
        var lots = new TableSource("STOCK_LOTS", 10,
            [C("CODE_ART", "A001", "A002"), C("N_LOT", "L1", "L2"), C("QTE", "3", "40"), C("PRIX_ACHAT", "612,50", "80")]);
        var p = DetectionReprise.Proposer([articles, lots]).ToDictionary(x => x.Cible);
        Assert.Equal("CLASSE", p[CibleReprise.Produits].Colonnes["classe"]);
        Assert.Equal("PRIX_ACHAT", p[CibleReprise.Stock].Colonnes["prix_achat"]);

        // « PRIX » seul (prix de vente le plus souvent) n'est pas pris pour le prix d'achat du lot
        var stockPrix = new TableSource("STOCK_LOTS", 10, [C("CODE_ART", "A001"), C("QTE", "3"), C("PRIX", "850")]);
        Assert.Null(DetectionReprise.ProposerPour(CibleReprise.Stock, [stockPrix]).Colonnes["prix_achat"]);
    }

    // Trois organisations des bases d'essai (docs/essai-machines-virtuelles.md, 8 quinquies) mal proposées avant le 2026-12-18
    [Fact]
    public void Noms_anglais_reconnus()
    {
        var items = new TableSource("items", 58, [C("item_id", "P00001"), C("item_name", "PARACETAMOL 500 MG CP B/1"), C("barcode", "6130000000015"),
            C("strength", "500 MG"), C("dosage_form", "CP"), C("retail_price", "932.39"), C("unit_cost", "730.41"), C("controlled", "0")]);
        var batches = new TableSource("batches", 87, [C("batch_id", "1"), C("item_id", "P00001"), C("batch_no", "L2301"), C("expiry_date", "2027-12-31"),
            C("quantity", "40"), C("cost", "730.41"), C("supplier_id", "F001")]);
        var suppliers = new TableSource("suppliers", 8, [C("supplier_id", "F001"), C("company", "GROSSISTE A"), C("phone", "0550123456"), C("balance_due", "12500.00")]);
        var customers = new TableSource("customers", 45, [C("customer_id", "C001"), C("last_name", "BENALI"), C("first_name", "Karim"),
            C("mobile", "0661234567"), C("insurance_no", "123456789012"), C("credit", "1500.00")]);
        var p = DetectionReprise.Proposer([items, batches, suppliers, customers]).ToDictionary(x => x.Cible);

        Assert.Equal(("items", "item_id", "item_name", "barcode", "strength", "dosage_form", "retail_price", "unit_cost"),
            (p[CibleReprise.Produits].Table, p[CibleReprise.Produits].Colonnes["ref_source"], p[CibleReprise.Produits].Colonnes["nom"],
             p[CibleReprise.Produits].Colonnes["code_barre"], p[CibleReprise.Produits].Colonnes["dosage"], p[CibleReprise.Produits].Colonnes["forme"],
             p[CibleReprise.Produits].Colonnes["prix_vente"], p[CibleReprise.Produits].Colonnes["prix_achat"]));
        Assert.Equal(("batches", "item_id", "batch_no", "expiry_date", "quantity", "supplier_id", "cost"),
            (p[CibleReprise.Stock].Table, p[CibleReprise.Stock].Colonnes["ref_produit"], p[CibleReprise.Stock].Colonnes["numero_lot"],
             p[CibleReprise.Stock].Colonnes["date_peremption"], p[CibleReprise.Stock].Colonnes["quantite"], p[CibleReprise.Stock].Colonnes["fournisseur_ref"],
             p[CibleReprise.Stock].Colonnes["prix_achat"]));
        Assert.Equal(("suppliers", "supplier_id", "company", "balance_due"),
            (p[CibleReprise.Fournisseurs].Table, p[CibleReprise.Fournisseurs].Colonnes["ref_source"], p[CibleReprise.Fournisseurs].Colonnes["raison_sociale"],
             p[CibleReprise.Fournisseurs].Colonnes["solde"]));
        Assert.Equal(("customers", "last_name", "first_name", "insurance_no"),
            (p[CibleReprise.Clients].Table, p[CibleReprise.Clients].Colonnes["nom"], p[CibleReprise.Clients].Colonnes["prenom"], p[CibleReprise.Clients].Colonnes["num_assure"]));
    }

    [Fact]
    public void Access_en_francais_avec_numeros_et_accents()
    {
        var medic = new TableSource("Médicaments", 58, [C("N°", "P00001"), C("Désignation", "PARACETAMOL 500 MG CP B/1"), C("Code barre", "6130000000015"),
            C("N° enregistrement", "46/67/94H804/29"), C("Prix public", "932,39"), C("Prix d'achat", "730,41"), C("Tableau", "")]);
        var lots = new TableSource("Lots en stock", 87, [C("N° médicament", "P00001"), C("N° de lot", "L2301"), C("Date de péremption", "31/12/2027"),
            C("Quantité", "40"), C("Prix d'achat", "730,41"), C("Grossiste", "F001")]);
        var p = DetectionReprise.Proposer([medic, lots]).ToDictionary(x => x.Cible);

        Assert.Equal(("N°", "Code barre", "N° enregistrement"),
            (p[CibleReprise.Produits].Colonnes["ref_source"], p[CibleReprise.Produits].Colonnes["code_barre"], p[CibleReprise.Produits].Colonnes["num_enregistrement"]));
        Assert.Equal(("Prix d'achat", "Prix d'achat"), (p[CibleReprise.Produits].Colonnes["prix_achat"], p[CibleReprise.Stock].Colonnes["prix_achat"]));
        Assert.Equal(("Lots en stock", "N° médicament", "N° de lot", "Quantité"),
            (p[CibleReprise.Stock].Table, p[CibleReprise.Stock].Colonnes["ref_produit"], p[CibleReprise.Stock].Colonnes["numero_lot"], p[CibleReprise.Stock].Colonnes["quantite"]));
    }

    [Fact]
    public void Produit_du_lot_jamais_pris_sur_le_code_du_grossiste()
    {
        var lots = new TableSource("T_LOT", 87, [C("LOT_ID", "1"), C("LOT_FRS_CODE", "F001"), C("LOT_ART_ID", "12"), C("LOT_NUM", "L2301"), C("LOT_QTE", "40")]);
        var p = DetectionReprise.ProposerPour(CibleReprise.Stock, [lots]);
        Assert.Equal(("LOT_ART_ID", "LOT_NUM", "LOT_FRS_CODE"), (p.Colonnes["ref_produit"], p.Colonnes["numero_lot"], p.Colonnes["fournisseur_ref"]));
    }

    [Fact]
    public void Organisation_a_table_de_tiers_commune_produits_lots_et_vues_des_tiers()
    {
        var produits = new TableSource("produits", 58, [C("code_pdt", "P00001"), C("designas_pdt", "PARACETAMOL 500 MG CP B/1"), C("dosage", "500 MG"),
            C("cd_forme", "CP"), C("psychotrope", "0"), C("prix_vente_pdt", "932.39"), C("n_enregistrement", "46/67/94H804/29")]);
        var stock = new TableSource("stock_produits", 87, [C("code_entree", "E0001"), C("code_pdt", "P00001"), C("numero_lot", "L2301"),
            C("date_peremption", "2027-12-31"), C("qte_stock", "40"), C("prix_achat", "730.41"), C("code_tiers", "F001")]);
        var tiers = new TableSource("tiers", 53, [C("code_tiers", "C001"), C("type_tiers", "C"), C("designas_tiers", "BENALI"), C("tel1", "0661234567"), C("reste_du", "1500")]);
        var clients = new TableSource("v_clients", 45, [C("code_tiers", "C001"), C("nom", "BENALI"), C("prenom", "Karim"), C("tel1", "0661234567"),
            C("num_piece_id", "123"), C("reste_du", "1500")]);
        var frs = new TableSource("v_fournisseurs", 8, [C("code_tiers", "F001"), C("raison_sociale", "GROSSISTE A"), C("tel1", "0550123456"), C("reste_du", "12500")]);
        var chifa = new TableSource("ventes_chifa", 60, [C("num_facture", "000001"), C("date_vente", "2026-01-05"), C("num_assure", "123456789012"),
            C("nom_assure", "BENALI KARIM"), C("mnt_total", "1200.00"), C("part_cnas", "960.00"), C("part_assure", "240.00")]);
        var p = DetectionReprise.Proposer([produits, stock, tiers, clients, frs, chifa]).ToDictionary(x => x.Cible);

        Assert.Equal(("produits", "code_pdt", "designas_pdt"),
            (p[CibleReprise.Produits].Table, p[CibleReprise.Produits].Colonnes["ref_source"], p[CibleReprise.Produits].Colonnes["nom"]));
        Assert.Equal(("stock_produits", "code_pdt"), (p[CibleReprise.Stock].Table, p[CibleReprise.Stock].Colonnes["ref_produit"]));
        Assert.Equal("v_clients", p[CibleReprise.Clients].Table);
        Assert.Equal("v_fournisseurs", p[CibleReprise.Fournisseurs].Table);
        Assert.Equal("ventes_chifa", p[CibleReprise.HistoriqueChifa].Table);
    }

    [Theory]
    [InlineData("prd", "produit", true)]
    [InlineData("fou", "fournisseur", true)]
    [InlineData("rsoc", "raisonsociale", true)]
    [InlineData("stk", "stock", true)]
    [InlineData("code", "codebarre", false)]      // mot-clé connu, jamais une abréviation
    [InlineData("dos", "produit", false)]         // première lettre différente
    [InlineData("prdx", "produit", false)]        // lettre absente
    [InlineData("pr", "produit", false)]          // trop court
    public void Abreviations(string court, string mot, bool attendu) => Assert.Equal(attendu, DetectionReprise.Abreviation(court, mot));

    private static readonly string[] Ean = ["6130366162372", "6138768066557", "6138229349472"];

    [Fact]
    public void Noms_abreges_reconnus()
    {
        var prd = new TableSource("prd", 58, [C("prd_cod", "P00001", "P00002", "P00003"), C("prd_des", "PARACETAMOL 500 MG CP", "AMOXICILLINE 1 G GELULE", "IBUPROFENE 200 MG SIROP"),
            C("prd_cb", Ean), C("prd_pv", "932.39", "1097.16", "430.12"), C("prd_pa", "730.41", "735.62", "301.49")]);
        var stk = new TableSource("stk", 87, [C("stk_prd", "P00001", "P00001", "P00002"), C("stk_lot", "L123456A", "L234567B", "L345678A"),
            C("stk_dpe", "2027-12-31", "2028-06-30", "2027-01-15"), C("stk_qt", "40", "12", "3"), C("stk_fou", "F001", "F002", "F001")]);
        var fou = new TableSource("fou", 8, [C("fou_cod", "F001", "F002"), C("fou_rsoc", "PHARMA NORD DISTRIBUTION", "HODNA PHARM"), C("fou_tl", "021456789", "036123456"), C("fou_sld", "12500.00", "0")]);
        var cli = new TableSource("cli", 45, [C("cli_cod", "C0001", "C0002"), C("cli_nom", "BENALI", "HADDAD"), C("cli_pnm", "AMINA", "KARIM"),
            C("cli_tl", "0661234567", "0551234567"), C("cli_nss", "123456789012", "234567890123"), C("cli_crd", "1500.00", "0")]);
        var p = DetectionReprise.Proposer([cli, fou, stk, prd]).ToDictionary(x => x.Cible);

        Assert.Equal(("prd", "prd_cod", "prd_des", "prd_cb"),
            (p[CibleReprise.Produits].Table, p[CibleReprise.Produits].Colonnes["ref_source"], p[CibleReprise.Produits].Colonnes["nom"], p[CibleReprise.Produits].Colonnes["code_barre"]));
        Assert.Equal(("stk", "stk_prd", "stk_lot", "stk_qt", "stk_fou"),
            (p[CibleReprise.Stock].Table, p[CibleReprise.Stock].Colonnes["ref_produit"], p[CibleReprise.Stock].Colonnes["numero_lot"],
             p[CibleReprise.Stock].Colonnes["quantite"], p[CibleReprise.Stock].Colonnes["fournisseur_ref"]));
        Assert.Equal(("fou", "fou_rsoc", "fou_tl", "fou_sld"),
            (p[CibleReprise.Fournisseurs].Table, p[CibleReprise.Fournisseurs].Colonnes["raison_sociale"], p[CibleReprise.Fournisseurs].Colonnes["telephone"],
             p[CibleReprise.Fournisseurs].Colonnes["solde"]));
        Assert.Equal(("cli", "cli_nom", "cli_pnm", "cli_crd"),
            (p[CibleReprise.Clients].Table, p[CibleReprise.Clients].Colonnes["nom"], p[CibleReprise.Clients].Colonnes["prenom"], p[CibleReprise.Clients].Colonnes["solde_credit"]));
    }

    // Noms qui ne disent rien : seuls le contenu et les liens entre tables désignent les tables et les colonnes
    private static readonly TableSource T1 = new("T1", 58, [C("C1", "P00001", "P00002", "P00003"),
        C("C2", "PARACETAMOL 500 MG CP", "AMOXICILLINE 1 G GELULE", "IBUPROFENE 200 MG SIROP"), C("C3", Ean), C("C4", "932.39", "1097.16", "430.12")]);
    private static readonly TableSource T2 = new("T2", 87, [C("C1", "1", "2", "3"), C("C2", "P00001", "P00001", "P00002"), C("C3", "L123456A", "L234567B", "L345678A"),
        C("C4", "2027-12-31", "2028-06-30", "2027-01-15"), C("C5", "40", "12", "3"), C("C6", "F001", "F002", "F001")]);
    private static readonly TableSource T3 = new("T3", 8, [C("C1", "F001", "F002"), C("C2", "PHARMA NORD DISTRIBUTION", "HODNA PHARM"), C("C3", "021456789", "036123456")]);
    private static readonly TableSource T4 = new("T4", 45, [C("C1", "C0001", "C0002"), C("C2", "BENALI", "HADDAD"), C("C3", "AMINA", "KARIM"),
        C("C4", "0661234567", "0551234567"), C("C5", "123456789012", "234567890123")]);

    [Fact]
    public void Noms_illisibles_tables_reconnues_par_le_contenu()
    {
        var p = DetectionReprise.Proposer([T4, T3, T2, T1]).ToDictionary(x => x.Cible);
        Assert.Equal(("T1", "C1", "C2", "C3"),
            (p[CibleReprise.Produits].Table, p[CibleReprise.Produits].Colonnes["ref_source"], p[CibleReprise.Produits].Colonnes["nom"], p[CibleReprise.Produits].Colonnes["code_barre"]));
        Assert.Equal(("T3", "C1", "C2", "C3"),
            (p[CibleReprise.Fournisseurs].Table, p[CibleReprise.Fournisseurs].Colonnes["ref_source"], p[CibleReprise.Fournisseurs].Colonnes["raison_sociale"],
             p[CibleReprise.Fournisseurs].Colonnes["telephone"]));
        Assert.Equal(("T4", "C2", "C4", "C5"),
            (p[CibleReprise.Clients].Table, p[CibleReprise.Clients].Colonnes["nom"], p[CibleReprise.Clients].Colonnes["telephone"], p[CibleReprise.Clients].Colonnes["num_assure"]));
    }

    [Fact]
    public void Noms_illisibles_lots_relies_aux_produits_et_aux_grossistes()
    {
        var liens = new LiensReprise(new HashSet<string> { "P00001", "P00002", "P00003" }, new HashSet<string> { "F001", "F002" });
        var stock = DetectionReprise.ProposerPour(CibleReprise.Stock, [T4, T3, T2, T1], liens);
        // Le n° de lot n'a rien de reconnaissable dans ses valeurs : laissé à choisir par la personne
        Assert.Equal(("T2", "C2", (string?)null, "C4", "C5", "C6"),
            (stock.Table, stock.Colonnes["ref_produit"], stock.Colonnes["numero_lot"], stock.Colonnes["date_peremption"], stock.Colonnes["quantite"], stock.Colonnes["fournisseur_ref"]));
    }

    [Fact]
    public void Lien_sur_des_identifiants_tout_en_chiffres_compte_moins_qu_un_nom()
    {
        var lots = new TableSource("LOTS", 10, [C("QTE", "1", "2", "5"), C("ART", "2", "1", "3")]);
        var liens = new LiensReprise(new HashSet<string> { "1", "2", "3", "4", "5" }, null);
        var p = DetectionReprise.ProposerPour(CibleReprise.Stock, [lots], liens);
        Assert.Equal(("ART", "QTE"), (p.Colonnes["ref_produit"], p.Colonnes["quantite"]));
    }

    [Fact]
    public void Designations_et_numeros_retrouves_dans_la_nomenclature()
    {
        // Désignations sans dosage ni nom de colonne parlant : seule la nomenclature les reconnaît
        var t = new TableSource("T9", 3, [C("C1", "A1", "A2", "A3"), C("C2", "DOLIPRANE", "AUGMENTIN", "SPASFON"), C("C3", "46/67/94H804/29", "78/12/26E405/32", "85/50/36C641/86")]);
        Assert.Null(DetectionReprise.ProposerPour(CibleReprise.Produits, [t]).Table);

        var connus = new ReferentielReprise(new HashSet<string> { "DOLIPRANE", "AUGMENTIN" }, new HashSet<string> { "46/67/94H804/29", "78/12/26E405/32" }, new HashSet<string>());
        var p = DetectionReprise.ProposerPour(CibleReprise.Produits, [t], new LiensReprise(null, null, connus));
        Assert.Equal(("T9", "C1", "C2", "C3"), (p.Table, p.Colonnes["ref_source"], p.Colonnes["nom"], p.Colonnes["num_enregistrement"]));
    }

    [Fact]
    public void Noms_de_patients_jamais_pris_pour_des_designations_sans_la_nomenclature()
    {
        var connus = new ReferentielReprise(new HashSet<string> { "DOLIPRANE" }, new HashSet<string>(), new HashSet<string>());
        var patients = new TableSource("T8", 3, [C("C1", "C1", "C2", "C3"), C("C2", "BENALI", "HADDAD", "KACI")]);
        Assert.Null(DetectionReprise.ProposerPour(CibleReprise.Produits, [patients], new LiensReprise(null, null, connus)).Table);
    }
}
