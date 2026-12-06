using System.Globalization;

namespace Pharma.Cloud.Web.Donnees;

/// <summary>Un réglage de l'étape « ordonnance et réservation » : clé de la base, libellé, unité et bornes (celles de cloud_ecran_patient_delais, script 091).</summary>
public sealed record ReglagePatient(string Cle, string Libelle, string Detail, string Unite, int Min, int Max, bool Horaire = false);

/// <summary>
/// Tracodex Qarib « ordonnance et réservation », lot C7 : libellés et règles pures des écrans de l'éditeur (listes fermées, jamais saisies).
/// Les bornes des réglages sont celles que la base revérifie (script 091) ; un test les compare au script.
/// </summary>
public static class PatientsLibelles
{
    /// <summary>Route de l'écran d'accueil ; les autres en dépendent : /patients/delais, /charte, /signalements, /recours, /sanctions, /relais.</summary>
    public const string Page = "/patients";

    /// <summary>Préfixe des champs du formulaire des délais : sans lui, « code_faux_… » serait pris pour un code de confirmation et jamais gardé après un refus (SaisiesGardees).</summary>
    public const string PrefixeChamp = "d_";

    /// <summary>Réglages, dans l'ordre d'affichage (quatre par rangée de l'écran « Délais et seuils »). Libellé court sur l'écran, détail en infobulle.</summary>
    public static readonly IReadOnlyList<ReglagePatient> Delais =
    [
        new("delai_choix_minutes", "Réponse du pharmacien", "Délai de réponse du pharmacien du choix en cours, avant le passage au choix suivant", "min", 5, 240),
        new("delai_proposition_minutes", "Proposition d'officine", "Délai laissé au pharmacien pour proposer une officine qui complète, avant la cascade du central", "min", 1, 120),
        new("delai_confirmation_minutes", "Confirmation du complément", "Délai de confirmation du complément par l'officine retenue", "min", 5, 240),
        new("delai_accord_minutes", "Accord du patient", "Délai de réponse du patient à une proposition d'officine ou à une sortie de sa wilaya", "min", 5, 240),
        new("refus_confirmation_max", "Refus avant « au comptoir »", "Refus de confirmation d'un complément avant d'inviter le patient à voir au comptoir", "", 1, 5),
        new("refus_seuil_cloture", "Refus avant clôture", "Refus comptés sur la période qui entraînent la clôture du compte", "", 3, 20),
        new("refus_periode_jours", "Période des refus", "Période de calcul des refus comptés", "j", 1, 365),
        new("blocage_cloture_jours", "Blocage après clôture", "Durée du blocage du numéro après une clôture de compte", "j", 30, 3650),
        new("blocage_signalement_jours", "Blocage après signalement", "Durée du blocage du compte et du numéro après un signalement confirmé", "j", 30, 3650),
        new("infirmes_seuil", "Infirmés avant alerte", "Signalements infirmés d'une officine, sur la période, qui déclenchent l'alerte de l'éditeur", "", 1, 50),
        new("infirmes_jours", "Période des infirmés", "Période de calcul des signalements infirmés", "j", 7, 365),
        new("recours_jours", "Délai d'un recours", "Délai pour trancher un recours du patient", "j", 1, 60),
        new("renvois_max", "Renvois après illisible", "Renvois d'une photo permis après un jugement « illisible »", "", 0, 5),
        new("photo_jours_max", "Conservation d'une photo", "Durée maximale de conservation d'une photo chiffrée", "j", 1, 7),
        new("horaire_defaut_debut_min", "Ouverture par défaut", "Heure d'ouverture comptée pour une officine sans horaires publiés (HH:MM)", "", 0, 1439, true),
        new("horaire_defaut_fin_min", "Fermeture par défaut", "Heure de fermeture comptée pour une officine sans horaires publiés (HH:MM)", "", 1, 1440, true),
        new("conservation_dossier_jours", "Conservation d'un dossier", "Durée de conservation d'un dossier terminé", "j", 7, 365),
        new("code_faux_max", "Codes faux avant alerte", "Essais de code faux, sur la période, qui déclenchent l'alerte", "", 3, 100),
        new("code_faux_minutes", "Période des codes faux", "Période de calcul des essais de code faux", "min", 1, 240),
        new("non_retiree_seuil_rappel", "Non retirées : rappel", "Réservations non retirées (annulées par le pharmacien ou échues) sur la période qui déclenchent le rappel à l'ordre dans Qarib", "", 1, 20),
        new("non_retiree_seuil_suspension", "Non retirées : suspension", "Réservations non retirées sur la période qui suspendent les réservations du patient (son compte reste ouvert)", "", 2, 50),
        new("non_retiree_periode_jours", "Période des non retirées", "Période de calcul des réservations non retirées", "j", 1, 365),
        new("non_retiree_suspension_jours", "Durée de la suspension", "Durée de la suspension des réservations du patient après trop de réservations non retirées", "j", 1, 365),
        // Limites d'envoi (script 098, « go A B » du 2026-12-05) : remises au service patient par le relais, appliquées aux nouveaux envois
        new("ordonnances_actives_max", "Ordonnances en cours", "Ordonnances en cours au plus par patient ; au-delà, l'envoi est refusé avec un message explicite", "", 1, 20),
        new("ordonnances_jour_max", "Envois par 24 heures", "Envois au plus par patient sur 24 heures glissantes ; au-delà, le patient lit l'heure du prochain envoi possible", "", 1, 50),
    ];

