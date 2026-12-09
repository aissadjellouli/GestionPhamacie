namespace Pharma.Desktop.Services;

/// <summary>
/// Service matériel, lot 5 (écran « Matériel et service ») : libellés des valeurs rendues par le serveur central (script 108), mêmes mots que
/// les écrans de l'éditeur (Pharma.Cloud.Web, MaterielLibelles). Une valeur inconnue est affichée telle quelle.
/// </summary>
public static class LibellesMateriel
{
    public static readonly IReadOnlyList<(string Cle, string Libelle)> Types =
    [
        ("ordinateur", "Ordinateur"), ("imprimante_ticket", "Imprimante ticket"), ("imprimante_etiquettes", "Imprimante d’étiquettes"),
        ("scanner_douchette", "Scanner et douchette"), ("tiroir_caisse", "Tiroir-caisse"), ("afficheur_client", "Afficheur client"),
        ("onduleur", "Onduleur"), ("monnayeur", "Monnayeur"), ("lecteur_carte", "Lecteur de carte"),
    ];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> TypesFormule =
        [("poste_caisse", "Poste de caisse"), ("poste_gestion", "Poste de gestion"), ("serveur", "Serveur de l’officine")];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> Natures =
        [("panne", "Panne"), ("remplacement_poste", "Remplacement d’un ordinateur"), ("reinstallation", "Réinstallation de nos logiciels")];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> EtatsParc = [("en_service", "En service"), ("en_panne", "En panne"), ("retire", "Retiré")];

    public static readonly IReadOnlyList<(string Cle, string Libelle)> Genres =
        [("demande", "Demande de devis"), ("devis", "Devis"), ("intervention", "Intervention")];

    private static readonly IReadOnlyList<(string Cle, string Libelle)> EtatsDemande =
        [("nouvelle", "Reçue, en attente"), ("devis", "Devis en préparation"), ("sans_suite", "Classée sans suite")];

    private static readonly IReadOnlyList<(string Cle, string Libelle)> EtapesDevis =
    [
        ("envoye", "Devis envoyé"), ("accepte", "Devis accepté"), ("paye", "Payé"), ("commande", "Commandé au fournisseur"), ("livre", "Livré"),
        ("installe", "Installé"), ("annule", "Annulé"),
    ];

    private static readonly IReadOnlyList<(string Cle, string Libelle)> StatutsIntervention =
        [("ouverte", "Ouverte"), ("prise_en_charge", "Prise en charge"), ("chez_fournisseur", "Chez le fournisseur"), ("terminee", "Terminée"), ("annulee", "Annulée")];

    public static string Libelle(IReadOnlyList<(string Cle, string Libelle)> liste, string? cle) =>
        cle is null ? "—" : liste.FirstOrDefault(x => x.Cle == cle) is { Libelle: { } l } ? l : cle;

    /// <summary>Type d'un élément de l'offre : type de formule pour une formule, type de matériel pour un article.</summary>
    public static string TypeOffre(string genre, string type) => genre == "formule" ? "Formule · " + Libelle(TypesFormule, type) : Libelle(Types, type);

    /// <summary>État d'un élément suivi selon son genre.</summary>
    public static string Etat(string genre, string etat) => genre switch
    {
        "demande" => Libelle(EtatsDemande, etat),
        "devis" => Libelle(EtapesDevis, etat),
        _ => Libelle(StatutsIntervention, etat)
    };

    /// <summary>Élément encore en cours (filtre « En cours » du suivi).</summary>
    public static bool EnCours(string genre, string etat) => genre switch
    {
        "demande" => etat == "nouvelle",
        "devis" => etat is not ("installe" or "annule"),
        _ => etat is not ("terminee" or "annulee")
    };

    /// <summary>Objet d'un élément suivi : nombre de lignes (demande, devis) ou nature (intervention).</summary>
    public static string Objet(string genre, string? objet) => genre == "intervention" ? Libelle(Natures, objet)
        : int.TryParse(objet, out var n) ? n switch { 0 => "Message seul", 1 => "1 ligne", _ => $"{n} lignes" } : "—";

    /// <summary>Garant d'un matériel posé : le fournisseur (avec son nom) ou l'éditeur.</summary>
    public static string Garant(string garant, string? nom) => garant == "editeur" ? "L’éditeur" : string.IsNullOrWhiteSpace(nom) ? "Le fournisseur" : nom;

    public static string Garantie(int? mois) => mois is null or 0 ? "—" : mois == 1 ? "1 mois" : $"{mois} mois";
}
