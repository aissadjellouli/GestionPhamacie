using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Vitrine;

namespace Pharma.Infrastructure.Vitrine;

/// <summary>
/// Dernière diffusion de Tracodex Qarib reçue du serveur central (script 209, table vitrine_diffusion_locale, une ligne, jamais synchronisée) :
/// adresse officielle, option « QR sur les tickets », textes, interrupteur, officine publiée, identifiant public. Gardée pour imprimer le ticket
/// et l'affiche même si le central est injoignable.
/// </summary>
public sealed class DiffusionVitrineSql(NpgsqlDataSource db) : IDiffusionVitrineDepot
{
    public async Task<DiffusionVitrine?> LireAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT adresse_officielle, qr_ticket, texte_fr, texte_ar, service_ouvert, publiee, id_public, recu_le
            FROM vitrine_diffusion_locale WHERE id = 1
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) return null;
        return new DiffusionVitrine(r.IsDBNull(0) ? null : r.GetString(0), r.GetBoolean(1), r.GetString(2), r.GetString(3), r.GetBoolean(4), r.GetBoolean(5),
            r.IsDBNull(6) ? null : r.GetString(6), DateTime.SpecifyKind(r.GetDateTime(7), DateTimeKind.Utc));
    }

    public async Task EnregistrerAsync(DiffusionVitrine d, DateTime recuLeUtc, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO vitrine_diffusion_locale (id, adresse_officielle, qr_ticket, texte_fr, texte_ar, service_ouvert, publiee, id_public, recu_le)
            VALUES (1, $1, $2, $3, $4, $5, $6, $7, $8)
            ON CONFLICT (id) DO UPDATE SET adresse_officielle = EXCLUDED.adresse_officielle, qr_ticket = EXCLUDED.qr_ticket, texte_fr = EXCLUDED.texte_fr,
                texte_ar = EXCLUDED.texte_ar, service_ouvert = EXCLUDED.service_ouvert, publiee = EXCLUDED.publiee, id_public = EXCLUDED.id_public,
                recu_le = EXCLUDED.recu_le
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)d.AdresseOfficielle ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = d.QrTicket, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(new NpgsqlParameter { Value = d.TexteFr, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = d.TexteAr, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = d.ServiceOuvert, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(new NpgsqlParameter { Value = d.Publiee, NpgsqlDbType = NpgsqlDbType.Boolean });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)d.IdPublic ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = DateTime.SpecifyKind(recuLeUtc, DateTimeKind.Utc), NpgsqlDbType = NpgsqlDbType.TimestampTz });
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
