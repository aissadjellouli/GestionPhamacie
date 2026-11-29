using Npgsql;
using Pharma.Application.Achats;

namespace Pharma.Infrastructure.Achats;

/// <summary>
/// Alertes de saison déjà faites : une ligne « saison_rappel » au journal des actions par saison et occurrence (clé = code et jour de début,
/// jamais un nom ni une adresse). Aucune table nouvelle : le journal des actions est libre sur l'action (même principe que le rappel de garde).
/// </summary>
public sealed class SaisonsRappelSql(NpgsqlDataSource db) : ISaisonsRappelDepot
{
    public async Task<bool> RappelFaitAsync(string cle, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT EXISTS (SELECT 1 FROM journal_audit WHERE action = 'saison_rappel' AND details ->> 'cle' = $1)");
        cmd.Parameters.AddWithValue(cle);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<bool> NoterRappelAsync(string cle, CancellationToken ct = default)
    {
        // Verrou de transaction : deux passages simultanés ne notent jamais deux fois la même saison
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await using (var verrou = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext('saison_rappel'))", cnx, tx))
            await verrou.ExecuteNonQueryAsync(ct);
        await using (var deja = new NpgsqlCommand("SELECT EXISTS (SELECT 1 FROM journal_audit WHERE action = 'saison_rappel' AND details ->> 'cle' = $1)", cnx, tx))
        {
            deja.Parameters.AddWithValue(cle);
            if (await deja.ExecuteScalarAsync(ct) is true) return false;
        }
        await using (var note = new NpgsqlCommand("""
            INSERT INTO journal_audit (utilisateur_id, action, table_cible, details)
            VALUES (NULL, 'saison_rappel', 'saison', jsonb_build_object('cle', $1::text))
            """, cnx, tx))
        {
            note.Parameters.AddWithValue(cle);
            await note.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return true;
    }
}
