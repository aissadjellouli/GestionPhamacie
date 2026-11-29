using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Securite;

namespace Pharma.Infrastructure.Securite;

/// <summary>Jetons révoqués à la déconnexion, en base locale (186_jetons_revoques.sql) ; table répliquée vers le 2e serveur avec toute la base.</summary>
public sealed class JetonsRevoquesSql(NpgsqlDataSource db) : IJetonsRevoques
{
    public async Task RevoquerAsync(string jti, DateTime expireUtc, CancellationToken ct = default)
    {
        // Purge des jetons expirés à chaque révocation (la table ne garde que des jetons encore valables)
        await using (var purge = db.CreateCommand("DELETE FROM jeton_revoque WHERE expire_le <= now()"))
            await purge.ExecuteNonQueryAsync(ct);
        await using var cmd = db.CreateCommand(
            "INSERT INTO jeton_revoque (jti, expire_le) VALUES ($1, $2) ON CONFLICT (jti) DO UPDATE SET expire_le = GREATEST(jeton_revoque.expire_le, EXCLUDED.expire_le)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = jti, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(expireUtc, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<DateTime?> ExpirationRevoqueAsync(string jti, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT expire_le FROM jeton_revoque WHERE jti = $1 AND expire_le > now()");
        cmd.Parameters.Add(new NpgsqlParameter { Value = jti, NpgsqlDbType = NpgsqlDbType.Text });
        return await cmd.ExecuteScalarAsync(ct) is DateTime fin ? fin.ToUniversalTime() : null;
    }
}
