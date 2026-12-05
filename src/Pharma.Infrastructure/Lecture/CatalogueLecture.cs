using Npgsql;
using Pharma.Application.Catalogue;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Lecture;

public sealed class CatalogueLecture(NpgsqlDataSource db) : ICatalogueLecture
{
    // Accents ignorés des deux côtés : « paracet » trouve « Paracétamol » (saisie rapide au comptoir).
    // sans_accent() (033_index_performance.sql) est indexée en trigrammes sur le nom et la DCI :
    // chaque condition passe par un index, au lieu de recalculer tous les produits à chaque frappe.
    // Tolérance aux fautes : opérateur % de pg_trgm (similarité au moins 0,3, réglage par défaut).
    private const string SqlRecherche = """
        WITH q AS (SELECT sans_accent($1) AS t),
             trouves AS (
                SELECT id FROM produit WHERE code_barre = $1
                UNION SELECT p.id FROM produit p, q WHERE sans_accent(p.nom_commercial) ILIKE '%' || q.t || '%'
                UNION SELECT p.id FROM produit p, q WHERE sans_accent(p.nom_commercial) % q.t
                UNION SELECT p.id FROM produit p JOIN dci d ON d.id = p.dci_id, q WHERE sans_accent(d.nom) ILIKE '%' || q.t || '%')
        SELECT p.id, p.nom_commercial, d.nom, p.dosage, p.forme, p.prix_public,
               COALESCE(e.stock, 0)::int, p.classe, COALESCE(e.reserve, 0)::int
        FROM trouves t
        JOIN produit p ON p.id = t.id
        CROSS JOIN q
        LEFT JOIN dci d          ON d.id = p.dci_id
        -- Stock LIBRE : vendable (même calcul que v_etat_stock : lots ni périmés ni bloqués) moins la quantité mise de côté pour des ordonnances
        -- Tracodex Qarib (script 215, retirée de la vente jusqu'au retrait ou à l'annulation), lu pour ce produit seulement
        LEFT JOIN LATERAL (SELECT GREATEST(COALESCE(sum(l.quantite_disponible), 0) - qarib_quantite_reservee(p.id), 0) AS stock, qarib_quantite_reservee(p.id) AS reserve FROM lot l
                           WHERE l.produit_id = p.id AND l.date_peremption > current_date AND NOT l.bloque) e ON true
        WHERE (p.actif OR $3)
        ORDER BY COALESCE(p.code_barre = $1, false) DESC,
                 -- Au comptoir ($4) : disponible, puis rupture avec remplaçant (même DCI en stock vendable), puis rupture sans remplaçant
                 CASE WHEN NOT $4 THEN 0
                      WHEN COALESCE(e.stock, 0) > 0 THEN 0
                      WHEN p.dci_id IS NOT NULL AND EXISTS (
                           SELECT 1 FROM produit a JOIN lot la ON la.produit_id = a.id
                           WHERE a.dci_id = p.dci_id AND a.id <> p.id AND a.actif
                             AND la.quantite_disponible > 0 AND la.date_peremption > current_date AND NOT la.bloque) THEN 1
                      ELSE 2 END,
                 similarity(sans_accent(p.nom_commercial), q.t) DESC, p.nom_commercial
        LIMIT $2
        """;

    public async Task<IReadOnlyList<ProduitResume>> RechercherAsync(string texte, int limite, CancellationToken ct = default, bool inclureInactifs = false, bool auComptoir = false)
    {
        await using var cmd = db.CreateCommand(SqlRecherche);
        cmd.Parameters.AddWithValue(texte);
        cmd.Parameters.AddWithValue(limite);
        cmd.Parameters.AddWithValue(inclureInactifs);
        cmd.Parameters.AddWithValue(auComptoir);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<ProduitResume>();
        while (await r.ReadAsync(ct))
            liste.Add(new ProduitResume(
                r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                r.GetDecimal(5), r.GetInt32(6), CodesMetier.ClasseDepuisCode(r.GetString(7)), ReserveQarib: r.GetInt32(8)));
        return liste;
    }

    // Produits actifs d'une indication active (script 104) : par identifiant, ou libellé commençant par le texte (accents ignorés).
    // Même ordre qu'au comptoir : disponible, puis rupture avec remplaçant, puis sans remplaçant ; puis le nom.
    private const string SqlParIndication = """
        SELECT p.id, p.nom_commercial, d.nom, p.dosage, p.forme, p.prix_public, COALESCE(e.stock, 0)::int, p.classe, t.libelles, COALESCE(e.reserve, 0)::int
        FROM produit p
        LEFT JOIN dci d ON d.id = p.dci_id
        LEFT JOIN LATERAL (SELECT GREATEST(COALESCE(sum(l.quantite_disponible), 0) - qarib_quantite_reservee(p.id), 0) AS stock, qarib_quantite_reservee(p.id) AS reserve FROM lot l
                           WHERE l.produit_id = p.id AND l.date_peremption > current_date AND NOT l.bloque) e ON true
        -- Lot C (2026-12-01) : libellés des indications trouvées, affichés à la caisse (« Indication : Toux »)
        CROSS JOIN LATERAL (
            SELECT string_agg(i.libelle, ', ' ORDER BY i.libelle) AS libelles
            FROM produit_indication pi JOIN indication i ON i.id = pi.indication_id
            WHERE pi.produit_id = p.id AND i.actif
              AND (i.id = $2 OR ($2 IS NULL AND sans_accent(i.libelle) ILIKE sans_accent($1) || '%'))) t
        WHERE p.actif AND t.libelles IS NOT NULL
          AND p.id IN (SELECT pi.produit_id FROM produit_indication pi JOIN indication i ON i.id = pi.indication_id
                       WHERE i.actif AND (i.id = $2 OR ($2 IS NULL AND sans_accent(i.libelle) ILIKE sans_accent($1) || '%')))
        ORDER BY CASE WHEN COALESCE(e.stock, 0) > 0 THEN 0
                      WHEN p.dci_id IS NOT NULL AND EXISTS (
                           SELECT 1 FROM produit a JOIN lot la ON la.produit_id = a.id
                           WHERE a.dci_id = p.dci_id AND a.id <> p.id AND a.actif
                             AND la.quantite_disponible > 0 AND la.date_peremption > current_date AND NOT la.bloque) THEN 1
                      ELSE 2 END, p.nom_commercial
        LIMIT $3
        """;

    public async Task<IReadOnlyList<ProduitResume>> ParIndicationAsync(string? texte, long? indicationId, int limite, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(SqlParIndication);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)texte ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)indicationId ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Bigint });
        cmd.Parameters.AddWithValue(limite);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<ProduitResume>();
        while (await r.ReadAsync(ct))
            liste.Add(new ProduitResume(
                r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2),
                r.IsDBNull(3) ? null : r.GetString(3), r.IsDBNull(4) ? null : r.GetString(4),
                r.GetDecimal(5), r.GetInt32(6), CodesMetier.ClasseDepuisCode(r.GetString(7)), r.IsDBNull(8) ? null : r.GetString(8), r.GetInt32(9)));
        return liste;
    }
}
