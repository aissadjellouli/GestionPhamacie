using Npgsql;
using Pharma.Application.Patients.Qarib;

namespace Pharma.Infrastructure.Patients.Qarib;

/// <summary>
/// File de rattrapage de l'encaissement d'un retrait Tracodex Qarib (table patient_retrait_local, script 212 ; jamais synchronisée). Les lignes sont écrites avec
/// la vente (VentesEcritureSql) ; ici, lecture de ce qui reste à envoyer au central et suivi des tentatives. La référence envoyée est le numéro du ticket.
/// </summary>
public sealed class RetraitsQaribSql(NpgsqlDataSource db) : IRetraitsQaribDepot
{
    public async Task<IReadOnlyList<RetraitAEnvoyer>> ListerAEnvoyerAsync(int max, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT r.id, r.reservation_id, v.numero, r.utilisateur_id, r.tentatives
            FROM patient_retrait_local r JOIN vente v ON v.id = r.vente_id
            WHERE r.envoye_le IS NULL ORDER BY r.encaisse_le, r.id LIMIT $1
            """);
        cmd.Parameters.AddWithValue(Math.Clamp(max, 1, 500));
        var liste = new List<RetraitAEnvoyer>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(new RetraitAEnvoyer(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt64(3), r.GetInt32(4)));
        return liste;
    }

    public async Task MarquerEnvoyeAsync(long id, string resultat, CancellationToken ct = default)
    {
        // « ok » et « deja » : central prévenu, rien à garder ; un autre statut final (expirée entre-temps…) reste lisible dans la dernière erreur
        await using var cmd = db.CreateCommand("""
            UPDATE patient_retrait_local SET envoye_le = now(), tentatives = tentatives + 1,
                   derniere_erreur = CASE WHEN $2::text IN ('ok', 'deja') THEN NULL ELSE left('central : ' || $2::text, 200) END
            WHERE id = $1 AND envoye_le IS NULL
            """);
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(resultat);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task NoterEchecAsync(long id, string motif, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("UPDATE patient_retrait_local SET tentatives = tentatives + 1, derniere_erreur = left($2, 200) WHERE id = $1 AND envoye_le IS NULL");
        cmd.Parameters.AddWithValue(id);
        cmd.Parameters.AddWithValue(motif);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<int> CompterAEnvoyerAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT count(*)::int FROM patient_retrait_local WHERE envoye_le IS NULL");
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }
}
