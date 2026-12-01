using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Catalogue;
using Pharma.Application.Commun;
using Pharma.Domain.Catalogue;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Lecture;

/// <summary>Indications thérapeutiques (script 104) : jamais supprimées ; libellé unique sans tenir compte de la casse (ux_indication_libelle).</summary>
public sealed class IndicationsSql(NpgsqlDataSource db) : IIndications
{
    private const string Colonnes = """
        i.id, i.libelle, i.actif, (SELECT count(*) FROM produit_indication pi WHERE pi.indication_id = i.id)::int FROM indication i
        """;

    public async Task<Page<Indication>> ListerAsync(bool? actif, string? recherche, DemandePage page, CancellationToken ct = default)
    {
        const string Filtre = """
            ($1::boolean IS NULL OR i.actif = $1)
            AND ($2::text IS NULL OR sans_accent(i.libelle) ILIKE '%' || sans_accent($2) || '%')
            """;
        await using var cx = await db.OpenConnectionAsync(ct);
        void Parametres(NpgsqlCommand c)
        {
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)actif ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Boolean });
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)recherche ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        }
        int total;
        await using (var compte = new NpgsqlCommand($"SELECT count(*) FROM indication i WHERE {Filtre}", cx))
        {
            Parametres(compte);
            total = (int)(long)(await compte.ExecuteScalarAsync(ct))!;
        }
        await using var cmd = new NpgsqlCommand($"SELECT {Colonnes} WHERE {Filtre} ORDER BY i.libelle LIMIT $3 OFFSET $4", cx);
        Parametres(cmd);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        var liste = await LireTout(cmd, ct);
        return new Page<Indication>(liste, total, page.Page, page.Taille);
    }

    public async Task<IReadOnlyList<Indication>> ParIdsAsync(IReadOnlyCollection<long> ids, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {Colonnes} WHERE i.id = ANY($1) ORDER BY i.libelle");
        cmd.Parameters.AddWithValue(ids.ToArray());
        return await LireTout(cmd, ct);
    }

    public async Task<long> EnregistrerAsync(long? id, string libelle, bool actif, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(id is null
            ? "INSERT INTO indication (libelle, actif) VALUES ($1, $2) RETURNING id"
            : "UPDATE indication SET libelle = $1, actif = $2 WHERE id = $3 RETURNING id");
        cmd.Parameters.AddWithValue(libelle);
        cmd.Parameters.AddWithValue(actif);
        if (id is { } i) cmd.Parameters.AddWithValue(i);
        try
        {
            return await cmd.ExecuteScalarAsync(ct) is long nouvel ? nouvel : throw new RegleMetierException("Indication introuvable.");
        }
        catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
        {
            throw new RegleMetierException($"L’indication « {libelle} » existe déjà.", "libelle");
        }
    }

    public async Task<IReadOnlyList<Indication>> DuProduitAsync(long produitId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            SELECT {Colonnes} WHERE i.id IN (SELECT indication_id FROM produit_indication WHERE produit_id = $1) ORDER BY i.libelle
            """);
        cmd.Parameters.AddWithValue(produitId);
        return await LireTout(cmd, ct);
    }

    public async Task RemplacerDuProduitAsync(long produitId, IReadOnlyList<long> indicationIds, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        await using (var verif = new NpgsqlCommand("SELECT 1 FROM produit WHERE id = $1 FOR UPDATE", cx, tx))
        {
            verif.Parameters.AddWithValue(produitId);
            if (await verif.ExecuteScalarAsync(ct) is null) throw new RegleMetierException("Produit introuvable.");
        }
        await using (var suppr = new NpgsqlCommand("DELETE FROM produit_indication WHERE produit_id = $1 AND NOT (indication_id = ANY($2))", cx, tx))
        {
            suppr.Parameters.AddWithValue(produitId);
            suppr.Parameters.AddWithValue(indicationIds.ToArray());
            await suppr.ExecuteNonQueryAsync(ct);
        }
        await using (var ajout = new NpgsqlCommand("""
            INSERT INTO produit_indication (produit_id, indication_id) SELECT $1, unnest($2::bigint[]) ON CONFLICT DO NOTHING
            """, cx, tx))
        {
            ajout.Parameters.AddWithValue(produitId);
            ajout.Parameters.AddWithValue(indicationIds.ToArray());
            await ajout.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
    }

    // ---- Produits de l'indication (2026-12-01, lot C) ----

    public async Task<Page<ProduitIndique>> ProduitsAsync(long indicationId, string? recherche, DemandePage page, CancellationToken ct = default)
    {
        const string Depuis = """
            FROM produit_indication pi
            JOIN produit p ON p.id = pi.produit_id
            LEFT JOIN dci d ON d.id = p.dci_id
            WHERE pi.indication_id = $1
              AND ($2::text IS NULL OR sans_accent(p.nom_commercial) ILIKE '%' || sans_accent($2) || '%'
                   OR sans_accent(COALESCE(d.nom, '')) ILIKE '%' || sans_accent($2) || '%')
            """;
        await using var cx = await db.OpenConnectionAsync(ct);
        void Parametres(NpgsqlCommand c)
        {
            c.Parameters.AddWithValue(indicationId);
            c.Parameters.Add(new NpgsqlParameter { Value = (object?)recherche ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        }
        int total;
        await using (var compte = new NpgsqlCommand($"SELECT count(*) {Depuis}", cx))
        {
            Parametres(compte);
            total = (int)(long)(await compte.ExecuteScalarAsync(ct))!;
        }
        // Stock vendable : lots ni périmés ni bloqués (même calcul que la recherche au comptoir)
        await using var cmd = new NpgsqlCommand($"""
            SELECT p.id, p.nom_commercial, d.nom, p.dosage, p.forme,
                   COALESCE((SELECT sum(l.quantite_disponible) FROM lot l
                             WHERE l.produit_id = p.id AND l.date_peremption > current_date AND NOT l.bloque), 0)::int,
                   p.actif, (SELECT count(*) FROM produit_indication x WHERE x.produit_id = p.id)::int
            {Depuis}
            ORDER BY p.nom_commercial, p.id LIMIT $3 OFFSET $4
            """, cx);
        Parametres(cmd);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        var liste = new List<ProduitIndique>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
            liste.Add(new ProduitIndique(r.GetInt64(0), r.GetString(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3),
                r.IsDBNull(4) ? null : r.GetString(4), r.GetInt32(5), r.GetBoolean(6), r.GetInt32(7)));
        return new Page<ProduitIndique>(liste, total, page.Page, page.Taille);
    }

    public async Task<IReadOnlyList<long>?> ProduitsDeLaDciAsync(string dci, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT EXISTS (SELECT 1 FROM dci WHERE lower(nom) = lower($1)),
                   ARRAY(SELECT p.id FROM produit p JOIN dci d ON d.id = p.dci_id WHERE lower(d.nom) = lower($1) AND p.actif ORDER BY p.id)
            """);
        cmd.Parameters.AddWithValue(dci);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return r.GetBoolean(0) ? r.GetFieldValue<long[]>(1) : null;
    }

    public async Task<IReadOnlyList<EtatProduitIndication>> EtatProduitsAsync(long indicationId, IReadOnlyCollection<long> produitIds, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT p.id, p.nom_commercial,
                   (SELECT count(*) FROM produit_indication x WHERE x.produit_id = p.id)::int,
                   EXISTS (SELECT 1 FROM produit_indication x WHERE x.produit_id = p.id AND x.indication_id = $1)
            FROM produit p WHERE p.id = ANY($2) ORDER BY p.nom_commercial, p.id
            """);
        cmd.Parameters.AddWithValue(indicationId);
        cmd.Parameters.AddWithValue(produitIds.ToArray());
        var liste = new List<EtatProduitIndication>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(new EtatProduitIndication(r.GetInt64(0), r.GetString(1), r.GetInt32(2), r.GetBoolean(3)));
        return liste;
    }

    public async Task<IReadOnlyList<long>> AjouterProduitsAsync(long indicationId, IReadOnlyCollection<long> produitIds, CancellationToken ct = default)
    {
        // Garde dans la même instruction : jamais plus de 20 indications par produit (RegleIndication.ParProduitMax), même en concurrence
        await using var cmd = db.CreateCommand($"""
            INSERT INTO produit_indication (produit_id, indication_id)
            SELECT p.id, $1 FROM produit p
            WHERE p.id = ANY($2) AND (SELECT count(*) FROM produit_indication x WHERE x.produit_id = p.id) < {RegleIndication.ParProduitMax}
            ON CONFLICT DO NOTHING
            RETURNING produit_id
            """);
        cmd.Parameters.AddWithValue(indicationId);
        cmd.Parameters.AddWithValue(produitIds.ToArray());
        return await LireIds(cmd, ct);
    }

    public async Task<IReadOnlyList<long>> RetirerProduitsAsync(long indicationId, IReadOnlyCollection<long> produitIds, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("DELETE FROM produit_indication WHERE indication_id = $1 AND produit_id = ANY($2) RETURNING produit_id");
        cmd.Parameters.AddWithValue(indicationId);
        cmd.Parameters.AddWithValue(produitIds.ToArray());
        return await LireIds(cmd, ct);
    }

    public async Task<IReadOnlyList<Indication>> ActivesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"SELECT {Colonnes} WHERE i.actif ORDER BY i.libelle");
        return await LireTout(cmd, ct);
    }

    private static async Task<IReadOnlyList<long>> LireIds(NpgsqlCommand cmd, CancellationToken ct)
    {
        var ids = new List<long>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) ids.Add(r.GetInt64(0));
        return ids;
    }

    private static async Task<IReadOnlyList<Indication>> LireTout(NpgsqlCommand cmd, CancellationToken ct)
    {
        var liste = new List<Indication>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(new Indication(r.GetInt64(0), r.GetString(1), r.GetBoolean(2), r.GetInt32(3)));
        return liste;
    }
}
