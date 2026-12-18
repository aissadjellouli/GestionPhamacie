using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace Pharma.Domain.Reprise;

/// <summary>Ce que la reprise attend de l'ancien logiciel (tables de transit du schéma import).</summary>
/// <summary>HistoriqueChifa : ventes Chifa passées de l'ancien logiciel, gardées en lecture (aucune vente recréée, script 114).</summary>
/// <summary>HistoriqueMdn : factures MDN (conventions militaires), même historique des organismes en lecture seule (script 121).</summary>
public enum CibleReprise { Produits, Stock, Fournisseurs, Clients, HistoriqueChifa, HistoriqueMdn }

public enum NatureValeur { Texte, Identifiant, CodeBarre, Nombre, Date, Telephone, Designation }

/// <summary>
/// Identifiants lus dans l'ancienne base (colonne « identifiant » des produits et des grossistes proposés) : une colonne d'une autre table
/// dont les valeurs s'y retrouvent y renvoie (le produit d'un lot, son grossiste), même sous un nom illisible.
/// <paramref name="Referentiel"/> : valeurs d'exemple reconnues dans la nomenclature et le catalogue de Pharma Officine.
/// </summary>
public sealed record LiensReprise(IReadOnlySet<string>? ClesProduits, IReadOnlySet<string>? ClesFournisseurs, ReferentielReprise? Referentiel = null);

/// <summary>
/// Valeurs d'exemple de l'ancienne base retrouvées dans Pharma Officine : désignations dont le premier mot est une marque ou une DCI
/// de la nomenclature nationale (ou du catalogue), n° d'enregistrement de la nomenclature (ou du catalogue), codes-barres du catalogue.
/// </summary>
public sealed record ReferentielReprise(IReadOnlySet<string> Designations, IReadOnlySet<string> NumerosEnregistrement, IReadOnlySet<string> CodesBarres)
{
    public bool EstVide => Designations.Count == 0 && NumerosEnregistrement.Count == 0 && CodesBarres.Count == 0;
}

/// <param name="Code">Colonne de la table de transit (ex. ref_source, nom).</param>
/// <param name="MotsCles">Mots trouvés dans les noms de colonnes des logiciels de gestion (normalisés : minuscules, sans accents).</param>
public sealed record ChampCible(string Code, string Libelle, bool Obligatoire, NatureValeur Nature, params string[] MotsCles);

public sealed record ColonneSource(string Nom, string Type, IReadOnlyList<string?> Exemples);
public sealed record TableSource(string Nom, long? Lignes, IReadOnlyList<ColonneSource> Colonnes);

/// <summary>Table proposée pour une cible et correspondance champ → colonne (null : pas trouvé). Score entre 0 et 1.</summary>
public sealed record PropositionReprise(CibleReprise Cible, string? Table, double Score, IReadOnlyDictionary<string, string?> Colonnes);