    /// <summary>Texte des bornes d'un réglage (« 5–240 min », « 00:00–23:59 »).</summary>
    public static string Bornes(ReglagePatient r) =>
        r.Horaire ? $"{Heure(r.Min)}–{Heure(r.Max)}" : $"{r.Min}–{r.Max}{(r.Unite.Length == 0 ? "" : " " + r.Unite)}";

    /// <summary>Minutes depuis minuit → « HH:MM » (1440 → « 24:00 »).</summary>
    public static string Heure(int minutes) => $"{minutes / 60:00}:{minutes % 60:00}";

    /// <summary>Texte saisi « H:MM » ou « HH:MM » → minutes depuis minuit ; null si illisible (la base refuse alors avec le statut « format »).</summary>
    public static int? Minutes(string? texte)
    {
        var morceaux = texte?.Trim().Split(':');
        if (morceaux is not { Length: 2 } || morceaux[0].Length is < 1 or > 2 || morceaux[1].Length != 2) return null;
        if (!int.TryParse(morceaux[0], NumberStyles.None, CultureInfo.InvariantCulture, out var h) || !int.TryParse(morceaux[1], NumberStyles.None, CultureInfo.InvariantCulture, out var m) || m > 59) return null;
        return h * 60 + m;
    }

    /// <summary>Valeur saisie d'un réglage : horaire « HH:MM » ou entier (chiffres seuls) ; null si illisible.</summary>
    public static int? Valeur(ReglagePatient r, string? texte) => r.Horaire ? Minutes(texte) : VitrineLibelles.Entier(texte);

    /// <summary>Valeur affichée d'un réglage enregistré (horaire en « HH:MM »).</summary>
    public static string Afficher(ReglagePatient r, object? valeur) =>
        valeur is int n ? (r.Horaire ? Heure(n) : n.ToString(CultureInfo.InvariantCulture)) : "";

    /// <summary>Durée en jours dite en années quand elle en fait un nombre rond (730 → « 2 ans », 365 → « 1 an »), sinon en jours.</summary>
    public static string Duree(int jours) => jours >= 365 && jours % 365 == 0 ? (jours == 365 ? "1 an" : $"{jours / 365} ans") : $"{jours} jours";

    // ------------------------------------------------------------------ signalements
    public static readonly IReadOnlyList<(string Cle, string Libelle)> EtatsSignalement = [("ouvert", "À décider"), ("confirme", "Confirmés"), ("infirme", "Infirmés")];

    public static string? EtatSignalement(string? etat) => EtatsSignalement.Any(e => e.Cle == etat) ? etat : null;

    public static string LibelleEtatSignalement(string? etat) => etat switch { "ouvert" => "À décider", "confirme" => "Confirmé", "infirme" => "Infirmé", _ => etat ?? "—" };

    public static string ClasseEtatSignalement(string? etat) => etat switch { "ouvert" => "attention", "confirme" => "urgent", _ => "ok" };

    public static string LibelleMotifSignalement(string? motif) => motif switch
    {
        "falsification" => "Falsification", "trafic" => "Trafic", "menace" => "Menace", "autre" => "Autre", _ => motif ?? "—",
    };

