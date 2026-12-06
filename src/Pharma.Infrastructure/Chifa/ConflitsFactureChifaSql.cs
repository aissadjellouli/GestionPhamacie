using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Chifa;
using Pharma.Application.Commun;
using Pharma.Infrastructure.Lecture;

namespace Pharma.Infrastructure.Chifa;

/// <summary>Conflits de n° de facture Chifa (table vente_chifa_facture_conflit, script 101) ; seule chifa_facture est écrite.</summary>
public sealed class ConflitsFactureChifaSql(NpgsqlDataSource db) : IConflitsFactureChifa
{
    private const string Colonnes = "c.vente_id, v.numero, v.date_vente, c.num_facture_chifa, c.chifa_facture, c.valeur_retenue, c.tranche_le, u.nom_complet";
    private const string Depuis = """
        FROM vente_chifa_facture_conflit c
        JOIN vente v ON v.id = c.vente_id
        LEFT JOIN utilisateur u ON u.id = c.tranche_par
        """;
    private const string Requete = "SELECT " + Colonnes + "\n" + Depuis;

    /// <summary>Filtres appliqués par la base ($1 état, $2 et $3 période sur la date de vente, $4 texte) ; total sur la même requête.</summary>
    public async Task<Page<ConflitFactureChifa>> ListerAsync(FiltreConflitsFacture filtre, DemandePage page, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT {Colonnes}, {PaginationSql.Total}
            {Depuis}
            WHERE ($1 = 'tous' OR ($1 = 'a_trancher' AND c.tranche_le IS NULL) OR ($1 = 'tranches' AND c.tranche_le IS NOT NULL))
              AND ($2::date IS NULL OR v.date_vente >= $2::date)
              AND ($3::date IS NULL OR v.date_vente < $3::date + 1)
              AND ($4::text IS NULL OR v.numero ILIKE '%' || $4 || '%' OR c.num_facture_chifa ILIKE '%' || $4 || '%'
                   OR c.chifa_facture ILIKE '%' || $4 || '%')
            ORDER BY c.constate_le, c.vente_id
            {PaginationSql.Limite(5)}
            """);
        cmd.Parameters.AddWithValue(filtre.EtatNormalise);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Du ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Au ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)EchapperLike(filtre.RechercheNormalisee) ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        PaginationSql.Parametres(cmd, page);
        return await PaginationSql.LireAsync(cmd, page, 8, Lire, ct);
    }

    /// <summary>Le texte cherché est littéral : % et _ ne jouent pas le rôle de jokers.</summary>
    private static string? EchapperLike(string? texte) => texte?.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");

    public async Task<ConflitFactureChifa?> LireAsync(long venteId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(Requete + " WHERE c.vente_id = $1");
        cmd.Parameters.AddWithValue(venteId);
        return (await LireAsync(cmd, ct)).FirstOrDefault();
    }

    public async Task<IssueTrancheFacture> TrancherAsync(long venteId, string valeurRetenue, long utilisateurId, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var verrou = new NpgsqlCommand("SELECT tranche_le IS NOT NULL FROM vente_chifa_facture_conflit WHERE vente_id = $1 FOR UPDATE", cx, tx))
        {
            verrou.Parameters.AddWithValue(venteId);
            var tranche = await verrou.ExecuteScalarAsync(ct);
            if (tranche is null) return IssueTrancheFacture.Introuvable;
            if ((bool)tranche) return IssueTrancheFacture.DejaTranche;
        }
        await using (var pris = new NpgsqlCommand("SELECT 1 FROM vente WHERE chifa_facture = $1 AND id <> $2 AND statut <> 'annulee' LIMIT 1", cx, tx))
        {
            pris.Parameters.AddWithValue(valeurRetenue);
            pris.Parameters.AddWithValue(venteId);
            if (await pris.ExecuteScalarAsync(ct) is not null) return IssueTrancheFacture.NumeroDejaPris;
        }
        await using (var maj = new NpgsqlCommand("UPDATE vente SET chifa_facture = $2 WHERE id = $1", cx, tx))
        {
            maj.Parameters.AddWithValue(venteId);
            maj.Parameters.AddWithValue(valeurRetenue);
            try { await maj.ExecuteNonQueryAsync(ct); }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation) { return IssueTrancheFacture.NumeroDejaPris; }
        }
        await using (var marque = new NpgsqlCommand(
            "UPDATE vente_chifa_facture_conflit SET tranche_le = now(), tranche_par = $2, valeur_retenue = $3 WHERE vente_id = $1", cx, tx))
        {
            marque.Parameters.AddWithValue(venteId);
            marque.Parameters.AddWithValue(utilisateurId);
            marque.Parameters.AddWithValue(valeurRetenue);
            await marque.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return IssueTrancheFacture.Ecrit;
    }

    private static async Task<IReadOnlyList<ConflitFactureChifa>> LireAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var liste = new List<ConflitFactureChifa>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(Lire(r));
        return liste;
    }

    private static ConflitFactureChifa Lire(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetString(1), r.GetDateTime(2), r.GetString(3),
        r.IsDBNull(4) ? null : r.GetString(4), r.IsDBNull(5) ? null : r.GetString(5),
        r.IsDBNull(6) ? null : r.GetDateTime(6), r.IsDBNull(7) ? null : r.GetString(7));
}
