using Npgsql;
using Pharma.Application.SecuriteBase;

namespace Pharma.Infrastructure.SecuriteBase;

/// <summary>
/// Lecture tolérante, au démarrage de l'API, de l'exposition de la base : listen_addresses et règles de pg_hba.conf.
/// Base injoignable : tout est inconnu (null). Règles illisibles (pg_hba_file_rules réservée au superutilisateur) : Regles = null.
/// </summary>
public static class ExpositionBaseSql
{
    /// <summary>Action du journal qui note l'envoi de l'alerte « base ouverte au réseau » au titulaire.</summary>
    public const string ActionSignalee = "base_ouverte_signalee";

    /// <summary>
    /// Alerte « base ouverte au réseau » envoyée au plus une fois par jour pour un même avertissement (relecture du 2026-12-16 : chaque
    /// redémarrage de l'API renvoyait l'e-mail ou le SMS) : vrai la première fois du jour, et l'envoi est noté au journal dans la même
    /// transaction (verrou consultatif : deux API qui démarrent ensemble n'envoient qu'une alerte). Journal illisible : vrai (mieux vaut
    /// une alerte en double qu'une base ouverte passée sous silence).
    /// </summary>
    public static async Task<bool> PremiereFoisAujourdhuiAsync(string chaineConnexion, string avertissement, CancellationToken ct = default)
    {
        try
        {
            var b = new NpgsqlConnectionStringBuilder(chaineConnexion) { Timeout = 5, Pooling = false, ApplicationName = JetonsConnexion.Commun.Nom(NomsApplicationBase.ApiPonctuelle) };
            await using var c = new NpgsqlConnection(b.ConnectionString);
            await c.OpenAsync(ct);
            await using var tx = await c.BeginTransactionAsync(ct);
            await using (var verrou = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext($1))", c, tx))
            {
                verrou.Parameters.AddWithValue(ActionSignalee);
                await verrou.ExecuteNonQueryAsync(ct);
            }
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO journal_audit (action, details)
                SELECT $1, jsonb_build_object('avertissement', $2::text)
                WHERE NOT EXISTS (SELECT 1 FROM journal_audit WHERE action = $1 AND cree_le >= current_date AND details->>'avertissement' = $2::text)
                RETURNING id
                """, c, tx);
            cmd.Parameters.AddWithValue(ActionSignalee);
            cmd.Parameters.AddWithValue(avertissement);
            var premiere = await cmd.ExecuteScalarAsync(ct) is not null;
            await tx.CommitAsync(ct);
            return premiere;
        }
        catch (Exception e) when (e is NpgsqlException or InvalidOperationException or ArgumentException or TimeoutException)
        {
            return true;
        }
    }

    public static async Task<LectureExpositionBase> LireAsync(string chaineConnexion, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(chaineConnexion)) return new LectureExpositionBase(null, null);
        try
        {
            var b = new NpgsqlConnectionStringBuilder(chaineConnexion) { Timeout = 5, Pooling = false, ApplicationName = JetonsConnexion.Commun.Nom(NomsApplicationBase.ApiPonctuelle) };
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