    /// <summary>Wilaya d'une officine : toujours « code · nom » (jamais le code seul quand le nom est connu).</summary>
    public static string Wilaya(object? code, object? nom) => (code, nom) switch
    {
        (string c, string n) when c.Length > 0 && n.Length > 0 => $"{c} · {n}",
        (string c, _) when c.Length > 0 => c,
        _ => "—",
    };

    // ------------------------------------------------------------------ statistiques (script central 100)
    /// <summary>Auteur de la fin d'une réservation, dans l'ordre d'affichage (code du central, libellé de l'écran).</summary>
    public static readonly IReadOnlyList<(string Cle, string Libelle)> AuteursAnnulation =
    [
        ("patient", "Patient"), ("employe", "Employé de la pharmacie"), ("echeance", "Échéance sans retrait"), ("signalement", "Signalement d'une ordonnance"),
        ("compte_supprime", "Compte du patient supprimé"), ("central", "Serveur central"), ("inconnu", "Auteur non conservé"),
    ];

    public static string LibelleAuteurAnnulation(string? auteur) => AuteursAnnulation.FirstOrDefault(a => a.Cle == auteur).Libelle ?? auteur ?? "—";

    /// <summary>Motif d'un rejet (jugement non conforme) ou d'un déclin à la réception.</summary>
    public static string LibelleMotifRejet(string? motif) => motif switch
    {
        "illisible" => "Illisible", "expiree" => "Ordonnance expirée", "incomplete" => "Incomplète", "psychotrope_sensible" => "Psychotrope ou produit sensible", "falsification" => "Falsification",
        "pas_de_pharmacien" => "Pas de pharmacien", "fermeture" => "Fermeture", "surcharge" => "Surcharge", "autre" => "Autre", _ => motif ?? "—",
    };

    // ------------------------------------------------------------------ recours
    public static readonly IReadOnlyList<(string Cle, string Libelle)> EtatsRecours = [("ouvert", "À trancher"), ("accepte", "Acceptés"), ("rejete", "Rejetés")];

    public static string? EtatRecours(string? etat) => EtatsRecours.Any(e => e.Cle == etat) ? etat : null;

    public static string LibelleEtatRecours(string? etat) => etat switch { "ouvert" => "À trancher", "accepte" => "Accepté", "rejete" => "Rejeté", _ => etat ?? "—" };

    public static string ClasseEtatRecours(string? etat) => etat switch { "ouvert" => "attention", "rejete" => "urgent", _ => "ok" };

    // ------------------------------------------------------------------ sanctions
    /// <summary>Types de sanction : clé de la base, libellé du filtre (pluriel) et libellé d'une ligne (singulier).</summary>
    public static readonly IReadOnlyList<(string Cle, string Filtre, string Ligne)> TypesSanction =
    [
        ("cloture", "Clôtures de compte", "Clôture du compte"),
        ("suspension_signalement", "Suspensions (signalement)", "Suspension (signalement)"),
        ("blocage_signalement", "Blocages (signalement confirmé)", "Blocage (signalement)"),
        ("suspension_reservations", "Réservations suspendues", "Réservations suspendues"),
        ("rappel", "Rappels (3e refus)", "Rappel (3e refus)"),
        ("dernier", "Derniers avertissements (4e refus)", "Dernier avertissement (4e)"),
    ];

    public static string? TypeSanction(string? type) => TypesSanction.Any(t => t.Cle == type) ? type : null;

    public static string LibelleTypeSanction(string? type) => TypesSanction.FirstOrDefault(t => t.Cle == type).Ligne ?? type ?? "—";

    /// <summary>État d'une sanction : levée (date), en cours (sans fin ou fin à venir) ou terminée.</summary>
    public static string EtatSanction(DateTime? levee, DateTime? fin, DateTime maintenant) =>
        levee is not null ? "Levée" : fin is null || fin > maintenant ? "En cours" : "Terminée";

    public static string LibelleRecoursDeSanction(string? etat) => etat is null ? "Aucun" : LibelleEtatRecours(etat);

    // ------------------------------------------------------------------ relais
    public static string LibelleTypeRelais(string? type) => type switch
    {
        "dossier" => "Dossiers (état d'une ordonnance)", "code" => "Codes de retrait", "message" => "Messages aux patients", "sanction" => "Sanctions posées",
        "sanction_levee" => "Sanctions levées", "activation" => "Activations de compte", "recours" => "Réponses aux recours", "effacement" => "Ordres d'effacement",
        _ => type ?? "—",
    };
}
