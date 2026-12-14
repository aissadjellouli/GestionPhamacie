namespace Pharma.Domain.Securite;

/// <summary>
/// Droits des patients sur leurs données (loi 18-07, art. 35 ; script 243) : accès et rectification gratuits, réponse sous 10 jours.
/// « 10 jours » : le texte lu ne précise pas ouvrables ou calendaires ; jours calendaires retenus [À CONFIRMER avec le juriste].
/// </summary>
public static class RegleDroitsPersonnes
{
    public const string NatureAcces = "acces";
    public const string NatureRectification = "rectification";
    public const string StatutRecue = "recue";
    public const string StatutTraitee = "traitee";
    public const string StatutRefusee = "refusee";

    /// <summary>Délai légal de réponse, en jours calendaires.</summary>
    public const int DelaiJours = 10;
    /// <summary>Une demande à traiter est « proche de l'échéance » quand il lui reste ce nombre de jours ou moins [valeur de départ, à confirmer].</summary>
    public const int JoursProche = 3;
    /// <summary>Ancienneté maximale de la date de réception saisie (une demande ne se saisit pas des mois après coup).</summary>
    public const int AncienneteMaxJours = 60;

    public const int IdentiteMax = 300;
    public const int ObjetMax = 1000;
    public const int NoteMax = 2000;
    public const int MotifMax = 1000;

    public static bool NatureValide(string? nature) => nature is NatureAcces or NatureRectification;

    /// <summary>Échéance : jour de réception + 10 jours calendaires.</summary>
    public static DateOnly Echeance(DateOnly recueLe) => recueLe.AddDays(DelaiJours);

    /// <summary>Jours restants avant l'échéance (négatif : en retard).</summary>
    public static int JoursRestants(DateOnly echeance, DateOnly aujourdhui) => echeance.DayNumber - aujourdhui.DayNumber;

    /// <summary>« en_retard » (échéance dépassée), « proche » (3 jours ou moins) ou « dans_les_temps » ; sans objet pour une demande close.</summary>
    public static string Delai(string statut, DateOnly echeance, DateOnly aujourdhui)
    {
        if (statut != StatutRecue) return "close";
        var reste = JoursRestants(echeance, aujourdhui);
        return reste < 0 ? "en_retard" : reste <= JoursProche ? "proche" : "dans_les_temps";
    }
}