/// <summary>
/// Détection de la structure de l'ancien logiciel : les noms des tables et des colonnes, et les valeurs d'exemple
/// (codes-barres EAN-13 valides, dates, nombres, téléphones), donnent une correspondance PROPOSÉE avec un score.
/// Elle doit toujours être confirmée ou corrigée par une personne : le sens d'une colonne ne se devine pas toujours.
/// </summary>
public static partial class DetectionReprise
{
    public static readonly IReadOnlyDictionary<CibleReprise, ChampCible[]> Champs = new Dictionary<CibleReprise, ChampCible[]>
    {
        [CibleReprise.Produits] =
        [
            new("ref_source", "Identifiant du produit", true, NatureValeur.Identifiant, "code", "codeart", "code_art", "ref", "reference", "id", "idproduit", "id_produit", "cod", "num",
                "n", "code_pdt", "item_id", "product_id"),
            new("nom", "Désignation", true, NatureValeur.Designation, "designation", "libelle", "nom", "produit", "article", "denomination", "lib", "medicament",
                "designas", "designas_pdt", "name", "item_name", "product_name"),
            new("code_barre", "Code-barres", false, NatureValeur.CodeBarre, "codebarre", "code_barre", "barre", "ean", "ean13", "gencod", "gtin", "cb", "codeb", "barcode"),
            new("num_enregistrement", "N° d'enregistrement", false, NatureValeur.Identifiant, "enregistrement", "num_enr", "numenr", "amm", "decision", "nenr"),
            new("dosage", "Dosage", false, NatureValeur.Texte, "dosage", "dose", "strength"),
            new("forme", "Forme", false, NatureValeur.Texte, "forme", "presentation", "galenique", "form", "dosage_form"),
            new("prix_vente", "Prix de vente", false, NatureValeur.Nombre, "pv", "prix_vente", "prixvente", "ppa", "prix_public", "prixpublic", "pu", "prix",
                "price", "retail_price", "sale_price", "selling_price"),
            new("prix_achat", "Prix d'achat", false, NatureValeur.Nombre, "pa", "prix_achat", "prixachat", "pachat", "cout", "pamp", "cost", "unit_cost", "purchase_price", "prix_d_achat"),
            // Psychotrope, liste I ou II, libre : appliquée au chargement si elle est plus stricte que celle de la nomenclature.
            // « categorie » n'en est plus un synonyme (2026-11-20) : la catégorie d'un ancien logiciel (médicament, parapharmacie…) n'est pas une classe
            new("classe", "Classe réglementaire", false, NatureValeur.Texte, "classe", "tableau", "liste", "psycho", "reglementation", "toxique", "controlled")
        ],
        [CibleReprise.Stock] =
        [
            new("ref_produit", "Produit", true, NatureValeur.Identifiant, "code", "codeart", "code_art", "ref", "ref_produit", "idproduit", "id_produit", "produit", "article", "cod",
                "medicament", "code_pdt", "item_id", "item", "product_id", "product", "art", "art_id"),
            new("quantite", "Quantité", true, NatureValeur.Nombre, "qte", "quantite", "stock", "qty", "quantity", "qt", "nb"),
            new("numero_lot", "N° de lot", false, NatureValeur.Texte, "lot", "nlot", "n_lot", "num_lot", "numlot", "nolot", "batch", "batch_no", "batch_number", "lot_no"),
            new("date_peremption", "Péremption", false, NatureValeur.Date, "peremption", "perem", "date_exp", "dateexp", "exp", "expiration", "ddp", "dlu", "dpe",
                "expiry", "expiry_date"),
            new("fournisseur_ref", "Grossiste", false, NatureValeur.Identifiant, "fournisseur", "frs", "codefrs", "code_frs", "grossiste", "idfournisseur", "fourn",
                "supplier", "supplier_id"),
            // Prix d'achat de ce lot ; sans lui, celui du produit
            new("prix_achat", "Prix d'achat du lot", false, NatureValeur.Nombre, "pa", "prix_achat", "prixachat", "pachat", "cout", "pamp", "cost", "unit_cost", "purchase_price", "prix_d_achat")
        ],
        [CibleReprise.Fournisseurs] =
        [
            new("ref_source", "Identifiant du grossiste", true, NatureValeur.Identifiant, "code", "codefrs", "code_frs", "ref", "id", "idfournisseur", "cod", "num", "numfrs", "num_frs", "supplier_id"),
            new("raison_sociale", "Raison sociale", true, NatureValeur.Texte, "raison", "raison_sociale", "raisonsociale", "nom", "libelle", "designation", "societe",
                "company", "company_name", "supplier_name", "name"),
            new("telephone", "Téléphone", false, NatureValeur.Telephone, "tel", "telephone", "phone", "mobile", "gsm"),
            new("solde", "Solde (dette)", false, NatureValeur.Nombre, "solde", "dette", "du", "credit", "reste", "balance", "balance_due")
        ],
        [CibleReprise.Clients] =
        [
            new("ref_source", "Identifiant du client", true, NatureValeur.Identifiant, "code", "codecli", "code_cli", "ref", "id", "idclient", "cod", "num", "numcli", "num_cli", "nclient", "customer_id"),
            new("nom", "Nom", true, NatureValeur.Texte, "nom", "name", "nomclient", "last_name", "lastname", "surname"),
            new("prenom", "Prénom", false, NatureValeur.Texte, "prenom", "firstname"),
            new("telephone", "Téléphone", false, NatureValeur.Telephone, "tel", "telephone", "phone", "mobile", "gsm"),
            new("num_assure", "N° d'assuré", false, NatureValeur.Identifiant, "assure", "nss", "numassure", "num_assure", "chifa", "carte", "immatriculation", "insurance", "insurance_no"),
            new("solde_credit", "Crédit en cours", false, NatureValeur.Nombre, "credit", "solde", "dette", "reste", "du")
        ],
        // Historique des ventes Chifa (lecture seule, script 114) : facture, date, assuré, montants
        [CibleReprise.HistoriqueChifa] =
        [
            new("num_facture", "N° de facture", true, NatureValeur.Identifiant, "facture", "num_facture", "numfacture", "nfacture", "nfact", "num_fact", "numfact", "fact"),
            new("date_facture", "Date de la facture", true, NatureValeur.Date, "date", "date_facture", "datefacture", "date_vente", "datevente", "dfact"),
            new("num_assure", "N° d'assuré", false, NatureValeur.Identifiant, "assure", "nss", "numassure", "num_assure", "immatriculation", "carte"),
            new("nom_assure", "Nom de l'assuré", false, NatureValeur.Texte, "nom", "nom_assure", "nomassure", "beneficiaire", "malade"),
            new("montant_total", "Montant total", false, NatureValeur.Nombre, "total", "montant", "montant_total", "mt", "mttotal", "ttc"),
            new("part_chifa", "Part Chifa (organisme)", false, NatureValeur.Nombre, "part_chifa", "partchifa", "cnas", "casnos", "organisme", "tiers", "rembourse", "part_caisse"),
            new("part_assure", "Part de l'assuré", false, NatureValeur.Nombre, "part_assure", "partassure", "ticket", "ticket_moderateur", "reste_a_payer"),
            // CNAS ou CASNOS (121) ; vide : « Chifa » sans précision
            new("organisme", "Organisme (CNAS ou CASNOS)", false, NatureValeur.Texte, "caisse_assurance", "regime", "cnas_casnos", "type_assurance", "assurance")
        ],
        // Historique des factures MDN, conventions militaires (lecture seule, script 121). [À VÉRIFIER] format réel inconnu :
        // aucun modèle de feuille MDN dans le dépôt, tout reste réglable par le profil de reprise.
        [CibleReprise.HistoriqueMdn] =
        [
            new("num_facture", "N° de facture ou de feuille", true, NatureValeur.Identifiant, "facture", "feuille", "num_facture", "numfacture", "num_feuille", "bordereau", "nfact"),
            new("date_facture", "Date de la facture", true, NatureValeur.Date, "date", "date_facture", "datefacture", "date_vente", "date_feuille", "dfact"),
            new("num_affilie", "N° d'affilié", false, NatureValeur.Identifiant, "affilie", "matricule", "num_affilie", "numaffilie", "immatriculation", "carte"),
            new("nom_affilie", "Nom de l'affilié", false, NatureValeur.Texte, "nom", "nom_affilie", "nomaffilie", "beneficiaire", "militaire"),
            new("montant_total", "Montant total", false, NatureValeur.Nombre, "total", "montant", "montant_total", "mt", "mttotal", "ttc"),
            new("part_mdn", "Part MDN", false, NatureValeur.Nombre, "part_mdn", "partmdn", "mdn", "organisme", "tiers", "rembourse", "part_caisse"),
            new("part_assure", "Part de l'assuré", false, NatureValeur.Nombre, "part_assure", "partassure", "ticket", "ticket_moderateur", "reste_a_payer")
        ]
    };

