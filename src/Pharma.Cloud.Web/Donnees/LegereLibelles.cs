using System.Globalization;

namespace Pharma.Cloud.Web.Donnees;

/// <summary>
/// Version légère (scripts centraux 110 et 111) : adresses des écrans de l'éditeur, listes fermées (état de l'officine, rubriques de la fiche)
/// et lecture des choix de l'adresse (wilaya, commune). Une valeur hors liste est ignorée, jamais recopiée.
/// </summary>
public static class LegereLibelles
{
    public const string PageListe = "/legeres";
    public const string PageNouvelle = "/legeres/nouvelle";
    public const string PageServices = "/legeres/services";

    /// <summary>États de l'officine légère (contrainte ck_officine_legere_etat du script 110).</summary>
    /// <summary>Script central 115, point 2 du passage en douceur : services tenus à la main en version légère et automatiques avec le logiciel
    /// complet (réponses aux recherches des confrères, échanges qui sortent du stock, « disponible » dans l'application patient : version-legere-etude.md).</summary>
    public static readonly IReadOnlySet<string> AutomatiqueAvecComplet = new HashSet<string>(StringComparer.Ordinal) { "reseaux", "echanges", "application_patient" };
    public static readonly (string Cle, string Libelle)[] Etats = [("active", "Active"), ("suspendue", "Suspendue"), ("resiliee", "Résiliée")];

    /// <summary>Rubriques de la fiche d'une officine légère (fenêtre de la liste).</summary>
    public static readonly (string Cle, string Libelle)[] Rubriques =
        [("fiche", "Fiche"), ("modifier", "Modifier la fiche"), ("etat", "État"), ("services", "Services"), ("agrement", "N° d'agrément"), ("passage", "Passage au logiciel complet")];

    public static string Libelle((string Cle, string Libelle)[] liste, object? cle) =>
        liste.FirstOrDefault(x => x.Cle == cle as string).Libelle ?? "—";

    public static string? Parmi((string Cle, string Libelle)[] liste, string? cle) => liste.Any(x => x.Cle == cle) ? cle : null;

    /// <summary>Code de wilaya de l'adresse ou du formulaire : deux chiffres, sinon null (la base vérifie qu'il existe).</summary>
    public static string? Wilaya(string? v) => v is { Length: 2 } w && w.All(char.IsAsciiDigit) ? w : null;

    /// <summary>Commune choisie : entier positif, sinon null (la base vérifie qu'elle est dans la wilaya).</summary>
    public static int? Commune(string? v) =>
        int.TryParse(v, NumberStyles.None, CultureInfo.InvariantCulture, out var n) && n > 0 ? n : null;

    /// <summary>Clé de service de la forme de la base (ck_legere_service : minuscules et tiret bas, 3 à 30) ; sinon null, jamais recopiée.</summary>
    public static string? Service(string? v) => v is { Length: >= 3 and <= 30 } s && s.All(c => c is (>= 'a' and <= 'z') or '_') ? s : null;

    /// <summary>Choix « ouvrir » ou « fermer » d'un interrupteur ; autre valeur : null (refusée par la base, « inchange »).</summary>
    public static bool? Ouvert(string? v) => v switch { "ouvrir" => true, "fermer" => false, _ => null };

    /// <summary>Services de la version légère (contenu de legere_service, script 110 ; test LegereTitulaireTests) : libellé du courriel.</summary>
    public static readonly (string Cle, string Libelle)[] Services =
    [
        ("reseaux", "Réseaux d'officines"), ("echanges", "Échanges entre confrères"), ("gardes", "Pharmacies de garde"),
        ("recherche", "Recherche d'un produit"), ("application_patient", "Présence dans l'application patient"),
        ("annonces", "Annonces et actualités"), ("ordonnances", "Ordonnances des patients"),
    ];

    public static string LibelleService(string? service) => Services.FirstOrDefault(x => x.Cle == service).Libelle ?? "service";

    /// <summary>État d'un service vu par le titulaire (cloud_ecran_titulaire_legere_services, script 110).</summary>
    public static readonly (string Cle, string Libelle)[] EtatsTitulaire =
        [("ouvert", "Ouvert"), ("suspendu", "Suspendu par l'éditeur"), ("a_venir", "Bientôt")];

    /// <summary>Avertissement après un changement réussi dont le courriel au titulaire n'est pas parti ; null sinon (valeur hors liste ignorée).</summary>
    public static string? AvisNonParti(string? ok, string? avis) => ok is null ? null : avis switch
    {
        "echec" => "Le changement est fait, mais le courriel au titulaire n'est pas parti (envoi en échec) : prévenez-le autrement.",
        "sans_reglage" => "Le changement est fait, mais aucun courriel n'est parti : le réglage « Envoi des codes » (compte d'envoi) est absent ou incomplet.",
        _ => null,
    };

    /// <summary>Valeur de la colonne « État » de « Mes officines » pour une officine légère (Rubriques.Etats).</summary>
    public static string EtatListe(string etat) => "legere_" + etat;

    /// <summary>
    /// « Mes officines » (sous-lot 1c) : pour une officine légère, l'état est le sien, marqué « Version légère » (active, suspendue, résiliée) et
    /// non « en attente d'activation » (aucun certificat ne viendra), et le dernier contact est sans objet (aucun poste). Pas de colonne de plus
    /// (même règle que la liste « Officines » de l'éditeur).
    /// </summary>
    public static TableEcran PourTitulaire(TableEcran table, IReadOnlyDictionary<Guid, string> etatsLegeres)
    {
        var colonnes = table.Colonnes.ToList();
        int iEtat = colonnes.IndexOf("etat"), iContact = colonnes.IndexOf("dernier_contact"), iRetard = colonnes.IndexOf("en_retard");
        var lignes = table.Lignes.Select(l =>
        {
            var valeurs = l.ToList();
            var legere = table.Valeur(l, "id") is Guid id && etatsLegeres.TryGetValue(id, out var etat) ? etat : null;
            if (legere is not null)
            {
                if (iEtat >= 0) valeurs[iEtat] = EtatListe(legere);
                if (iContact >= 0) valeurs[iContact] = null;
                if (iRetard >= 0) valeurs[iRetard] = false;
            }
            return valeurs.ToArray();
        }).ToList();
        return new TableEcran(colonnes, lignes, table.Total);
    }

    /// <summary>État d'un service pour une officine : utilisable seulement si les deux interrupteurs sont ouverts.</summary>
    public static string EtatService(object? general, object? officine) => (general, officine) switch
    {
        (true, true) => "Ouvert",
        (true, _) => "Fermé pour cette officine",
        (_, true) => "En attente de l'ouverture générale",
        _ => "Fermé",
    };
}
