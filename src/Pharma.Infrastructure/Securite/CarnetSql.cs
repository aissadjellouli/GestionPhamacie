using Npgsql;
using Pharma.Application.Commun;

namespace Pharma.Infrastructure.Securite;

/// <summary>Chaînage différé et vérification du journal des actions (fonctions journal_audit_chainer et journal_audit_verifier, script 252).</summary>
public sealed class CarnetSql(NpgsqlDataSource db) : ICarnetDepot
{
    public async Task<int> ChainerAsync(int max, bool complet, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT journal_audit_chainer($1, $2)");
        cmd.Parameters.AddWithValue(max);
        cmd.Parameters.AddWithValue(complet);
        cmd.CommandTimeout = 600;
        return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct));
    }

    public async Task<EtatChaineCarnet> VerifierAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT lignes, dernier_rang, rang_rupture, id_rupture, motif, non_chainees FROM journal_audit_verifier()");
        cmd.CommandTimeout = 600;
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new EtatChaineCarnet(r.GetInt64(0), r.GetInt64(1), r.IsDBNull(2) ? null : r.GetInt64(2), r.IsDBNull(3) ? null : r.GetInt64(3),
            r.IsDBNull(4) ? null : r.GetString(4), r.GetInt64(5));
    }
}