    private static readonly IReadOnlyDictionary<CibleReprise, string[]> IndicesTable = new Dictionary<CibleReprise, string[]>
    {
        [CibleReprise.Produits] = ["produit", "article", "medic", "prod", "catalogue", "nomenclature", "art", "item", "drug"],
        [CibleReprise.Stock] = ["stock", "lot", "inventaire", "lots", "batch", "inventory"],
        [CibleReprise.Fournisseurs] = ["fournisseur", "frs", "grossiste", "fourn", "labo", "supplier", "vendor", "wholesaler"],
        [CibleReprise.Clients] = ["client", "patient", "malade", "assure", "cli", "customer"],
        [CibleReprise.HistoriqueChifa] = ["chifa", "facture", "vente", "historique", "cnas", "casnos", "tiers"],
        [CibleReprise.HistoriqueMdn] = ["mdn", "militaire", "armee", "convention", "defense"]
    };

    /// <summary>Seuil en dessous duquel aucune table n'est proposée.</summary>
    public const double ScoreMinimum = 0.35;

    public static IReadOnlyList<PropositionReprise> Proposer(IReadOnlyList<TableSource> tables, LiensReprise? liens = null) =>
        Enum.GetValues<CibleReprise>().Select(c => ProposerPour(c, tables, liens)).ToList();

