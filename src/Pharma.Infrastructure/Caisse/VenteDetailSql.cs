using Npgsql;
using NpgsqlTypes;
using Pharma.Domain.Commun;
using Pharma.Domain.Ventes;

namespace Pharma.Infrastructure.Caisse;

/// <summary>
/// Vente au détail (scripts 256 et 257) : stock des unités d'un lot, dans la transaction de l'opération. Une boîte ouverte sort des boîtes
/// entières (mouvement_stock « ouverture_detail ») et ses unités passent dans lot.unites_entamees ; chaque mouvement d'unités est
/// inscrit dans mouvement_detail. Une boîte identifiée ouverte passe « entamee » avec ses unités restantes, mises à jour à chaque vente
/// jusqu'à épuisement (« vendue ») ; son historique reçoit l'ouverture et chaque vente.
/// </summary>
public static class VenteDetailSql
{
    /// <summary>
    /// Unités retirées des boîtes ouvertes sans vente (relecture du 2026-12-16) : périmées, cassées (sortie de stock) et manquantes à
    /// l'inventaire, valorisées au prix d'achat d'une unité (prix d'achat de la boîte ÷ unités de la boîte identifiée, sinon contenance du
    /// produit). Colonnes : cree_le, type, lot_id, utilisateur_id, reference, unites (positives), valeur. Lu par les rapports des sorties,
    /// le pilotage et la surveillance, qui lisent les boîtes dans mouvement_stock.
    /// </summary>
    /// <summary>
    /// Stock d'un lot en boîtes équivalentes (relecture du 2026-12-16) : boîtes entières + unités des boîtes ouvertes ÷ contenance du produit
    /// (figée tant que le lot a des unités ouvertes). Sert à la valeur du stock ; <paramref name="lot"/> : alias SQL de la table lot.
    /// </summary>
    internal static string BoitesEquivalentes(string lot) =>
        $"({lot}.quantite_disponible + {lot}.unites_entamees::numeric / COALESCE(NULLIF((SELECT pc.contenance FROM produit pc WHERE pc.id = {lot}.produit_id), 0), 1))";

    internal const string UnitesSortiesSql = """
        SELECT md.cree_le, md.type, md.lot_id, md.utilisateur_id, md.reference, -md.unites AS unites,
               -md.unites * lo.prix_achat_ht / COALESCE(NULLIF(b.unites_par_boite, 0), NULLIF(p.contenance, 0), 1) AS valeur
        FROM mouvement_detail md
        JOIN lot lo ON lo.id = md.lot_id
        JOIN produit p ON p.id = lo.produit_id
        LEFT JOIN boite b ON b.id = md.boite_id
        WHERE md.unites < 0 AND md.type IN ('perime', 'casse', 'inventaire')
        """;

