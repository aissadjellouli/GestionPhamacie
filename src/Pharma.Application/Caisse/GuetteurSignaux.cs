using Pharma.Application.Administration;

namespace Pharma.Application.Caisse;

/// <summary>
/// Guetteur des signaux (décision du titulaire du 2026-11-29) : toutes les <see cref="Intervalle"/>, UNE lecture pour toute l'officine
/// (et non une par poste) des ventes en attente et des compteurs de la barre d'état ; un signal n'est envoyé que si l'état a changé
/// depuis le passage précédent. Il rattrape ce qu'aucune action ne signale : fin d'une réservation de 15 min (poste planté), compteurs
/// Chifa, traites, journaux, demandes de patients, produits redevenus disponibles par un autre chemin que la réception.
/// Premier passage : état noté, aucun signal. Sans aucun poste abonné : rien n'est lu (la tâche le vérifie).
/// </summary>
public sealed class GuetteurSignaux(ISignauxCaisse signaux)
{
    public static readonly TimeSpan Intervalle = TimeSpan.FromSeconds(30);

    private string? attentes;
    private CompteursBarre? officine;

    /// <summary>Un passage. Ventes et compteurs lus à part : une erreur sur l'un n'empêche pas l'autre (elle remonte à l'appelant après).</summary>
    public Task ExecuterAsync(IVentesEnAttente ventes, ConsulterCompteursBarre compteurs, MemoireCompteursBarre memoire, CancellationToken ct = default) =>
        // Compteurs de l'officine relus frais (la mémoire de 30 s des postes est vidée d'abord)
        ExecuterAsync(ventes, c => { memoire.Vider(); return compteurs.LireOfficineAsync(c); }, ct);

    public async Task ExecuterAsync(IVentesEnAttente ventes, Func<CancellationToken, Task<CompteursBarre>> lireOfficine, CancellationToken ct = default)
    {
        // Liste : identifiants et poste qui tient chaque vente (une réservation qui expire change l'empreinte)
        var liste = await ventes.ListerToutesAsync(ct);
        var empreinte = string.Join(';', liste.OrderBy(v => v.Id).Select(v => $"{v.Id}:{v.RepriseSur}"));
        if (attentes is not null && attentes != empreinte) signaux.Signaler(SortesSignal.Attentes);
        attentes = empreinte;

        var lus = await lireOfficine(ct);
        if (officine is { } avant)
        {
            if (avant.ProduitsDisponibles != lus.ProduitsDisponibles) signaux.Signaler(SortesSignal.Dispo);
            if (avant with { ProduitsDisponibles = 0 } != lus with { ProduitsDisponibles = 0 }) signaux.Signaler(SortesSignal.Compteurs);
        }
        officine = lus;
    }

    /// <summary>Plus aucun abonné : l'état est oublié (au retour d'un poste, le premier passage ne signale rien de périmé).</summary>
    public void Oublier() => (attentes, officine) = (null, null);
}