    public static PropositionReprise ProposerPour(CibleReprise cible, IReadOnlyList<TableSource> tables, LiensReprise? liens = null)
    {
        PropositionReprise? meilleure = null;
        foreach (var t in tables)
        {
            var p = Evaluer(cible, t, liens);
            if (meilleure is null || p.Score > meilleure.Score) meilleure = p;
        }
        return meilleure is { Score: >= ScoreMinimum }
            ? meilleure
            : new PropositionReprise(cible, null, meilleure?.Score ?? 0, Champs[cible].ToDictionary(c => c.Code, _ => (string?)null));
    }

    /// <summary>Correspondance d'une table pour une cible : chaque champ prend la meilleure colonne libre.</summary>
    public static PropositionReprise Evaluer(CibleReprise cible, TableSource table, LiensReprise? liens = null)
    {
        var champs = Champs[cible];
        var libres = table.Colonnes.ToList();
        var correspondance = new Dictionary<string, string?>();
        double total = 0, poids = 0;

        // Les champs obligatoires choisissent en premier
        foreach (var champ in champs.OrderByDescending(c => c.Obligatoire))
        {
            var cles = cible != CibleReprise.Stock ? null
                : champ.Code == "ref_produit" ? liens?.ClesProduits
                : champ.Code == "fournisseur_ref" ? liens?.ClesFournisseurs : null;
            var (col, scoreCol) = libres.Select(c => (c, Score(champ, c, cles, liens?.Referentiel))).OrderByDescending(x => x.Item2).FirstOrDefault();
            var p = champ.Obligatoire ? 2.0 : 1.0;
            poids += p;
            if (col is not null && scoreCol >= 0.4)
            {
                correspondance[champ.Code] = col.Nom;
                libres.Remove(col);
                total += p * scoreCol;
            }
            else correspondance[champ.Code] = null;
        }

        var scoreChamps = poids == 0 ? 0 : total / poids;
        var obligatoiresTrouves = champs.Where(c => c.Obligatoire).All(c => correspondance[c.Code] is not null);
        // Indice de la table : son nom, sinon son nom abrégé (« prd », « stk », « fou »), sinon son contenu
        var nomTable = Normaliser(table.Nom);
        var indice = IndicesTable[cible].Any(nomTable.Contains) ? 1.0
            : nomTable.Split('_').Any(j => IndicesTable[cible].Any(i => Abreviation(j, i))) ? 0.7
            : IndiceContenu(cible, table, correspondance, liens) ? 0.6 : 0.0;
        var score = obligatoiresTrouves ? 0.75 * scoreChamps + 0.25 * indice : 0.5 * scoreChamps * 0.5;
        if (table.Lignes == 0) score *= 0.5;    // table vide : sans doute pas la bonne
        // Un grossiste n'a pas de n° d'assuré : une table qui en a est celle des patients
        if (cible == CibleReprise.Fournisseurs && table.Colonnes.Any(c => Majorite(c, EstNumeroAssure))) score *= 0.8;
        return new PropositionReprise(cible, table.Nom, Math.Round(score, 3), correspondance);
    }

