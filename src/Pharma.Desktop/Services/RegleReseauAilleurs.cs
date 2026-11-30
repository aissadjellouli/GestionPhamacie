using Pharma.Shared;

namespace Pharma.Desktop.Services;

/// <summary>
/// Recherche ailleurs (réseaux d'officines) sur le poste, décisions du titulaire du 2026-11-30 : quand la proposer, la montrer désactivée ou ne
/// rien montrer, d'après l'état de zone rendu par le serveur de l'officine (lui-même lu au central, source de vérité).
/// </summary>
public static class RegleReseauAilleurs
{
    /// <summary>
    /// Lien « Disponible ailleurs » de la caisse. Visible faux : rien n'est montré (état illisible, interrupteur de l'éditeur faux, aucun
    /// réseau utilisable selon un central antérieur). Message non nul : lien grisé avec cette cause (synchronisation non activée, central
    /// injoignable, membre d'aucun réseau). Droit et pack G : vérifiés avant par l'écran.
    /// </summary>
    public static (bool Visible, string? Message) Lien(EtatZonePosteDto? e) => e switch
    {
        null => (false, null),
        // Interrupteur de l'éditeur coupé (réponse du central) : rien, même pour une officine membre d'aucun réseau
        { Disponible: true, Actif: false } => (false, null),
        { Message: { Length: > 0 } m } => (true, m),
        { Disponible: true, Actif: true } when e.Membre == true || e.Reseaux.Any(x => x.Pret) => (true, null),
        _ => (false, null)
    };

    /// <summary>Recherche dans Stock › Réseau d'officines : message court qui la désactive, null si elle est possible (ou état inconnu).</summary>
    public static string? Blocage(EtatZonePosteDto? e) => e?.Message is { Length: > 0 } m ? m : null;

    /// <summary>Code de blocage « serveur central injoignable » (ResultatEtatZone.BlocageInjoignable, serveur de l'officine).</summary>
    public const string BlocageInjoignable = "injoignable";

    /// <summary>
    /// Groupe du titulaire, serveur central injoignable (décision du titulaire du 2026-11-30, ancien comportement rétabli) : la DERNIÈRE
    /// RÉPONSE gardée pour ce produit et cette quantité s'affiche avec son heure ; seule une NOUVELLE recherche est grisée, avec le message
    /// court. Les autres causes (synchronisation non activée, membre d'aucun réseau) ne montrent aucune réponse gardée.
    /// </summary>
    public static bool MontrerReponseGardee(EtatZonePosteDto? e) => e?.Blocage == BlocageInjoignable;

    /// <summary>Bandeau d'une réponse gardée : « Réponse de 14 h 05 — serveur central injoignable » (du jour), sinon avec la date.</summary>
    public static string BandeauReponseGardee(DateTime reponduLeLocal, DateTime maintenantLocal) =>
        (reponduLeLocal.Date == maintenantLocal.Date
            ? $"Réponse de {reponduLeLocal.Hour} h {reponduLeLocal:mm}"
            : $"Réponse du {reponduLeLocal.ToString("dd'/'MM", System.Globalization.CultureInfo.InvariantCulture)} à {reponduLeLocal.Hour} h {reponduLeLocal:mm}")
        + " — serveur central injoignable";
}
