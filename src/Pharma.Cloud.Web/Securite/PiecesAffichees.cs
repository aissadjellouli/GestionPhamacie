using System.Collections.Concurrent;
using System.Security.Cryptography;

namespace Pharma.Cloud.Web.Securite;

/// <summary>
/// Version légère, sous-lot 1f : photo de l'agrément déchiffrée et nettoyée, gardée en MÉMOIRE seulement, 2 minutes, pour la seule session de
/// l'éditeur qui l'a ouverte (référence tirée au sort dans l'adresse de l'image) ; jamais en base, dans un journal ni sur disque. Octets effacés
/// à l'échéance. La CSP des écrans (img-src 'self') interdit les images « data: » : l'image passe par une route des écrans.
/// </summary>
public sealed class PiecesAffichees : IDisposable
{
    public static readonly TimeSpan Duree = TimeSpan.FromMinutes(2);
    /// <summary>Audit 1e, point 4 : purge par minuterie (sans attendre un nouvel appel), toutes les 30 secondes.</summary>
    public static readonly TimeSpan Purge = TimeSpan.FromSeconds(30);

    private readonly TimeProvider horloge;
    private readonly ITimer minuterie;

    public PiecesAffichees(TimeProvider horloge)
    {
        this.horloge = horloge;
        minuterie = horloge.CreateTimer(_ => Purger(), null, Purge, Purge);
    }

    private sealed record Entree(long Session, Guid Demande, byte[] Octets, string Type, DateTimeOffset Expire);

    private readonly ConcurrentDictionary<string, Entree> entrees = new();

    /// <summary>Efface les images échues (appelée par la minuterie et à chaque appel).</summary>
    public void Purger()
    {
        foreach (var (cle, e) in entrees)
            if (e.Expire < horloge.GetUtcNow() && entrees.TryRemove(cle, out var retiree)) CryptographicOperations.ZeroMemory(retiree.Octets);
    }

    public string Garder(long session, Guid demande, byte[] octets, string type)
    {
        Purger();
        var reference = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(16));
        entrees[reference] = new Entree(session, demande, octets, type, horloge.GetUtcNow().Add(Duree));
        return reference;
    }

    /// <summary>Image de la référence pour cette session et cette demande, tant qu'elle n'est pas échue (relue tant qu'elle vaut : rechargement de la page).</summary>
    public (byte[] Octets, string Type)? Lire(string? reference, long session, Guid demande)
    {
        Purger();
        if (reference is null || !entrees.TryGetValue(reference, out var e)) return null;
        // Audit 1e, point 4 : une COPIE est servie, pour que l'effacement à l'échéance ne vide pas le tableau pendant l'envoi de la réponse
        return e.Session == session && e.Demande == demande && e.Expire >= horloge.GetUtcNow() ? (e.Octets.ToArray(), e.Type) : null;
    }

    /// <summary>Arrêt du serveur : minuterie arrêtée, toutes les images effacées.</summary>
    public void Dispose()
    {
        minuterie.Dispose();
        foreach (var cle in entrees.Keys)
            if (entrees.TryRemove(cle, out var e)) CryptographicOperations.ZeroMemory(e.Octets);
    }

    public int Nombre => entrees.Count;
}