    /// <summary>Stock d'unités du lot, verrouillé (lot puis boîtes, toujours dans cet ordre).</summary>
    private static async Task<StockUnites?> LireStockAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long lotId, CancellationToken ct)
    {
        int boites, entamees;
        await using (var cmd = new NpgsqlCommand("SELECT quantite_disponible, unites_entamees FROM lot WHERE id = $1 FOR UPDATE", cx, tx))
        {
            cmd.Parameters.AddWithValue(lotId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            (boites, entamees) = (r.GetInt32(0), r.GetInt32(1));
        }
        var identifiees = 0;
        var ouvertes = new List<BoiteEntamee>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT id, statut, unites_restantes FROM boite WHERE lot_id = $1 AND statut IN ('en_stock', 'entamee') ORDER BY id FOR UPDATE
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(lotId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                if (r.GetString(1) == "en_stock") identifiees++;
                else ouvertes.Add(new BoiteEntamee(r.GetInt64(0), r.GetInt32(2)));
        }
        return new StockUnites(boites, identifiees, entamees, ouvertes);
    }

    /// <summary>
    /// Sortie d'unités vendues (RegleBoitesDetail.Repartir) : boîte scannée d'abord, unités entamées, puis le moins de boîtes entières
    /// possible ; refus si le lot n'y suffit pas ou s'il faut ouvrir une boîte identifiée non scannée.
    /// </summary>
    public static async Task SortirAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long lotId, long ligneVenteId, int unites, int contenance,
        string reference, long utilisateurId, CancellationToken ct, long? boiteOuverte = null)
    {
        var stock = await LireStockAsync(cx, tx, lotId, ct) ?? throw new RegleMetierException("Lot introuvable : rescannez le produit.");
        (long Id, bool EnStock)? scan = null;
        if (boiteOuverte is { } b)
        {
            await using var cmd = new NpgsqlCommand("SELECT statut FROM boite WHERE id = $1 AND lot_id = $2", cx, tx);
            cmd.Parameters.AddWithValue(b);
            cmd.Parameters.AddWithValue(lotId);
            scan = await cmd.ExecuteScalarAsync(ct) switch
            {
                "en_stock" => (b, true),
                "entamee" => (b, false),
                _ => throw new RegleMetierException("La boîte scannée n’est ni en stock ni ouverte au détail dans ce lot : rescannez-la.",
                    RegleVenteDetail.ChampDetail)
            };
        }
        var prises = RegleBoitesDetail.Repartir(unites, contenance, stock, scan);

        var ouvertes = prises.Count(p => p.Ouverte);
        await using (var cmd = new NpgsqlCommand(
            "UPDATE lot SET quantite_disponible = quantite_disponible - $2, unites_entamees = unites_entamees + $3 WHERE id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(lotId);
            cmd.Parameters.AddWithValue(ouvertes);
            cmd.Parameters.AddWithValue(ouvertes * contenance - unites);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        if (ouvertes > 0)
        {
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES ($1, 'ouverture_detail', $2, $3, $4)
                """, cx, tx);
            cmd.Parameters.AddWithValue(lotId);
            cmd.Parameters.AddWithValue(-ouvertes);
            cmd.Parameters.AddWithValue(reference);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Boîtes sans identité ouvertes : un seul mouvement d'ouverture ; boîte identifiée : le sien, rattaché à la boîte
        var sansIdentite = prises.Count(p => p.Ouverte && p.BoiteId is null);
        if (sansIdentite > 0)
            await InscrireAsync(cx, tx, lotId, "ouverture", sansIdentite * contenance, ligneVenteId, null, reference, utilisateurId, ct);
        foreach (var p in prises)
        {
            if (p.BoiteId is { } boite)
            {
                if (p.Ouverte) await InscrireAsync(cx, tx, lotId, "ouverture", contenance, ligneVenteId, boite, reference, utilisateurId, ct);
                await MettreAJourBoiteAsync(cx, tx, boite, p, contenance, reference, utilisateurId, ct);
            }
            await InscrireAsync(cx, tx, lotId, "vente", -p.Unites, ligneVenteId, p.BoiteId, reference, utilisateurId, ct);
        }
    }

    /// <summary>Boîte identifiée : ouverte (« entamee ») ou mise à jour, « vendue » une fois épuisée ; historique de la boîte.</summary>
    private static async Task MettreAJourBoiteAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long boiteId, PriseDetail p, int contenance,
        string reference, long utilisateurId, CancellationToken ct)
    {
        var restantes = p.RestantesApres!.Value;
        int surCombien;
        await using (var cmd = new NpgsqlCommand("""
            UPDATE boite SET statut = CASE WHEN $2 = 0 THEN 'vendue' ELSE 'entamee' END, unites_restantes = $2,
                             unites_par_boite = COALESCE(unites_par_boite, $3)
            WHERE id = $1 RETURNING unites_par_boite
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(boiteId);
            cmd.Parameters.AddWithValue(restantes);
            cmd.Parameters.AddWithValue(contenance);
            surCombien = (int)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await using var evt = new NpgsqlCommand("""
            INSERT INTO boite_evenement (boite_id, type, utilisateur_id, commentaire) VALUES ($1, $2, $3, $4)
            """, cx, tx);
        evt.Parameters.AddWithValue(boiteId);
        evt.Parameters.AddWithValue(p.Ouverte ? "ouverture_detail" : "vente_detail");
        evt.Parameters.AddWithValue(utilisateurId);
        evt.Parameters.AddWithValue($"{reference} : {RegleBoitesDetail.Historique(p.Unites, restantes, surCombien)}");
        await evt.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Unités rendues au stock (annulation d'une vente, retour d'un patient) : elles reviennent dans les boîtes identifiées d'où elles
    /// venaient (mouvements de la ligne ; une boîte épuisée redevient « entamee »), sinon dans les boîtes ouvertes sans identité.
    /// </summary>
    public static async Task RemettreAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long lotId, long ligneVenteId, int unites, string type,
        string reference, long utilisateurId, CancellationToken ct)
    {
        if (unites <= 0) return;
        await using (var verrou = new NpgsqlCommand("SELECT 1 FROM lot WHERE id = $1 FOR UPDATE", cx, tx))
        {
            verrou.Parameters.AddWithValue(lotId);
            await verrou.ExecuteNonQueryAsync(ct);
        }
        // Unités vendues par boîte identifiée, moins celles déjà rendues à cette boîte (annulation ou retour précédent)
        var parBoite = new List<(long Boite, int Unites)>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT boite_id, -sum(unites)::int FROM mouvement_detail
            WHERE ligne_vente_id = $1 AND boite_id IS NOT NULL AND type IN ('vente', 'annulation_vente', 'retour_client')
            GROUP BY boite_id HAVING -sum(unites) > 0 ORDER BY boite_id DESC
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(ligneVenteId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) parBoite.Add((r.GetInt64(0), r.GetInt32(1)));
        }
        await using (var cmd = new NpgsqlCommand("UPDATE lot SET unites_entamees = unites_entamees + $2 WHERE id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(lotId);
            cmd.Parameters.AddWithValue(unites);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        var reste = unites;
        foreach (var (boite, vendues) in parBoite)
        {
            if (reste == 0) break;
            var rendues = Math.Min(reste, vendues);
            // Boîte encore ouverte ou épuisée (vendue) : les unités y retournent ; sortie autrement (détruite…) : comptées sans identité
            int? restantes;
            await using (var cmd = new NpgsqlCommand("""
                UPDATE boite SET statut = 'entamee', unites_restantes = least(unites_par_boite, unites_restantes + $2)
                WHERE id = $1 AND statut IN ('entamee', 'vendue') AND unites_restantes IS NOT NULL
                RETURNING unites_restantes
                """, cx, tx))
            {
                cmd.Parameters.AddWithValue(boite);
                cmd.Parameters.AddWithValue(rendues);
                restantes = await cmd.ExecuteScalarAsync(ct) as int?;
            }
            if (restantes is null) continue;
            await using (var evt = new NpgsqlCommand("""
                INSERT INTO boite_evenement (boite_id, type, utilisateur_id, commentaire) VALUES ($1, 'retour_client', $2, $3)
                """, cx, tx))
            {
                evt.Parameters.AddWithValue(boite);
                evt.Parameters.AddWithValue(utilisateurId);
                evt.Parameters.AddWithValue($"{reference} : {rendues} unité(s) remise(s) dans la boîte ouverte au détail, {restantes} restante(s)");
                await evt.ExecuteNonQueryAsync(ct);
            }
            await InscrireAsync(cx, tx, lotId, type, rendues, ligneVenteId, boite, reference, utilisateurId, ct);
            reste -= rendues;
        }
        if (reste > 0) await InscrireAsync(cx, tx, lotId, type, reste, ligneVenteId, null, reference, utilisateurId, ct);
    }

    /// <summary>
    /// Unités retirées des boîtes ouvertes (écart d'inventaire négatif, unités périmées ou cassées), RegleBoitesDetail.Retirer : une boîte
    /// identifiée vidée passe <paramref name="statutVide"/> (« manquante », « detruite »). auPlusLeStock : borné aux unités entamées
    /// actuelles (inventaire : des unités ont pu être vendues depuis le comptage). Rend les unités réellement retirées.
    /// </summary>
    public static async Task<int> RetirerAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long lotId, int unites, string type, string statutVide,
        string evenement, string reference, long utilisateurId, CancellationToken ct, bool auPlusLeStock = false)
    {
        if (unites <= 0) return 0;
        var stock = await LireStockAsync(cx, tx, lotId, ct) ?? throw new RegleMetierException("Lot introuvable.");
        if (auPlusLeStock) unites = Math.Min(unites, stock.UnitesEntamees);
        if (unites <= 0) return 0;
        var prises = RegleBoitesDetail.Retirer(unites, stock.UnitesEntamees, stock.Entamees);
        await using (var cmd = new NpgsqlCommand("UPDATE lot SET unites_entamees = unites_entamees - $2 WHERE id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(lotId);
            cmd.Parameters.AddWithValue(unites);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        foreach (var p in prises)
        {
            if (p.BoiteId is { } boite)
            {
                await using (var cmd = new NpgsqlCommand("""
                    UPDATE boite SET unites_restantes = $2, statut = CASE WHEN $2 = 0 THEN $3 ELSE statut END WHERE id = $1
                    """, cx, tx))
                {
                    cmd.Parameters.AddWithValue(boite);
                    cmd.Parameters.AddWithValue(p.RestantesApres!.Value);
                    cmd.Parameters.AddWithValue(statutVide);
                    await cmd.ExecuteNonQueryAsync(ct);
                }
                await using var evt = new NpgsqlCommand("""
                    INSERT INTO boite_evenement (boite_id, type, utilisateur_id, commentaire) VALUES ($1, $2, $3, $4)
                    """, cx, tx);
                evt.Parameters.AddWithValue(boite);
                evt.Parameters.AddWithValue(evenement);
                evt.Parameters.AddWithValue(utilisateurId);
                evt.Parameters.AddWithValue($"{reference} : {p.Unites} unité(s) retirée(s) de la boîte ouverte au détail, {p.RestantesApres} restante(s)");
                await evt.ExecuteNonQueryAsync(ct);
            }
            await InscrireAsync(cx, tx, lotId, type, -p.Unites, null, p.BoiteId, reference, utilisateurId, ct);
        }
        return unites;
    }

    /// <summary>Unités ajoutées aux boîtes ouvertes sans identité (écart d'inventaire positif).</summary>
    public static async Task AjouterAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long lotId, int unites, string type, string reference,
        long utilisateurId, CancellationToken ct)
    {
        if (unites <= 0) return;
        await using (var cmd = new NpgsqlCommand("UPDATE lot SET unites_entamees = unites_entamees + $2 WHERE id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(lotId);
            cmd.Parameters.AddWithValue(unites);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await InscrireAsync(cx, tx, lotId, type, unites, null, null, reference, utilisateurId, ct);
    }

    private static async Task InscrireAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long lotId, string type, int unites, long? ligneVenteId,
        long? boiteId, string reference, long utilisateurId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            INSERT INTO mouvement_detail (lot_id, type, unites, ligne_vente_id, boite_id, reference, utilisateur_id) VALUES ($1, $2, $3, $4, $5, $6, $7)
            """, cx, tx);
        cmd.Parameters.AddWithValue(lotId);
        cmd.Parameters.AddWithValue(type);
        cmd.Parameters.AddWithValue(unites);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)ligneVenteId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)boiteId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.AddWithValue(reference);
        cmd.Parameters.AddWithValue(utilisateurId);
        await cmd.ExecuteNonQueryAsync(ct);
    }
}
