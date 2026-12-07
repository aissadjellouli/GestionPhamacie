using Npgsql;
using Pharma.Application.Rapports;

namespace Pharma.Infrastructure.Lecture;

/// <summary>
/// Activité par vendeur (2026-12-07). Vendeur : vente.utilisateur_id. Auteur d'une annulation : employé de la ligne « vente_annulee » du
/// journal des actions (la vente ne garde pas l'auteur de son annulation) ; l'annulation est comptée à sa date, la vente annulée à la sienne.
/// </summary>
public sealed class VentesParVendeurSql(NpgsqlDataSource db) : IVentesParVendeur
{
    public async Task<IReadOnlyList<ActiviteVendeur>> ParVendeurAsync(DateOnly du, DateOnly au, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            WITH s AS (
                SELECT v.utilisateur_id AS uid,
                       (count(*) FILTER (WHERE v.statut = 'validee'))::int AS ventes,
                       COALESCE(SUM(v.montant_total) FILTER (WHERE v.statut = 'validee'), 0) AS ca,
                       (count(*) FILTER (WHERE v.statut = 'validee' AND v.montant_remise > 0))::int AS ventes_remise,
                       COALESCE(SUM(v.montant_remise) FILTER (WHERE v.statut = 'validee'), 0) AS remises,
                       (count(*) FILTER (WHERE v.statut = 'validee' AND v.montant_don > 0))::int AS ventes_don,
                       COALESCE(SUM(v.montant_don) FILTER (WHERE v.statut = 'validee'), 0) AS dons,
                       (count(DISTINCT COALESCE(v.pour_patient_id, v.patient_id))
                            FILTER (WHERE v.statut = 'validee' AND (v.montant_remise > 0 OR v.montant_don > 0)))::int AS beneficiaires,
                       (count(*) FILTER (WHERE v.statut = 'annulee'))::int AS annulees,
                       COALESCE(SUM(v.montant_total) FILTER (WHERE v.statut = 'annulee'), 0) AS montant_annulees
                FROM vente v
                WHERE v.statut IN ('validee', 'annulee') AND {RapportsSql.Periode}
                GROUP BY v.utilisateur_id
            ), a AS (
                SELECT j.utilisateur_id AS uid, count(*)::int AS n, COALESCE(SUM(v.montant_total), 0) AS montant
                FROM journal_audit j
                JOIN vente v ON v.id = j.enregistrement_id
                WHERE j.action = 'vente_annulee' AND j.table_cible = 'vente' AND j.utilisateur_id IS NOT NULL
                  AND j.cree_le >= $1::date AND j.cree_le < ($2::date + 1)
                GROUP BY j.utilisateur_id
            )
            SELECT u.id, u.nom_complet, COALESCE(s.ventes, 0), COALESCE(s.ca, 0), COALESCE(s.ventes_remise, 0), COALESCE(s.remises, 0),
                   COALESCE(s.ventes_don, 0), COALESCE(s.dons, 0), COALESCE(s.beneficiaires, 0), COALESCE(s.annulees, 0),
                   COALESCE(s.montant_annulees, 0), COALESCE(a.n, 0), COALESCE(a.montant, 0)
            FROM utilisateur u
            LEFT JOIN s ON s.uid = u.id
            LEFT JOIN a ON a.uid = u.id
            WHERE s.uid IS NOT NULL OR a.uid IS NOT NULL
            ORDER BY u.nom_complet
            """);
        cmd.Parameters.AddWithValue(du);
        cmd.Parameters.AddWithValue(au);
        var liste = new List<ActiviteVendeur>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new ActiviteVendeur(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetDecimal(3), r.GetInt32(4), r.GetDecimal(5), r.GetInt32(6),
                r.GetDecimal(7), r.GetInt32(8), r.GetInt32(9), r.GetDecimal(10), r.GetInt32(11), r.GetDecimal(12)));
        return liste;
    }
}
