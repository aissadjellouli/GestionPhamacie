namespace Pharma.Application.Commun;

/// <summary>Date et heure du serveur de l'officine (remplaçable en test).</summary>
public interface IHorloge
{
    DateTime MaintenantUtc { get; }
    /// <summary>Jour de l'officine (même fuseau que les journées de la base : celui du serveur).</summary>
    DateOnly Aujourdhui { get; }

    /// <summary>Date et heure locales de l'officine (nom de fichier de sauvegarde, heure d'envoi du rapport du soir).</summary>
    DateTime MaintenantLocal => MaintenantUtc.ToLocalTime();
}
