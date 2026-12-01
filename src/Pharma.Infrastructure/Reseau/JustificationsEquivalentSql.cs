using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Reseau;

namespace Pharma.Infrastructure.Reseau;

/// <summary>
/// Raisons de chercher ailleurs malgré un équivalent en stock (script 202) : lues dans journal_audit (action « reseau_malgre_equivalent »,
/// index idx_audit_cible sur le produit, idx_audit_date pour la journée), anomalies du contrôle interne dans alerte_surveillance (type
/// « ailleurs_malgre_equivalent », clé unique ux_alerte_surveillance). Journée : celle du serveur PostgreSQL, comme le contrôle interne.
/// </summary>
public sealed class JustificationsEquivalentSql(NpgsqlDataSource db) : IJustificationsEquivalent
{
    public async Task<bool> RecenteAsync(long utilisateurId, long produitId, TimeSpan validite, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT EXISTS (SELECT 1 FROM journal_audit
                           WHERE table_cible = 'produit' AND enregistrement_id = $1 AND action = $2 AND utilisateur_id = $3
                             AND cree_le > now() - make_interval(secs => $4))
            """);
        cmd.Parameters.AddWithValue(produitId);
        cmd.Parameters.AddWithValue(RegleEquivalentAilleurs.ActionJournal);
        cmd.Parameters.AddWithValue(utilisateurId);
        cmd.Parameters.Add(new NpgsqlParameter { Value = validite.TotalSeconds, NpgsqlDbType = NpgsqlDbType.Double });
        return (bool)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<(int Rang, string Employe)> DuJourAsync(long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT (SELECT count(*) FROM journal_audit
                    WHERE cree_le >= current_date::timestamptz AND action = $1 AND utilisateur_id = $2)::int,
                   COALESCE((SELECT nom_complet FROM utilisateur WHERE id = $2), 'Employé n° ' || $2::text)
            """);
        cmd.Parameters.AddWithValue(RegleEquivalentAilleurs.ActionJournal);
        cmd.Parameters.AddWithValue(utilisateurId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return (r.GetInt32(0), r.GetString(1));
    }

    public async Task EnregistrerAnomalieAsync(long utilisateurId, string cle, string niveau, string message, int nombre, CancellationToken ct = default)
    {
        // Même clé (regroupement au-delà de 5) : message et nombre suivent la journée ; une anomalie traitée reste traitée (règle du contrôle interne)
        await using var cmd = db.CreateCommand("""
            INSERT INTO alerte_surveillance (type, niveau, utilisateur_id, jour, cle, message, valeur)
            VALUES ($1, $2, $3, current_date, $4, $5, $6)
            ON CONFLICT (type, (COALESCE(utilisateur_id, (0)::bigint)), jour, cle)
            DO UPDATE SET message = EXCLUDED.message, valeur = EXCLUDED.valeur, niveau = EXCLUDED.niveau, mise_a_jour_le = now()
            """);
        cmd.Parameters.AddWithValue(RegleEquivalentAilleurs.TypeAnomalie);
        cmd.Parameters.AddWithValue(niveau);
        cmd.Parameters.AddWithValue(utilisateurId);
        cmd.Parameters.AddWithValue(cle);
        cmd.Parameters.AddWithValue(message);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (decimal)nombre, NpgsqlDbType = NpgsqlDbType.Numeric });
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
