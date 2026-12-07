using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Rapports;

namespace Pharma.Infrastructure.Lecture;

/// <summary>
/// Remises et dons de la période (2026-12-07). Ventes validées seulement, jours du fuseau de la base comme les autres rapports.
/// Remise : vente.montant_remise (réductions hors médicaments) ; don : vente.montant_don (don partiel du reste à charge sur des médicaments).
/// Bénéficiaire d'une vente : la personne « Pour » quand elle a une fiche, sinon le patient de la vente (même règle que l'historique).
/// </summary>
public sealed class RemisesDonsSql(NpgsqlDataSource db) : IRemisesDons
{
    private const string Periode = RapportsSql.Periode;

    public async Task<IReadOnlyList<ActiviteCaissierPoste>> ParCaissierEtPosteAsync(DateOnly du, DateOnly au, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT u.id, u.nom_complet, COALESCE(s.poste, ''), count(*)::int,
                   (count(*) FILTER (WHERE v.montant_remise > 0))::int, COALESCE(SUM(v.montant_remise), 0),
                   (count(*) FILTER (WHERE v.montant_don > 0))::int, COALESCE(SUM(v.montant_don), 0)
            FROM vente v
            JOIN utilisateur u ON u.id = v.utilisateur_id
            LEFT JOIN session_caisse s ON s.id = v.session_caisse_id
            WHERE v.statut = 'validee' AND {Periode}
            GROUP BY u.id, u.nom_complet, COALESCE(s.poste, '')
            ORDER BY u.nom_complet, 3
            """);
        cmd.Parameters.AddWithValue(du);
        cmd.Parameters.AddWithValue(au);
        var liste = new List<ActiviteCaissierPoste>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new ActiviteCaissierPoste(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetInt32(3), r.GetInt32(4), r.GetDecimal(5),
                r.GetInt32(6), r.GetDecimal(7)));
        return liste;
    }

    public async Task<int> VentesReduitesSansPatientAsync(DateOnly du, DateOnly au, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT count(*)::int FROM vente v
            WHERE v.statut = 'validee' AND {Periode} AND v.patient_id IS NULL AND v.pour_patient_id IS NULL
              AND (v.montant_remise > 0 OR v.montant_don > 0)
            """);
        cmd.Parameters.AddWithValue(du);
        cmd.Parameters.AddWithValue(au);
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    // $1, $2 : période ; $3 : type (null, 'remise', 'don') ; $4 : caissier (null : tous).
    // Caissier choisi : seules SES ventes sont lues. Le type demandé, les montants, les achats, la date et les catégories affichés sont donc
    // ceux de ce caissier : jamais une remise ou un don accordé par un collègue ne lui est attribué.
    private const string Beneficiaires = $"""
        WITH b AS (
            SELECT COALESCE(v.pour_patient_id, v.patient_id) AS pid, v.id, v.utilisateur_id, v.date_vente, v.montant_total, v.montant_remise, v.montant_don
            FROM vente v
            WHERE v.statut = 'validee' AND {Periode} AND COALESCE(v.pour_patient_id, v.patient_id) IS NOT NULL
              AND ($4::bigint IS NULL OR v.utilisateur_id = $4)
        ), g AS (
            SELECT b.pid, count(*)::int AS ventes, COALESCE(SUM(b.montant_total), 0) AS achats,
                   (count(*) FILTER (WHERE b.montant_remise > 0))::int AS ventes_remise, COALESCE(SUM(b.montant_remise), 0) AS remises,
                   (count(*) FILTER (WHERE b.montant_don > 0))::int AS ventes_don, COALESCE(SUM(b.montant_don), 0) AS dons,
                   MAX(b.date_vente) FILTER (WHERE b.montant_remise > 0 OR b.montant_don > 0) AS derniere
            FROM b
            GROUP BY b.pid
            HAVING (CASE $3::text WHEN 'remise' THEN SUM(b.montant_remise) > 0 WHEN 'don' THEN SUM(b.montant_don) > 0
                                  ELSE SUM(b.montant_remise) > 0 OR SUM(b.montant_don) > 0 END)
        )
        """;

    private const string TypesProduits = """
        (SELECT string_agg(DISTINCT x.libelle, ', ' ORDER BY x.libelle)
         FROM (SELECT CASE WHEN l.produit_id IS NULL THEN 'Prestation' ELSE COALESCE(cat.libelle, pr.categorie) END AS libelle, l.don_partiel
               FROM b JOIN ligne_vente l ON l.vente_id = b.id
               LEFT JOIN produit pr ON pr.id = l.produit_id
               LEFT JOIN categorie_produit cat ON cat.code = pr.categorie
               WHERE b.pid = g.pid AND l.reduction_auto + l.reduction_manuelle > 0) x
         WHERE x.don_partiel = 
        """;

    public async Task<Page<PatientBeneficiaire>> BeneficiairesAsync(FiltreBeneficiaires f, DemandePage page, CancellationToken ct = default)
    {
        await using var compte = db.CreateCommand(Beneficiaires + " SELECT count(*)::int FROM g");
        Filtrer(compte, f);
        var total = (int)(await compte.ExecuteScalarAsync(ct))!;
        var lignes = new List<PatientBeneficiaire>();
        if (total == 0) return new Page<PatientBeneficiaire>(lignes, 0, page.Page, page.Taille);

        await using var cmd = db.CreateCommand(Beneficiaires + $"""
            SELECT g.pid, btrim(p.nom || ' ' || COALESCE(p.prenom, '')), p.est_chronique, p.lien, o.nom,
                   g.ventes, g.achats, g.ventes_remise, g.remises, g.ventes_don, g.dons, g.derniere,
                   (SELECT string_agg(DISTINCT u.nom_complet, ', ' ORDER BY u.nom_complet)
                    FROM b JOIN utilisateur u ON u.id = b.utilisateur_id
                    WHERE b.pid = g.pid AND (b.montant_remise > 0 OR b.montant_don > 0)),
                   {TypesProduits} false),
                   {TypesProduits} true),
                   date_part('year', age(current_date, p.date_naissance))::int
            FROM g
            JOIN patient p ON p.id = g.pid
            LEFT JOIN organisme o ON o.id = p.organisme_id
            ORDER BY g.derniere DESC, g.pid
            OFFSET $5 LIMIT $6
            """);
        Filtrer(cmd, f);
        cmd.Parameters.AddWithValue(page.Decalage);
        cmd.Parameters.AddWithValue(page.Taille);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            lignes.Add(new PatientBeneficiaire(r.GetInt64(0), r.GetString(1), r.GetBoolean(2), Texte(r, 3), Texte(r, 4), r.GetInt32(5), r.GetDecimal(6),
                r.GetInt32(7), r.GetDecimal(8), r.GetInt32(9), r.GetDecimal(10), r.GetDateTime(11), Texte(r, 12), Texte(r, 13), Texte(r, 14),
                r.IsDBNull(15) ? null : r.GetInt32(15)));
        return new Page<PatientBeneficiaire>(lignes, total, page.Page, page.Taille);
    }

    private static string? Texte(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static void Filtrer(NpgsqlCommand cmd, FiltreBeneficiaires f)
    {
        cmd.Parameters.AddWithValue(f.Du);
        cmd.Parameters.AddWithValue(f.Au);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Type ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.EmployeId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
    }
}
