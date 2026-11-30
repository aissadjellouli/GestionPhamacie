namespace Pharma.Desktop.Services;

/// <summary>
/// Revue n° 19 : avertissement avant l'expiration du jeton (12 h) au milieu d'une vente : l'employé termine ou met en attente la vente et se
/// reconnecte, au lieu de découvrir l'écran de connexion au scan suivant (le panier est de toute façon gardé en mémoire et rendu).
/// </summary>
public static class ExpirationSession
{
    /// <summary>Délai avant l'expiration à partir duquel l'avertissement s'affiche.</summary>
    public static readonly TimeSpan Preavis = TimeSpan.FromMinutes(15);

    /// <summary>Vrai dans les <see cref="Preavis"/> qui précèdent l'expiration (jeton encore valable).</summary>
    public static bool Proche(DateTime expireLeUtc, DateTime maintenantUtc) =>
        expireLeUtc > maintenantUtc && expireLeUtc - maintenantUtc <= Preavis;

    public static string Message(DateTime expireLeUtc) =>
        $"Votre session se termine à {expireLeUtc.ToLocalTime():HH:mm} : terminez ou mettez en attente la vente en cours, puis reconnectez-vous "
        + "(un panier en cours à l’expiration est gardé sur ce poste et rendu à la reconnexion).";
}