    /// <summary>
    /// Score d'une colonne pour un champ : nom (mots-clés, puis abréviations), valeurs d'exemple, et lien vers une autre table
    /// (<paramref name="cles"/> : identifiants de la table liée).
    /// </summary>
    public static double Score(ChampCible champ, ColonneSource colonne, IReadOnlySet<string>? cles = null, ReferentielReprise? referentiel = null)
    {
        var nom = Normaliser(colonne.Nom);
        var jetons = nom.Split('_', StringSplitOptions.RemoveEmptyEntries);
        var compact = nom.Replace("_", "");
        double scoreNom = 0;
        foreach (var mot in champ.MotsCles)
        {
            var m = mot.Replace("_", "");
            // Le nom entier passe avant un mot du nom (« batch_no » avant « batch_id » pour le n° de lot)
            if (compact == m) { scoreNom = 1; break; }
            if (jetons.Contains(mot)) scoreNom = Math.Max(scoreNom, 0.95);
            if (m.Length >= 3 && compact.Contains(m)) scoreNom = Math.Max(scoreNom, 0.7);
        }
        // Abréviation : « prd » pour produit, « fou » pour fournisseur, « rsoc » pour raison sociale (lettres du mot, dans l'ordre)
        if (scoreNom < 0.6 && champ.MotsCles.Any(mot => jetons.Any(j => Abreviation(j, mot.Replace("_", ""))))) scoreNom = 0.6;

        // Le produit et le n° d'un lot ne sont pas pris sur le code de son grossiste (« LOT_FRS_CODE » contient « code » et « lot »)
        if (champ.Code is "ref_produit" or "numero_lot" && jetons.Any(MotsGrossiste.Contains)) scoreNom *= 0.5;

        var valeurs = Valeurs(colonne);
        double scoreValeurs = valeurs.Count == 0 ? 0.5 : champ.Nature switch
        {
            NatureValeur.CodeBarre => Part(valeurs, EstEan13),
            NatureValeur.Date => Math.Max(Part(valeurs, v => LireDate(v) is not null), TypeDate(colonne.Type) ? 1 : 0),
            NatureValeur.Nombre => Part(valeurs, v => LireNombre(v) is not null),
            NatureValeur.Telephone => Part(valeurs, EstTelephone),
            NatureValeur.Identifiant => Part(valeurs, v => v.Length <= 30),
            _ => Part(valeurs, v => v.Any(char.IsLetter))
        };

        // Le contenu parle quand le nom ne dit rien (colonne « C3 ») ; un vrai code-barres se reconnaît même sous un nom inattendu
        if (valeurs.Count >= 2) scoreNom = Math.Max(scoreNom, IndiceValeurs(champ, valeurs, cles, referentiel));
        return scoreNom == 0 ? 0.2 * scoreValeurs : 0.65 * scoreNom + 0.35 * scoreValeurs;
    }

    /// <summary>Ce que les valeurs seules disent d'une colonne pour un champ (0 : rien). Toujours moins qu'un nom reconnu.</summary>
    private static double IndiceValeurs(ChampCible champ, List<string> v, IReadOnlySet<string>? cles, ReferentielReprise? referentiel)
    {
        // Valeurs retrouvées dans la nomenclature ou le catalogue : le signal de contenu le plus sûr (la moitié des exemples suffit :
        // un ancien catalogue a aussi de la parapharmacie, absente de la nomenclature)
        if (Connues(champ, referentiel) is { Count: > 0 } connues && Part(v, connues.Contains) >= 0.5) return 0.8;
        // Lien : les valeurs se retrouvent parmi les identifiants de la table liée. Des identifiants tout en chiffres (1, 2, 3…)
        // se confondent avec des quantités : le lien compte alors moins.
        if (cles is { Count: > 0 } && Part(v, cles.Contains) >= 0.9)
            return cles.Take(200).All(k => k.All(char.IsAsciiDigit)) ? 0.5 : 0.85;
        var s = champ.Nature switch
        {
            NatureValeur.CodeBarre when Part(v, EstEan13) >= 0.8 => 0.6,
            NatureValeur.Designation when Part(v, x => Dosage().IsMatch(x)) >= 0.5 => 0.6,     // « PARACETAMOL 500 MG CP »
            NatureValeur.Telephone when Part(v, EstTelephone) >= 0.8 => 0.5,
            NatureValeur.Date when Part(v, x => LireDate(x) is not null) >= 0.8 => 0.45,
            _ => 0.0
        };
        if (champ.Code == "num_assure" && Part(v, EstNumeroAssure) >= 0.8) s = Math.Max(s, 0.6);
        // Quantité : nombres entiers, pas une suite 1, 2, 3… (numéro de ligne)
        if (champ.Code == "quantite" && Part(v, x => long.TryParse(x, out _)) == 1 && !Suite(v)) s = Math.Max(s, 0.45);
        if (champ.Code == "ref_source" && EstCode(v)) s = Math.Max(s, 0.45);
        // Nom d'une personne ou d'une société : des lettres, sans chiffres
        if (champ.Obligatoire && champ.Nature == NatureValeur.Texte && Part(v, x => x.Any(char.IsLetter) && !x.Any(char.IsDigit)) >= 0.8)
            s = Math.Max(s, 0.4);
        return s;
    }

