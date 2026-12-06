using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Patients;

namespace Pharma.Infrastructure.Patients;

/// <summary>
/// Historique des achats d'un patient (2026-12-06) : ventes validées dont le bénéficiaire (« Pour » avec une fiche, sinon le patient de la
/// vente) est l'un des patients demandés, la plus récente d'abord ; lecture seule (idx_vente_patient, ix_vente_pour_patient,
/// idx_ligne_vente_vente, idx_retour_ligne_vente). Les lignes de la page sont lues en une seconde requête.
/// </summary>
public sealed class HistoriquePatientSql(NpgsqlDataSource db) : IHistoriquePatient
{
    private const string Conditions = """
        WHERE v.statut = 'validee'
          AND (v.pour_patient_id = ANY($1) OR (v.pour_patient_id IS NULL AND v.patient_id = ANY($1)))
          AND ($2::date IS NULL OR v.date_vente >= $2::date)
          AND ($3::date IS NULL OR v.date_vente < $3::date + 1)
        """;

    private const string SousRegistre = "p.classe IN ('psychotrope', 'stupefiant')";

    public async Task<Page<VenteHistorique>> PageAsync(FiltreHistoriquePatient f, DemandePage page, CancellationToken ct = default)
    {
        await using var compte = db.CreateCommand("SELECT count(*) FROM vente v " + Conditions);
        Parametres(compte, f);
        var total = Convert.ToInt32(await compte.ExecuteScalarAsync(ct));

        var ventes = new List<VenteHistorique>();
        await using (var cmd = db.CreateCommand($"""
            SELECT v.id, v.numero, v.date_vente, v.type, b.id, trim(b.nom || ' ' || COALESCE(b.prenom, '')),
                   CASE WHEN v.pour_patient_id IS NOT NULL AND v.patient_id IS DISTINCT FROM v.pour_patient_id
                        THEN (SELECT trim(a.nom || ' ' || COALESCE(a.prenom, '')) FROM patient a WHERE a.id = v.patient_id) END,
                   v.pour_nom, m.nom, o.date_prescription, o.numero, o.chemin_scan IS NOT NULL
            FROM vente v
            JOIN patient b ON b.id = COALESCE(v.pour_patient_id, v.patient_id)
            LEFT JOIN ordonnance o ON o.id = v.ordonnance_id
            LEFT JOIN medecin m ON m.id = o.medecin_id
            {Conditions}
            ORDER BY v.date_vente DESC, v.id DESC
            OFFSET $4 LIMIT $5
            """))
        {
            Parametres(cmd, f);
            cmd.Parameters.AddWithValue(page.Decalage);
            cmd.Parameters.AddWithValue(page.Taille);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                ventes.Add(new VenteHistorique(r.GetInt64(0), r.GetString(1), r.GetDateTime(2), r.GetString(3), r.GetInt64(4), r.GetString(5),
                    Texte(r, 6), Texte(r, 7), Texte(r, 8), r.IsDBNull(9) ? null : r.GetFieldValue<DateOnly>(9), Texte(r, 10), r.GetBoolean(11), []));
        }
        if (ventes.Count == 0) return new Page<VenteHistorique>(ventes, total, page.Page, page.Taille);

        var produits = ventes.ToDictionary(v => v.VenteId, _ => new List<ProduitHistorique>());
        await using (var cmd = db.CreateCommand($"""
            SELECT l.vente_id,
                   COALESCE(p.nom_commercial || COALESCE(' ' || p.dosage, ''), l.libelle, 'Prestation'),
                   l.quantite,
                   COALESCE((SELECT sum(r.quantite) FROM retour_client_ligne r WHERE r.ligne_vente_id = l.id), 0)::int,
                   COALESCE({SousRegistre}, false)
            FROM ligne_vente l
            LEFT JOIN produit p ON p.id = l.produit_id
            WHERE l.vente_id = ANY($1)
            ORDER BY l.vente_id, l.id
            """))
        {
            cmd.Parameters.AddWithValue(ventes.Select(v => v.VenteId).ToArray());
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                produits[r.GetInt64(0)].Add(new ProduitHistorique(r.GetString(1), r.GetInt32(2), r.GetInt32(3), r.GetBoolean(4)));
        }
        return new Page<VenteHistorique>(ventes.Select(v => v with { Produits = produits[v.VenteId] }).ToList(), total, page.Page, page.Taille);
    }

    public async Task<OrdonnanceDeVente?> OrdonnanceAsync(long venteId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT COALESCE(v.pour_patient_id, v.patient_id), o.chemin_scan,
                   EXISTS (SELECT 1 FROM ligne_vente l JOIN produit p ON p.id = l.produit_id WHERE l.vente_id = v.id AND {SousRegistre})
            FROM vente v
            LEFT JOIN ordonnance o ON o.id = v.ordonnance_id
            WHERE v.id = $1 AND v.statut = 'validee' AND COALESCE(v.pour_patient_id, v.patient_id) IS NOT NULL
            """);
        cmd.Parameters.AddWithValue(venteId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new OrdonnanceDeVente(r.GetInt64(0), Texte(r, 1), r.GetBoolean(2)) : null;
    }

    private static string? Texte(NpgsqlDataReader r, int i) => r.IsDBNull(i) ? null : r.GetString(i);

    private static void Parametres(NpgsqlCommand cmd, FiltreHistoriquePatient f)
    {
        cmd.Parameters.AddWithValue(f.PatientIds.ToArray());
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Du ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)f.Au ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
    }
}
