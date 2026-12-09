using System.Globalization;

namespace Pharma.Cloud.Web.Donnees;

/// <summary>
/// Service matériel, lot 1 (script central 102) : listes fermées et libellés des écrans de l'éditeur (fournisseurs, catalogue, formules).
/// Les clés sont celles de la base ; une valeur hors liste n'est jamais envoyée comme filtre.
/// </summary>
public static class MaterielLibelles
{
    public const string PageFournisseurs = "/materiel/fournisseurs";
    public const string PageCatalogue = "/materiel/catalogue";
    public const string PageFormules = "/materiel/formules";
    public const string PageCommandes = "/materiel/commandes";
    public const string PageParc = "/materiel/parc";
    public const string PageInterventions = "/materiel/interventions";
    /// <summary>Script central 108 (lot 5) : demandes de devis et pannes signalées depuis le poste des officines.</summary>
    public const string PageDemandes = "/materiel/demandes";
    public const string PageTechnicien = "/interventions";

    private static readonly CultureInfo Fr = CultureInfo.GetCultureInfo("fr-FR");

    public static readonly IReadOnlyList<(string Cle, string Libelle)> Statuts =
        [("discussion", "En discussion"), ("actif", "Actif"), ("arrete", "Arrêté")];

    /// <summary>Modes de vente ouverts (le mode « tout par le central » viendra plus tard).</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Modes =
        [("revente", "Revente"), ("mise_en_relation", "Mise en relation")];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> Types =
    [
        ("ordinateur", "Ordinateur"), ("imprimante_ticket", "Imprimante ticket"), ("imprimante_etiquettes", "Imprimante d'étiquettes"),
        ("scanner_douchette", "Scanner et douchette"), ("tiroir_caisse", "Tiroir-caisse"), ("afficheur_client", "Afficheur client"),
        ("onduleur", "Onduleur"), ("monnayeur", "Monnayeur"), ("lecteur_carte", "Lecteur de carte"),
    ];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> EtatsArticle =
        [("actif", "Au catalogue"), ("inactif", "Retiré du catalogue"), ("essaye", "Essayé avec le logiciel"), ("non_essaye", "Pas encore essayé")];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> TypesFormule =
        [("poste_caisse", "Poste de caisse"), ("poste_gestion", "Poste de gestion"), ("serveur", "Serveur de l'officine")];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> TypesMarge = [("pourcentage", "Pourcentage"), ("montant", "Montant (DA)")];

    // ---- Lot 2 (script central 103) : commandes des officines ----
    /// <summary>Étapes d'une commande, dans leur ordre strict ; « annule » en dehors de la suite.</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Etapes =
    [
        ("brouillon", "Brouillon"), ("envoye", "Devis envoyé"), ("accepte", "Devis accepté"), ("paye", "Payé"), ("commande", "Commandé au fournisseur"),
        ("livre", "Livré"), ("installe", "Installé"), ("annule", "Annulé"),
    ];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> Reglements = [("especes", "Espèces"), ("cheque", "Chèque"), ("virement", "Virement")];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> Monteurs = [("fournisseur", "Le fournisseur"), ("technicien", "Un technicien de l'éditeur")];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> Pieces =
    [
        ("facture_pharmacien", "Facture au pharmacien"), ("facture_achat", "Facture d'achat du fournisseur"),
        ("facture_fournisseur", "Facture du fournisseur au pharmacien"), ("facture_marge", "Facture de marge au fournisseur"), ("reversement", "Reversement de la marge"),
    ];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> EtatsReversement = [("du", "Dû"), ("recu", "Reçu")];

    // ---- Lot 3 (script central 105) : parc installé et garanties ----
    public static readonly IReadOnlyList<(string Cle, string Libelle)> EtatsParc = [("en_service", "En service"), ("en_panne", "En panne"), ("retire", "Retiré")];

    /// <summary>Qui doit la garantie au pharmacien : le fournisseur (par défaut) ou l'éditeur (mode « tout par le central », plus tard).</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Garants = [("fournisseur", "Le fournisseur"), ("editeur", "L'éditeur")];

    /// <summary>Essais faits à la mise en service.</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Essais =
    [
        ("logiciel", "Logiciel lancé"), ("impression", "Impression"), ("tiroir", "Ouverture du tiroir"), ("lecteur", "Lecture d'un code"),
        ("reseau", "Liaison au serveur"), ("onduleur", "Bascule sur l'onduleur"),
    ];

    // ---- Lot 4 (script central 106) : interventions ----
    public static readonly IReadOnlyList<(string Cle, string Libelle)> NaturesIntervention =
        [("panne", "Panne"), ("remplacement_poste", "Remplacement d'un ordinateur"), ("reinstallation", "Réinstallation de nos logiciels")];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> StatutsIntervention =
    [
        ("ouverte", "Ouverte"), ("prise_en_charge", "Prise en charge"), ("chez_fournisseur", "Chez le fournisseur"), ("terminee", "Terminée"),
        ("annulee", "Annulée"),
    ];

