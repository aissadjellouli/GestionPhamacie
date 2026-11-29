using Pharma.Shared;

namespace Pharma.Desktop.Services;

/// <summary>
/// Lot RSG (pharmacies de garde) : gardes du jour et rappel vus du poste, relus toutes les 2 minutes au plus au serveur de l'officine, qui les
/// garde en mémoire après les avoir lues au serveur central (jamais d'attente du central ici). Sert l'afficheur client et la barre d'état.
/// Tant que rien n'a été lu (ou si le serveur ne sait rien aujourd'hui), aucune garde n'est montrée.
/// </summary>
public sealed class GardesDuPoste(ApiClient api)
{
    private static readonly TimeSpan Duree = TimeSpan.FromMinutes(2);
    private GardesPosteDto? etat;
    private DateTime luLeUtc;

    public GardesPosteDto? Etat => etat;

    /// <summary>Pharmacies de garde du jour pas encore terminées, la plus proche d'abord.</summary>
    public IReadOnlyList<GardeJourDto> EnCours() =>
        etat is { Disponible: true } e ? e.Jour.Where(g => g.Fin > DateTimeOffset.Now).OrderBy(g => g.Debut).ToList() : [];

    /// <summary>Rappel de la barre d'état : prochaine garde de l'officine aujourd'hui ou demain ; null si rien.</summary>
    public RappelGardeDto? Rappel => etat is { Disponible: true, Rappel: { } r } && r.Fin > DateTimeOffset.Now ? r : null;

    /// <summary>Relit si la lecture a plus de 2 minutes ; vrai si ce qui s'affiche a changé.</summary>
    public async Task<bool> ChargerAsync(bool forcer = false)
    {
        if (!forcer && etat is not null && DateTime.UtcNow - luLeUtc < Duree) return false;
        var (d, _) = await api.GardesJourAsync();
        if (d is null) return false;
        var avant = Signature(etat);
        (etat, luLeUtc) = (d, DateTime.UtcNow);
        return avant != Signature(d);
    }

    private static string Signature(GardesPosteDto? e) =>
        e is null ? "" : $"{e.Disponible}|{e.Rappel?.Debut:o}|" + string.Join(";", e.Jour.Select(g => $"{g.Nom}|{g.Debut:o}|{g.Fin:o}|{g.Moi}"));
}
