using System.Collections.Concurrent;

namespace Pharma.Api.Securite;

/// <summary>
/// Jetons révoqués par la déconnexion (POST /api/auth/deconnexion), gardés en mémoire de ce serveur jusqu'à leur expiration : un jeton volé
/// après une déconnexion de la page mobile ne sert plus. Un redémarrage de l'API vide la liste (le jeton, à durée limitée, expire de lui-même) ;
/// la liste n'est pas partagée avec l'autre serveur (même limite que les essais de connexion).
/// </summary>
public sealed class RevocationJetons(TimeProvider? horloge = null)
{
    private readonly ConcurrentDictionary<string, DateTime> revoques = new(StringComparer.Ordinal);
    private readonly TimeProvider temps = horloge ?? TimeProvider.System;

    /// <summary>Nombre de jetons gardés (tests).</summary>
    public int Nombre => revoques.Count;

    public void Revoquer(string? identifiant, DateTime expireUtc)
    {
        if (string.IsNullOrEmpty(identifiant)) return;
        var maintenant = temps.GetUtcNow().UtcDateTime;
        foreach (var (cle, fin) in revoques)
            if (fin <= maintenant) revoques.TryRemove(cle, out _);
        if (expireUtc > maintenant) revoques[identifiant] = expireUtc;
    }

    public bool EstRevoque(string? identifiant) =>
        !string.IsNullOrEmpty(identifiant) && revoques.TryGetValue(identifiant, out var fin) && fin > temps.GetUtcNow().UtcDateTime;
}
