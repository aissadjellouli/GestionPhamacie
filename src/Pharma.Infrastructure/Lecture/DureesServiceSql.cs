using Npgsql;
using Pharma.Application.Rapports;

namespace Pharma.Infrastructure.Lecture;

/// <summary>
/// Durées de service (script 220) : ventes validées de la période qui ont une ligne dans vente_duree. Durée totale : de vente_duree.debut_le
/// à vente.date_vente (jamais négative) ; l'attente d'une vente est plafonnée à sa durée totale quand le début est connu.
/// </summary>
public sealed class DureesServiceSql(NpgsqlDataSource db) : IDureesService
{
    private const string Periode = RapportsSql.Periode;

    public async Task<IReadOnlyList<DureesCaissierPoste>> ParCaissierEtPosteAsync(DateOnly du, DateOnly au, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            WITH x AS (
                SELECT v.utilisateur_id, COALESCE(s.poste, '') AS poste, d.mises_en_attente, d.attente_secondes,
                       CASE WHEN d.debut_le IS NOT NULL THEN GREATEST(0, EXTRACT(EPOCH FROM v.date_vente - d.debut_le))::bigint END AS total
                FROM vente_duree d
                JOIN vente v ON v.id = d.vente_id
                LEFT JOIN session_caisse s ON s.id = v.session_caisse_id
                WHERE v.statut = 'validee' AND {Periode}
            )
            SELECT u.id, u.nom_complet, x.poste,
                   (count(*) FILTER (WHERE x.total IS NOT NULL))::int,
                   COALESCE(SUM(x.total), 0)::bigint,
                   COALESCE(SUM(LEAST(x.attente_secondes, x.total)) FILTER (WHERE x.total IS NOT NULL), 0)::bigint,
                   (count(*) FILTER (WHERE x.mises_en_attente > 0))::int,
                   COALESCE(SUM(x.attente_secondes) FILTER (WHERE x.mises_en_attente > 0), 0)::bigint
            FROM x JOIN utilisateur u ON u.id = x.utilisateur_id
            GROUP BY u.id, u.nom_complet, x.poste
            ORDER BY u.nom_complet, x.poste
            """);
        cmd.Parameters.AddWithValue(du);
        cmd.Parameters.AddWithValue(au);
        var liste = new List<DureesCaissierPoste>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new DureesCaissierPoste(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt64(4), r.GetInt64(5),
                r.GetInt32(6), r.GetInt64(7)));
        return liste;
    }

    public async Task<IReadOnlyList<DureesMotif>> ParMotifAsync(DateOnly du, DateOnly au, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT COALESCE(m.libelle, d.attente_motif_code, 'Motif non renseigné'), count(*)::int, COALESCE(SUM(d.attente_secondes), 0)::bigint
            FROM vente_duree d
            JOIN vente v ON v.id = d.vente_id
            LEFT JOIN motif_reglable m ON m.liste = 'attente' AND m.code = d.attente_motif_code
            WHERE v.statut = 'validee' AND {Periode} AND d.mises_en_attente > 0
            GROUP BY 1 ORDER BY 2 DESC, 1
            """);
        cmd.Parameters.AddWithValue(du);
        cmd.Parameters.AddWithValue(au);
        var liste = new List<DureesMotif>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(new DureesMotif(r.GetString(0), r.GetInt32(1), r.GetInt64(2)));
        return liste;
    }
}
