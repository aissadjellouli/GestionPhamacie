namespace Pharma.Application.Securite;

/// <summary>
/// Jetons de connexion révoqués par la déconnexion, gardés en base locale (table jeton_revoque, script local 186) : durables au
/// redémarrage de l'API et partagés avec le 2e serveur (réplication de toute la base). Jamais le jeton lui-même : seulement son
/// identifiant aléatoire (« jti ») et sa fin de validité.
/// </summary>
public interface IJetonsRevoques
{
    /// <summary>Note le jeton comme révoqué jusqu'à <paramref name="expireUtc"/> et purge les jetons déjà expirés.</summary>
    Task RevoquerAsync(string jti, DateTime expireUtc, CancellationToken ct = default);

    /// <summary>Fin de validité du jeton s'il est révoqué et encore valable ; null sinon (jamais révoqué, ou expiré).</summary>
    Task<DateTime?> ExpirationRevoqueAsync(string jti, CancellationToken ct = default);
}
