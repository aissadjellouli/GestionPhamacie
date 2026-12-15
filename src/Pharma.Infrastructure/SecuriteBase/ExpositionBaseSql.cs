using Npgsql;
using Pharma.Application.SecuriteBase;

namespace Pharma.Infrastructure.SecuriteBase;

/// <summary>
/// Lecture tolérante, au démarrage de l'API, de l'exposition de la base : listen_addresses et règles de pg_hba.conf.
/// Base injoignable : tout est inconnu (null). Règles illisibles (pg_hba_file_rules réservée au superutilisateur) : Regles = null.
/// </summary>
public static class ExpositionBaseSql
{
    public static async Task<LectureExpositionBase> LireAsync(string chaineConnexion, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(chaineConnexion)) return new LectureExpositionBase(null, null);
        try
        {
            var b = new NpgsqlConnectionStringBuilder(chaineConnexion) { Timeout = 5, Pooling = false, ApplicationName = NomsApplicationBase.ApiPonctuelle };
            await using var c = new NpgsqlConnection(b.ConnectionString);
            await c.OpenAsync(ct);
            string? ecoute;
            await using (var cmd = new NpgsqlCommand("SELECT current_setting('listen_addresses')", c))
                ecoute = await cmd.ExecuteScalarAsync(ct) as string;
            List<RegleAccesBase>? regles = [];
            try
            {
                await using var cmd = new NpgsqlCommand(
                    "SELECT type, address, netmask, auth_method FROM pg_hba_file_rules WHERE error IS NULL ORDER BY line_number", c);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct))
                    regles.Add(new RegleAccesBase(r.GetString(0), r.IsDBNull(1) ? null : r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                        r.IsDBNull(3) ? null : r.GetString(3)));
            }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.InsufficientPrivilege)
            {
                regles = null;
            }
            return new LectureExpositionBase(ecoute, regles);
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or ArgumentException or TimeoutException)
        {
            return new LectureExpositionBase(null, null);
        }
    }
}
