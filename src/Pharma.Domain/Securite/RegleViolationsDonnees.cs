namespace Pharma.Domain.Securite;

/// <summary>
/// Inventaire des violations de données (loi 18-07, rédaction de la loi 25-11 ; script 253 ; docs/registre-activites-traitement.md § 3) :
/// l'officine (responsable du traitement) prévient l'ANPDP sous 5 jours au plus après la découverte [jours calendaires depuis le jour de la
/// découverte : décision du titulaire du 2026-12-14] ; l'éditeur (sous-traitant) prévient l'officine sous 24 heures (contrat). Jours calendaires, comptés depuis le jour de la découverte.
/// Rien ne s'efface ni ne se modifie : une suite (notification, information des personnes, mesure, clôture) s'ajoute.
/// </summary>
public static class RegleViolationsDonnees
{
    public const string NatureConfidentialite = "confidentialite";
    public const string NatureIntegrite = "integrite";
    public const string NatureDisponibilite = "disponibilite";

    public const string OrigineOfficine = "officine";
    public const string OrigineEditeur = "editeur";
    public const string OrigineTiers = "tiers";

    public const string SuiviNotificationAnpdp = "notification_anpdp";
    public const string SuiviInformationPersonnes = "information_personnes";
    public const string SuiviMesure = "mesure";
    public const string SuiviCloture = "cloture";

    /// <summary>Délai de notification à l'ANPDP, en jours calendaires après la découverte.</summary>
    public const int DelaiNotificationJours = 5;
    /// <summary>Notification « proche de l'échéance » : il reste ce nombre de jours ou moins.</summary>
    public const int JoursProche = 2;
    /// <summary>Une découverte ne se saisit pas plus d'un an après coup (date à vérifier).</summary>
    public const int AncienneteMaxJours = 366;

    public const int DescriptionMax = 2000;
    public const int DonneesMax = 1000;
    public const int PersonnesMax = 1000;
    public const int MesuresMax = 2000;
    public const int TexteSuiviMax = 2000;
    public const int ReferenceMax = 200;

    public static readonly IReadOnlyDictionary<string, string> Natures = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [NatureConfidentialite] = "Confidentialité : accès ou divulgation non autorisés",
        [NatureIntegrite] = "Intégrité : données modifiées ou altérées",
        [NatureDisponibilite] = "Disponibilité : données perdues ou détruites",
    };

    public static readonly IReadOnlyDictionary<string, string> Origines = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [OrigineOfficine] = "Découverte par l’officine",
        [OrigineEditeur] = "Signalée par l’éditeur (sous-traitant)",
        [OrigineTiers] = "Signalée par un tiers",
    };

    public static readonly IReadOnlyDictionary<string, string> Suivis = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        [SuiviNotificationAnpdp] = "Notification à l’ANPDP",
        [SuiviInformationPersonnes] = "Information des personnes concernées",
        [SuiviMesure] = "Mesure complémentaire",
        [SuiviCloture] = "Clôture",
    };

    /// <summary>Dernier jour pour prévenir l'ANPDP : jour de la découverte + 5 jours calendaires.</summary>
    public static DateOnly EcheanceNotification(DateOnly decouverteLe) => decouverteLe.AddDays(DelaiNotificationJours);

    public static int JoursRestants(DateOnly echeance, DateOnly aujourdhui) => echeance.DayNumber - aujourdhui.DayNumber;

    /// <summary>
    /// État de la notification : « notifiee » (ANPDP prévenue), sinon « en_retard » (échéance dépassée), « proche » (2 jours ou moins) ou
    /// « a_notifier ».
    /// </summary>
    public static string EtatNotification(bool notifiee, DateOnly echeance, DateOnly aujourdhui)
    {
        if (notifiee) return "notifiee";
        var reste = JoursRestants(echeance, aujourdhui);
        return reste < 0 ? "en_retard" : reste <= JoursProche ? "proche" : "a_notifier";
    }
}
