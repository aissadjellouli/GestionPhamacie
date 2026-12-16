using Npgsql;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Lecture;

/// <summary>Sortie de boîtes périmées ou cassées : lot, mouvement (registre tenu par le déclencheur), boîtes détruites.</summary>
public sealed class SortiesStockSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null) : ISortiesStock
{
    private const string Requete = """
        SELECT l.id, l.produit_id, p.nom_commercial, l.numero_lot, l.date_peremption, l.quantite_disponible, l.bloque,
               p.classe IN ('psychotrope', 'stupefiant'),
               (SELECT count(*)::int FROM boite b WHERE b.lot_id = l.id AND b.statut = 'en_stock'), l.unites_entamees
        FROM lot l JOIN produit p ON p.id = l.produit_id
        """;

    private static LotEnStock Lire(NpgsqlDataReader r) => new(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3),
        r.GetFieldValue<DateOnly>(4), r.GetInt32(5), r.GetBoolean(6), r.GetBoolean(7), r.GetInt32(8), r.GetInt32(9));

    public async Task<IReadOnlyList<Pharma.Application.Achats.BoiteEnStock>> BoitesEnStockAsync(long lotId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT id, COALESCE(code_etiquette, numero_serie) FROM boite
            WHERE lot_id = $1 AND statut = 'en_stock' AND COALESCE(code_etiquette, numero_serie) IS NOT NULL ORDER BY id
            """);
        cmd.Parameters.AddWithValue(lotId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<Pharma.Application.Achats.BoiteEnStock>();
        while (await r.ReadAsync(ct)) liste.Add(new(r.GetInt64(0), r.GetString(1)));
        return liste;
    }

    public async Task<IReadOnlyList<LotEnStock>> LotsAsync(long produitId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(Requete + " WHERE l.produit_id = $1 AND (l.quantite_disponible > 0 OR l.unites_entamees > 0) ORDER BY l.date_peremption, l.id");
        cmd.Parameters.AddWithValue(produitId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<LotEnStock>();
        while (await r.ReadAsync(ct)) liste.Add(Lire(r));
        return liste;
    }

    public async Task<LotEnStock?> LotAsync(long lotId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand(Requete + " WHERE l.id = $1");
        cmd.Parameters.AddWithValue(lotId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? Lire(r) : null;
    }

    public async Task<int> SortirAsync(SortieStockAEcrire s, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        // Don : lot bloqué ou périmé refusé, contrôle sous verrou du lot (les autres sorties restent possibles)
        if (s.Motif == "echantillon")
        {
            await using var controle = new NpgsqlCommand("""
                SELECT l.bloque, l.date_peremption <= current_date, p.nom_commercial, l.numero_lot
                FROM lot l JOIN produit p ON p.id = l.produit_id WHERE l.id = $1 FOR UPDATE OF l
                """, cx, tx);
            controle.Parameters.AddWithValue(s.LotId);
            await using var lu = await controle.ExecuteReaderAsync(ct);
            if (!await lu.ReadAsync(ct)) throw new RegleMetierException("Lot introuvable.");
            var refus = Pharma.Application.Stock.DeclarerSortieStock.RefusDon(lu.GetString(2), lu.GetString(3), lu.GetBoolean(0), lu.GetBoolean(1));
            if (refus is not null) throw new RegleMetierException(refus, "motif_sortie");
        }
        // Vente au détail (script 257) : unités des boîtes ouvertes sorties (périmé ou cassé), boîte identifiée vidée « détruite »
        if (s.Unites > 0)
        {
            int entamees;
            await using (var lire = new NpgsqlCommand("SELECT unites_entamees FROM lot WHERE id = $1 FOR UPDATE", cx, tx))
            {
                lire.Parameters.AddWithValue(s.LotId);
                entamees = await lire.ExecuteScalarAsync(ct) as int? ?? 0;
            }
            if (entamees < s.Unites) throw new RegleMetierException("Le stock du lot vient de changer : rechargez la liste.");
            await Caisse.VenteDetailSql.RetirerAsync(cx, tx, s.LotId, s.Unites, s.Motif, "detruite", "destruction", s.Reference, s.UtilisateurId, ct);
        }
        if (s.Quantite == 0)
        {
            if (s.Journal?.Invoke(0) is { } j0)
                await Securite.JournalSql.EcrireAsync(cx, tx, s.UtilisateurId, j0.Action, j0.TableCible, j0.EnregistrementId, j0.Details, j0.PermissionCode, ct,
                    autorisation?.AutoriseParId);
            await tx.CommitAsync(ct);
            return 0;
        }
        await using (var verrou = new NpgsqlCommand(
            "UPDATE lot SET quantite_disponible = quantite_disponible - $2 WHERE id = $1 AND quantite_disponible >= $2", cx, tx))
        {
            verrou.Parameters.AddWithValue(s.LotId);
            verrou.Parameters.AddWithValue(s.Quantite);
            if (await verrou.ExecuteNonQueryAsync(ct) == 0) throw new RegleMetierException("Le stock du lot vient de changer : rechargez la liste.");
        }
        // Mouvement négatif : le déclencheur inscrit au registre la destruction (périmé) ou la casse d'un psychotrope
        await using (var mvt = new NpgsqlCommand("""
            INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES ($1, $2, $3, $4, $5)
            """, cx, tx))
        {
            mvt.Parameters.AddWithValue(s.LotId);
            mvt.Parameters.AddWithValue(s.Motif);
            mvt.Parameters.AddWithValue(-s.Quantite);
            mvt.Parameters.AddWithValue(s.Reference);
            mvt.Parameters.AddWithValue(s.UtilisateurId);
            await mvt.ExecuteNonQueryAsync(ct);
        }
        // Boîtes identifiées sorties : celles scannées (revue n° 33, sortie partielle d'un lot suivi à la boîte : jamais une autre boîte du
        // lot à leur place) ; sortie de tout le lot : toutes, les plus anciennes d'abord (autant que de boîtes sorties)
        int detruites;
        await using (var boites = new NpgsqlCommand("""
            WITH choisies AS (
                SELECT id FROM boite WHERE lot_id = $1 AND statut = 'en_stock' AND ($6::bigint[] IS NULL OR id = ANY($6))
                ORDER BY id LIMIT $2 FOR UPDATE),
            evenements AS (
                INSERT INTO boite_evenement (boite_id, type, utilisateur_id, commentaire)
                SELECT id, CASE WHEN $5 = 'echantillon' THEN 'echantillon' ELSE 'destruction' END, $3, $4 FROM choisies)
            UPDATE boite SET statut = CASE WHEN $5 = 'echantillon' THEN 'donnee' ELSE 'detruite' END WHERE id IN (SELECT id FROM choisies)
            """, cx, tx))
        {
            boites.Parameters.AddWithValue(s.LotId);
            boites.Parameters.AddWithValue(s.Quantite);
            boites.Parameters.AddWithValue(s.UtilisateurId);
            boites.Parameters.AddWithValue(s.Reference);
            boites.Parameters.AddWithValue(s.Motif);
            boites.Parameters.Add(new NpgsqlParameter { NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Array | NpgsqlTypes.NpgsqlDbType.Bigint,
                Value = s.Boites is null ? DBNull.Value : s.Boites.ToArray() });
            detruites = await boites.ExecuteNonQueryAsync(ct);
        }
        if (s.Boites is not null && detruites != s.Boites.Count)
            throw new RegleMetierException("Une boîte scannée n’est plus en stock dans ce lot : rechargez la liste et scannez de nouveau.", "boites_sortie");
        if (s.Journal?.Invoke(detruites) is { } j)
            await Securite.JournalSql.EcrireAsync(cx, tx, s.UtilisateurId, j.Action, j.TableCible, j.EnregistrementId, j.Details, j.PermissionCode, ct,
                autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
        return detruites;
    }
}
