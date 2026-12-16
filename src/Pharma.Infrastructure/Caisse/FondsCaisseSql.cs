using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Caisse;
using Pharma.Application.Commun;
using Pharma.Domain.Caisse;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Caisse;

/// <summary>Fonds de caisse par poste et comptage du fond à l'ouverture (script 260).</summary>
public sealed class FondsCaisseSql(NpgsqlDataSource db) : IFondsCaisse
{
    public async Task<decimal?> FondPosteAsync(string poste, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT fond FROM fond_caisse_poste WHERE poste = $1");
        cmd.Parameters.AddWithValue(poste);
        return await cmd.ExecuteScalarAsync(ct) as decimal?;
    }

    public async Task<IReadOnlyList<FondPoste>> ListerAsync(CancellationToken ct = default)
    {
        // Postes connus : autorisés et actifs, ayant déjà ouvert une caisse, ou déjà réglés
        await using var cmd = db.CreateCommand("""
            SELECT p.poste, f.fond, f.modifie_le
            FROM (SELECT nom::text AS poste FROM poste_autorise WHERE statut = 'actif'
                  UNION SELECT poste FROM session_caisse
                  UNION SELECT poste FROM fond_caisse_poste) p
            LEFT JOIN fond_caisse_poste f ON f.poste = p.poste
            ORDER BY p.poste
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<FondPoste>();
        while (await r.ReadAsync(ct))
            liste.Add(new FondPoste(r.GetString(0), r.IsDBNull(1) ? null : r.GetDecimal(1), r.IsDBNull(2) ? null : r.GetDateTime(2)));
        return liste;
    }

    public async Task ReglerAsync(string poste, decimal? fond, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(fond is null
            ? "DELETE FROM fond_caisse_poste WHERE poste = $1"
            : """
              INSERT INTO fond_caisse_poste (poste, fond, modifie_par) VALUES ($1, $2, $3)
              ON CONFLICT (poste) DO UPDATE SET fond = EXCLUDED.fond, modifie_le = now(), modifie_par = EXCLUDED.modifie_par
              """);
        cmd.Parameters.AddWithValue(poste);
        if (fond is { } f)
        {
            cmd.Parameters.AddWithValue(f);
            cmd.Parameters.AddWithValue(utilisateurId);
        }
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<long> OuvrirAsync(long utilisateurId, string poste, decimal fond, Comptage? comptage, Func<long, JournalDansTransaction> journal,
        CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        long id;
        await using (var cmd = new NpgsqlCommand("INSERT INTO session_caisse (utilisateur_id, poste, fond_caisse) VALUES ($1, $2, $3) RETURNING id", cx, tx))
        {
            cmd.Parameters.AddWithValue(utilisateurId);
            cmd.Parameters.AddWithValue(poste);
            cmd.Parameters.AddWithValue(fond);
            try { id = (long)(await cmd.ExecuteScalarAsync(ct))!; }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                throw new RegleMetierException("La caisse de ce poste est déjà ouverte : vendez dessus, ou faites une relève.");
            }
        }
        var lignes = comptage?.Lignes.Where(l => l.Nombre > 0 || l.Montant > 0).ToList() ?? [];
        if (lignes.Count > 0)
        {
            await using var ins = new NpgsqlCommand("""
                INSERT INTO comptage_ouverture_caisse (session_id, coupure, nombre, montant)
                SELECT $1, c, n, m FROM unnest($2::text[], $3::int[], $4::numeric[]) AS t(c, n, m)
                """, cx, tx);
            ins.Parameters.AddWithValue(id);
            ins.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.Coupure).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Text });
            ins.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.Nombre).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Integer });
            ins.Parameters.Add(new NpgsqlParameter { Value = lignes.Select(l => l.Montant).ToArray(), NpgsqlDbType = NpgsqlDbType.Array | NpgsqlDbType.Numeric });
            await ins.ExecuteNonQueryAsync(ct);
        }
        var j = journal(id);
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, j.Action, j.TableCible, j.EnregistrementId, j.Details, j.PermissionCode, ct);
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task<IReadOnlyList<LigneComptage>> ComptageOuvertureAsync(long sessionId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT coupure, nombre, montant FROM comptage_ouverture_caisse WHERE session_id = $1");
        cmd.Parameters.AddWithValue(sessionId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var lus = new Dictionary<string, LigneComptage>();
        while (await r.ReadAsync(ct)) lus[r.GetString(0)] = new LigneComptage(r.GetString(0), r.GetInt32(1), r.GetDecimal(2));
        return Coupures.Toutes.Where(c => lus.ContainsKey(c.Code)).Select(c => lus[c.Code]).ToList();
    }
}
