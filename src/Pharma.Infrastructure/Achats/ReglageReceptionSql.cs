using Npgsql;
using Pharma.Application.Achats;
using Pharma.Application.Commun;

namespace Pharma.Infrastructure.Achats;

/// <summary>Table parametre_reception (database/migration/officine/255_peremption_minimale_reception.sql).</summary>
public sealed class ReglageReceptionSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null) : IReglageReception
{
    /// <summary>Valeur par défaut du script 255, si la ligne manque.</summary>
    public const int ParDefaut = 6;

    public async Task<int> PeremptionMinMoisAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT peremption_min_mois FROM parametre_reception WHERE id = 1");
        return await cmd.ExecuteScalarAsync(ct) is int mois ? mois : ParDefaut;
    }

    public async Task EnregistrerPeremptionMinMoisAsync(int mois, long utilisateurId, JournalDansTransaction journal, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO parametre_reception (id, peremption_min_mois, modifie_le, modifie_par) VALUES (1, $1, now(), $2)
            ON CONFLICT (id) DO UPDATE SET peremption_min_mois = $1, modifie_le = now(), modifie_par = $2
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(mois);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireAsync(cx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
            journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }
}
