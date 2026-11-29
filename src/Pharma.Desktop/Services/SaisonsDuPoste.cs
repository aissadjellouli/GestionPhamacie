using Pharma.Shared;

namespace Pharma.Desktop.Services;

/// <summary>
/// Alerte avant saison (script 191) vue du poste : saisons dont des produits sont à renforcer, relues au serveur de l'officine toutes les
/// 10 minutes au plus (le calcul repose sur l'historique des ventes, gardé en mémoire par le serveur). Sert la pastille de la barre d'état.
/// Sans lecture réussie, rien n'est montré.
/// </summary>
public sealed class SaisonsDuPoste(ApiClient api)
{
    private static readonly TimeSpan Duree = TimeSpan.FromMinutes(10);
    private IReadOnlyList<SaisonSuivieDto>? alertes;
    private DateTime luLeUtc;

    public IReadOnlyList<SaisonSuivieDto>? Alertes => alertes;

    /// <summary>Relit si la lecture a plus de 10 minutes ; vrai si ce qui s'affiche a changé.</summary>
    public async Task<bool> ChargerAsync(bool forcer = false)
    {
        if (!forcer && alertes is not null && DateTime.UtcNow - luLeUtc < Duree) return false;
        var (liste, erreur) = await api.AlertesSaisonsAsync();
        if (erreur is not null) return false;
        var avant = Signature(alertes);
        (alertes, luLeUtc) = (liste, DateTime.UtcNow);
        return avant != Signature(liste);
    }

    private static string Signature(IReadOnlyList<SaisonSuivieDto>? l) =>
        l is null ? "" : string.Join(";", l.Select(s => $"{s.Code}|{s.Debut:o}|{s.ARenforcer}"));
}