    /// <summary>Filtre du statut : « en cours » (ni terminée ni annulée) puis chaque statut.</summary>
    /// <summary>Statuts d'une demande de devis d'une officine (contrainte ck_materiel_demande_statut, script 108).</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> StatutsDemande =
        [("nouvelle", "À traiter"), ("devis", "Devis créé"), ("sans_suite", "Sans suite")];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> FiltresIntervention = [("en_cours", "En cours"), .. StatutsIntervention];

    /// <summary>Historique d'une intervention.</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> EvenementsIntervention =
    [
        ("ouverte", "Ouverte"), ("affectee", "Affectée"), ("renvoyee", "Renvoyée au fournisseur"), ("retour", "Retour du fournisseur"),
        ("rapport", "Rapport"), ("parc", "Nouvel ordinateur"), ("terminee", "Terminée"), ("annulee", "Annulée"),
    ];

    /// <summary>Filtre des garanties de la liste du parc.</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> FiltresGarantie = [("30j", "Finit dans les 30 jours"), ("echue", "Échues")];

    /// <summary>Étape qui suit, en ordre strict ; null après « installe » ou « annule ».</summary>
    public static string? EtapeSuivante(string? etape) => etape switch
    {
        "brouillon" => "envoye", "envoye" => "accepte", "accepte" => "paye", "paye" => "commande", "commande" => "livre", "livre" => "installe", _ => null,
    };

    /// <summary>Lignes, mode et validité : modifiables tant que le devis n'est pas accepté.</summary>
    public static bool DevisModifiable(string? etape) => etape is "brouillon" or "envoye";

    /// <summary>Annulation possible avant la livraison.</summary>
    public static bool Annulable(string? etape) => etape is "brouillon" or "envoye" or "accepte" or "paye" or "commande";

    /// <summary>Pièces suivies dès le devis accepté, jamais sur une commande annulée.</summary>
    public static bool PiecesOuvertes(string? etape) => etape is "accepte" or "paye" or "commande" or "livre" or "installe";

    /// <summary>Types de pièce admis selon le mode de vente.</summary>
    public static IEnumerable<(string Cle, string Libelle)> PiecesDuMode(string? mode) => mode == "revente"
        ? Pieces.Where(p => p.Cle is "facture_pharmacien" or "facture_achat")
        : Pieces.Where(p => p.Cle is "facture_fournisseur" or "facture_marge" or "reversement");

    /// <summary>Clé gardée seulement si elle est dans la liste (sinon null : pas de filtre).</summary>
    public static string? Parmi(IReadOnlyList<(string Cle, string Libelle)> liste, string? cle) => liste.Any(x => x.Cle == cle) ? cle : null;

    public static string Libelle(IReadOnlyList<(string Cle, string Libelle)> liste, object? cle) =>
        cle is string c ? liste.FirstOrDefault(x => x.Cle == c) is { Libelle: { } l } ? l : c : "—";

    public static string Montant(object? valeur) => valeur is decimal d ? d.ToString("N2", Fr) + " DA" : "—";

    /// <summary>Montant sans la devise, pour une colonne dont l'en-tête la porte déjà.</summary>
    public static string Nombre(object? valeur) => valeur is decimal d ? d.ToString("N2", Fr) : "—";

    /// <summary>Marge par défaut d'un article : « 10 % » ou « 250,00 DA ».</summary>
    public static string Marge(object? type, object? valeur) => valeur is not decimal d ? "—"
        : type as string == "montant" ? Montant(d) : d.ToString("0.##", Fr) + " %";

    /// <summary>Nombre décimal remis dans un champ de saisie (virgule, sans séparateur de milliers).</summary>
    public static string? Saisie(object? valeur) => valeur is decimal d ? d.ToString("0.##", Fr) : null;

    public static string Jour(object? valeur) => valeur switch
    {
        DateOnly j => j.ToString("dd/MM/yyyy", Fr),
        DateTime j => j.ToString("dd/MM/yyyy", Fr),
        _ => "—",
    };

    /// <summary>Date et heure d'Algérie (« 08/12/2026 14:05 ») ; « — » si absente.</summary>
    public static string Moment(object? valeur) => HeureAlger.Texte(valeur);

    /// <summary>Date au format des champs de type date (« aaaa-mm-jj ») ; null si absente.</summary>
    public static string? JourChamp(object? valeur) => valeur switch
    {
        DateOnly j => j.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        DateTime j => j.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
        _ => null,
    };

    /// <summary>Montant saisi (« 30 000,50 », « 30000.5 ») : deux décimales au plus, jamais négatif ; null si illisible (la base refuse alors le champ).</summary>
    public static decimal? MontantSaisi(string? texte)
    {
        var t = (texte ?? "").Replace(" ", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal).Replace(" ", "", StringComparison.Ordinal)
            .Replace(',', '.');
        return t.Length is > 0 and <= 16 && decimal.TryParse(t, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var d) ? d : null;
    }

    /// <summary>Entier saisi (0 à 9 999) ; null si illisible.</summary>
    public static int? EntierSaisi(string? texte) =>
        int.TryParse((texte ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n <= 9999 ? n : null;
}
