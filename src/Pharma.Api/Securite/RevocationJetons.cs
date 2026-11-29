using System.Collections.Concurrent;
using Pharma.Application.Securite;

namespace Pharma.Api.Securite;

/// <summary>
/// Jetons révoqués par la déconnexion (POST /api/auth/deconnexion) : un jeton volé après une déconnexion ne sert plus. Décision du titulaire
/// du 2026-11-29 : la révocation est DURABLE, gardée en base locale (<see cref="IJetonsRevoques"/>, script local 186) ; elle survit au
/// redémarrage de l'API et est partagée avec le 2e serveur (réplication de toute la base). Un cache mémoire COURT évite une lecture de la
/// base à chaque appel : un jeton révoqué le reste en mémoire jusqu'à son expiration (il ne redevient jamais valable) ; un jeton non
/// révoqué n'est relu qu'après <see cref="DureeCacheNegatif"/> (une révocation faite sur l'autre serveur est donc vue en 5 secondes au plus).
/// Base illisible (script 186 pas encore passé, base en lecture seule) : l'erreur est notée au journal (sans identifiant de jeton) et la
/// mémoire de ce serveur reste la seule protection ; le contrôle de l'état du compte (base) échoue de toute façon dans les mêmes cas.
/// </summary>
public sealed class RevocationJetons(IJetonsRevoques? magasin = null, TimeProvider? horloge = null, ILogger<RevocationJetons>? journal = null)
{
    /// <summary>Durée pendant laquelle « jeton non révoqué » est gardé en mémoire avant une nouvelle lecture de la base.</summary>
    public static readonly TimeSpan DureeCacheNegatif = TimeSpan.FromSeconds(5);

    private const int TailleMaxCacheNegatif = 10_000;
    private static readonly TimeSpan IntervalleJournalErreur = TimeSpan.FromMinutes(1);

    private readonly ConcurrentDictionary<string, DateTime> revoques = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, DateTime> nonRevoques = new(StringComparer.Ordinal);
    private readonly TimeProvider temps = horloge ?? TimeProvider.System;
    private long dernierJournalErreur;

    /// <summary>Nombre de jetons révoqués gardés en mémoire (tests).</summary>
    public int Nombre => revoques.Count;

    public async Task RevoquerAsync(string? identifiant, DateTime expireUtc, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(identifiant)) return;
        var maintenant = temps.GetUtcNow().UtcDateTime;
        foreach (var (cle, fin) in revoques)
            if (fin <= maintenant) revoques.TryRemove(cle, out _);
        if (expireUtc <= maintenant) return;
        revoques[identifiant] = expireUtc;
        nonRevoques.TryRemove(identifiant, out _);
        if (magasin is null) return;
        try { await magasin.RevoquerAsync(identifiant, expireUtc, ct); }
        catch (Exception e) when (e is not OperationCanceledException) { Signaler("écriture", e); }
    }

    public async Task<bool> EstRevoqueAsync(string? identifiant, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(identifiant)) return false;
        var maintenant = temps.GetUtcNow().UtcDateTime;
        if (revoques.TryGetValue(identifiant, out var fin)) return fin > maintenant;
        if (magasin is null) return false;
        if (nonRevoques.TryGetValue(identifiant, out var jusque) && jusque > maintenant) return false;
        try
        {
            if (await magasin.ExpirationRevoqueAsync(identifiant, ct) is { } expire && expire > maintenant)
            {
                revoques[identifiant] = expire;
                nonRevoques.TryRemove(identifiant, out _);
                return true;
            }
            if (nonRevoques.Count >= TailleMaxCacheNegatif) nonRevoques.Clear();
            nonRevoques[identifiant] = maintenant + DureeCacheNegatif;
            return false;
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            Signaler("lecture", e);
            return false;
        }
    }

    // Une ligne de journal par minute au plus : jamais un identifiant de jeton, seulement le type de l'erreur
    private void Signaler(string operation, Exception e)
    {
        var maintenant = temps.GetUtcNow().UtcTicks;
        var avant = Interlocked.Read(ref dernierJournalErreur);
        if (avant != 0 && maintenant - avant < IntervalleJournalErreur.Ticks) return;
        if (Interlocked.CompareExchange(ref dernierJournalErreur, maintenant, avant) != avant) return;
        journal?.LogWarning("Jetons révoqués : {Operation} de la base impossible ({Type}), seule la mémoire de ce serveur est utilisée", operation, e.GetType().Name);
    }
}