    /// <summary>Indice de la table par son contenu, quand son nom ne dit rien (« T1 ») : codes-barres ou désignations de médicaments,
    /// n° d'assuré, lots qui renvoient aux produits.</summary>
    private static bool IndiceContenu(CibleReprise cible, TableSource t, Dictionary<string, string?> correspondance, LiensReprise? liens)
    {
        ColonneSource? Col(string code) => correspondance.TryGetValue(code, out var n) && n is not null ? t.Colonnes.First(c => c.Nom == n) : null;
        bool Vrai(string code, Func<string, bool> test) => Col(code) is { } c && Majorite(c, test);
        var r = liens?.Referentiel;
        bool Connu(string code, IReadOnlySet<string>? connues) =>
            connues is { Count: > 0 } && Col(code) is { } c && Valeurs(c) is { Count: >= 2 } v && Part(v, connues.Contains) >= 0.5;
        return cible switch
        {
            CibleReprise.Produits => Vrai("code_barre", EstEan13) || Vrai("nom", x => Dosage().IsMatch(x))
                || Connu("nom", r?.Designations) || Connu("num_enregistrement", r?.NumerosEnregistrement) || Connu("code_barre", r?.CodesBarres),
            CibleReprise.Clients => Vrai("num_assure", EstNumeroAssure),
            CibleReprise.Stock => liens?.ClesProduits is { Count: > 0 } k && Vrai("ref_produit", k.Contains) && Col("date_peremption") is not null,
            _ => false
        };
    }

    /// <summary>
    /// Abréviation d'un mot : 3 ou 4 lettres, même première lettre, les autres dans l'ordre du mot (« prd » → produit, « fou » → fournisseur,
    /// « sld » → solde). Un mot-clé connu (« code », « date ») n'est jamais pris pour une abréviation.
    /// </summary>
    public static bool Abreviation(string court, string mot)
    {
        if (court.Length is < 3 or > 4 || mot.Length < 4 || court.Length >= mot.Length || court[0] != mot[0]
            || court.Any(char.IsDigit) || TousMotsCles.Contains(court)) return false;
        var i = 0;
        foreach (var ch in mot)
            if (i < court.Length && ch == court[i]) i++;
        return i == court.Length;
    }

    private static readonly HashSet<string> TousMotsCles =
        Champs.Values.SelectMany(c => c).SelectMany(c => c.MotsCles).Select(m => m.Replace("_", "")).ToHashSet();

    /// <summary>Valeurs du référentiel qui valent pour le champ (désignation, n° d'enregistrement, code-barres du produit).</summary>
    private static IReadOnlySet<string>? Connues(ChampCible champ, ReferentielReprise? r) =>
        r is null ? null
        : champ.Nature == NatureValeur.Designation ? r.Designations
        : champ.Nature == NatureValeur.CodeBarre ? r.CodesBarres
        : champ.Code == "num_enregistrement" ? r.NumerosEnregistrement : null;

    private static List<string> Valeurs(ColonneSource c) =>
        c.Exemples.Where(v => !string.IsNullOrWhiteSpace(v)).Select(v => v!.Trim()).ToList();

    private static bool Majorite(ColonneSource c, Func<string, bool> test)
    {
        var v = Valeurs(c);
        return v.Count >= 2 && Part(v, test) >= 0.8;
    }

    /// <summary>N° d'assuré de base : 12 chiffres.</summary>
    public static bool EstNumeroAssure(string v) => v.Length == 12 && v.All(char.IsAsciiDigit);

    private static bool EstTelephone(string v) => Telephone().IsMatch(v.Replace(" ", "").Replace(".", "").Replace("-", ""));

