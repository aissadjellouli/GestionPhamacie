namespace Pharma.Desktop.Services;

/// <summary>
/// Revue n° 81 : saisie d'un écran (réception en cours) gardée EN MÉMOIRE sur le poste quand la session se ferme et que la mise en attente
/// sur le serveur n'est pas sûre : jeton refusé (expiré, révoqué, repli de bascule : rien n'est envoyé avec lui), ou envoi lancé dont la
/// réponse n'est pas encore connue. Jamais de copie sur disque ; effacée après reprise ou à la fermeture du logiciel. Rendue à l'employé qui
/// se reconnecte sur ce poste et rouvre l'écran, sauf si l'envoi a finalement réussi (la saisie est alors dans la liste d'attente du serveur :
/// la rendre aussi la doublerait).
/// </summary>
public sealed class SaisieGardee<T> where T : class
{
    private readonly object verrou = new();
    private (T Saisie, Task<(long? Id, string? Erreur)>? Envoi)? gardee;

    public bool EnAttente { get { lock (verrou) return gardee is not null; } }

    /// <param name="envoi">Mise en attente lancée sur le serveur (null : rien n'a été envoyé).</param>
    public void Garder(T saisie, Task<(long? Id, string? Erreur)>? envoi) { lock (verrou) gardee = (saisie, envoi); }

    /// <summary>
    /// Rend la saisie gardée (une seule fois), après la fin de l'envoi s'il y en a eu un : null si rien n'est gardé, ou si l'envoi a réussi
    /// (<paramref name="miseEnAttente"/> donne alors son numéro).
    /// </summary>
    public async Task<(T? Saisie, long? MiseEnAttente)> ReprendreAsync()
    {
        (T Saisie, Task<(long? Id, string? Erreur)>? Envoi)? g;
        lock (verrou) { g = gardee; gardee = null; }
        if (g is not { } v) return (null, null);
        if (v.Envoi is null) return (v.Saisie, null);
        (long? Id, string? Erreur) r;
        try { r = await v.Envoi; }
        catch (Exception e) when (e is System.Net.Http.HttpRequestException or TaskCanceledException or InvalidOperationException) { r = (null, e.Message); }
        return r.Id is { } id ? (null, id) : (v.Saisie, null);
    }

    public void Effacer() { lock (verrou) gardee = null; }
}