    /// <summary>Identifiant d'une ligne : valeurs toutes différentes, sans espace, courtes ; ni code-barres, ni n° d'assuré,
    /// ni téléphone, ni date, ni montant.</summary>
    private static bool EstCode(List<string> v) =>
        v.Distinct(StringComparer.OrdinalIgnoreCase).Count() == v.Count
        && v.All(x => x.Length <= 20 && !x.Any(char.IsWhiteSpace) && !x.Contains('.') && !x.Contains(','))
        && Part(v, EstEan13) < 0.5 && Part(v, EstNumeroAssure) < 0.5 && Part(v, EstTelephone) < 0.5 && Part(v, x => LireDate(x) is not null) < 0.5;

    private static bool Suite(List<string> v)
    {
        var n = v.Select(x => long.TryParse(x, out var k) ? k : long.MinValue).ToList();
        return n.Count >= 2 && n.Zip(n.Skip(1)).All(p => p.Second == p.First + 1);
    }

    private static readonly HashSet<string> MotsGrossiste = ["frs", "fournisseur", "fourn", "grossiste", "supplier", "vendor", "codefrs", "fou", "grs"];

    /// <summary>Colonne de données personnelles : ses exemples sont masqués à l'écran (noms et téléphones de patients).</summary>
    public static bool EstPersonnelle(string table, string colonne)
    {
        var c = Normaliser(colonne);
        if (Regex.IsMatch(c, "(prenom|tel|phone|mobile|gsm|adresse|email|mail|assure|nss|naissance|carte|immatriculation)")) return true;
        return Regex.IsMatch(Normaliser(table), "(client|patient|malade|assure)") && Regex.IsMatch(c, "(^|_)nom");
    }

    public static string Normaliser(string s)
    {
        var d = s.Trim().ToLowerInvariant().Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder();
        foreach (var ch in d)
        {
            if (CharUnicodeInfo.GetUnicodeCategory(ch) == UnicodeCategory.NonSpacingMark) continue;
            sb.Append(char.IsLetterOrDigit(ch) ? ch : '_');
        }
        return Regex.Replace(sb.ToString(), "_+", "_").Trim('_');
    }

    public static bool EstEan13(string v) =>
        v.Length == 13 && v.All(char.IsAsciiDigit) &&
        (10 - v.Take(12).Select((c, i) => (c - '0') * (i % 2 == 0 ? 1 : 3)).Sum() % 10) % 10 == v[12] - '0';

    public static DateOnly? LireDate(string v)
    {
        string[] formats = ["dd/MM/yyyy", "d/M/yyyy", "yyyy-MM-dd", "dd-MM-yyyy", "dd.MM.yyyy", "MM/yyyy", "yyyyMMdd", "dd/MM/yy",
                            "yyyy-MM-dd HH:mm:ss", "dd/MM/yyyy HH:mm:ss", "yyyy-MM-dd HH:mm:ss.fff"];
        return DateTime.TryParseExact(v, formats, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? DateOnly.FromDateTime(d) : null;
    }

    public static decimal? LireNombre(string v)
    {
        var s = v.Replace(" ", "").Replace(" ", "").Replace("DA", "", StringComparison.OrdinalIgnoreCase);
        if (s.Contains(',') && !s.Contains('.')) s = s.Replace(',', '.');
        else if (s.Contains(',') && s.Contains('.')) s = s.Replace(",", "");
        return decimal.TryParse(s, NumberStyles.Number, CultureInfo.InvariantCulture, out var n) ? n : null;
    }

    private static bool TypeDate(string type) => Regex.IsMatch(type.ToLowerInvariant(), "date|time");

    private static double Part(List<string> valeurs, Func<string, bool> test) => valeurs.Count(test) / (double)valeurs.Count;

    [GeneratedRegex(@"\d+(?:[.,]\d+)?\s?(?:mg|g|ml|mcg|µg|ui|%)(?![a-z])", RegexOptions.IgnoreCase)]
    private static partial Regex Dosage();

    [GeneratedRegex(@"^(\+213|0)[5-7]\d{8}$|^0\d{8,9}$")]
    private static partial Regex Telephone();
}
