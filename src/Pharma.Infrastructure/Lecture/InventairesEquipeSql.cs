using Npgsql;
using Pharma.Application.Stock;

namespace Pharma.Infrastructure.Lecture;

/// <summary>
/// Inventaire à plusieurs employés (script 230) : réglages du titulaire (parametre_inventaire_equipe), produits tenus
/// (inventaire_reservation), rayons de l'inventaire complet attribués ou aidés (campagne_rayon_employe). Tables locales.
/// </summary>
public sealed class InventairesEquipeSql(NpgsqlDataSource db) : IInventairesEquipe
{
    public async Task<ParametresEquipeInventaire> ParametresAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT comptage, repartition FROM parametre_inventaire_equipe WHERE id = 1");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new ParametresEquipeInventaire(r.GetString(0), r.GetString(1)) : ParametresEquipeInventaire.ParDefaut;
    }

    public async Task ModifierParametresAsync(ParametresEquipeInventaire p, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO parametre_inventaire_equipe (id, comptage, repartition, modifie_le, modifie_par) VALUES (1, $1, $2, now(), $3)
            ON CONFLICT (id) DO UPDATE SET comptage = EXCLUDED.comptage, repartition = EXCLUDED.repartition,
                modifie_le = EXCLUDED.modifie_le, modifie_par = EXCLUDED.modifie_par
            """);
        cmd.Parameters.AddWithValue(p.Comptage);
        cmd.Parameters.AddWithValue(p.Repartition);
        cmd.Parameters.AddWithValue(utilisateurId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<long?> CampagneEnCoursAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT id FROM campagne_inventaire WHERE statut = 'en_cours' ORDER BY id DESC LIMIT 1");
        return await cmd.ExecuteScalarAsync(ct) as long?;
    }

    public async Task<TenuPar> ReserverAsync(long inventaireId, long produitId, long utilisateurId, CancellationToken ct = default)
    {
        // Deux employés qui ouvrent le même produit au même instant : la clé (inventaire, produit) n'en garde qu'un, l'autre lit le premier
        await using (var ins = db.CreateCommand("""
            INSERT INTO inventaire_reservation (inventaire_id, produit_id, utilisateur_id) VALUES ($1, $2, $3)
            ON CONFLICT (inventaire_id, produit_id) DO NOTHING
            """))
        {
            ins.Parameters.AddWithValue(inventaireId);
            ins.Parameters.AddWithValue(produitId);
            ins.Parameters.AddWithValue(utilisateurId);
            await ins.ExecuteNonQueryAsync(ct);
        }
        await using var lire = db.CreateCommand("""
            SELECT r.utilisateur_id, u.nom_complet FROM inventaire_reservation r JOIN utilisateur u ON u.id = r.utilisateur_id
            WHERE r.inventaire_id = $1 AND r.produit_id = $2
            """);
        lire.Parameters.AddWithValue(inventaireId);
        lire.Parameters.AddWithValue(produitId);
        await using var rd = await lire.ExecuteReaderAsync(ct);
        if (!await rd.ReadAsync(ct)) throw new InvalidOperationException("Réservation du produit introuvable.");
        return new TenuPar(rd.GetInt64(0), rd.GetString(1));
    }

    public async Task<TenuPar?> LibererAsync(long inventaireId, long produitId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            WITH sup AS (DELETE FROM inventaire_reservation WHERE inventaire_id = $1 AND produit_id = $2 RETURNING utilisateur_id)
            SELECT sup.utilisateur_id, u.nom_complet FROM sup JOIN utilisateur u ON u.id = sup.utilisateur_id
            """);
        cmd.Parameters.AddWithValue(inventaireId);
        cmd.Parameters.AddWithValue(produitId);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        return await r.ReadAsync(ct) ? new TenuPar(r.GetInt64(0), r.GetString(1)) : null;
    }

    public async Task<AccesRayonLu> AccesRayonAsync(long campagneId, string rayon, long utilisateurId, CancellationToken ct = default)
    {
        // Lignes du rayon : celles de l'employé (attribué, aide) et les attributions des collègues (nom affiché et noté au journal)
        await using var cmd = db.CreateCommand("""
            SELECT c.utilisateur_id, c.nature, u.nom_complet FROM campagne_rayon_employe c JOIN utilisateur u ON u.id = c.utilisateur_id
            WHERE c.campagne_id = $1 AND c.rayon = $2 AND (c.utilisateur_id = $3 OR c.nature = 'attribue')
            ORDER BY u.nom_complet, c.utilisateur_id
            """);
        cmd.Parameters.AddWithValue(campagneId);
        cmd.Parameters.AddWithValue(rayon);
        cmd.Parameters.AddWithValue(utilisateurId);
        bool attribue = false, aide = false;
        var autres = new List<EmployeInventaire>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct))
        {
            if (r.GetInt64(0) == utilisateurId) { attribue |= r.GetString(1) == "attribue"; aide |= r.GetString(1) == "aide"; }
            else autres.Add(new EmployeInventaire(r.GetInt64(0), r.GetString(2)));
        }
        return new AccesRayonLu(attribue, aide, autres);
    }

    public async Task<RemiseAZeroInventaire> RepartirDeZeroAsync(long inventaireId, long produitId, long utilisateurId, CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        // Inventaire partagé (la clôture, qui le prend FOR UPDATE, attend) puis lignes du produit verrouillées (id croissant)
        await using (var cmd = new NpgsqlCommand("SELECT statut FROM inventaire WHERE id = $1 FOR SHARE", cnx, tx))
        {
            cmd.Parameters.AddWithValue(inventaireId);
            if (await cmd.ExecuteScalarAsync(ct) as string != "en_cours")
                throw new Pharma.Domain.Commun.RegleMetierException("Cet inventaire n’est plus en cours : rien n’est remis à zéro.");
        }
        long[] lignes;
        await using (var cmd = new NpgsqlCommand("""
            SELECT li.id FROM ligne_inventaire li JOIN lot l ON l.id = li.lot_id
            WHERE li.inventaire_id = $1 AND l.produit_id = $2 ORDER BY li.id FOR NO KEY UPDATE OF li   -- revue du 2026-12-16 : pas d'interblocage avec une vente (script 234)
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(inventaireId);
            cmd.Parameters.AddWithValue(produitId);
            var ids = new List<long>();
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) ids.Add(r.GetInt64(0));
            lignes = [.. ids];
        }
        // Comptes avant (par employé, tous les lots du produit), lignes comptées avant le script 230 comprises (compte de la ligne, dernier employé)
        var avant = new List<(long, int)>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT utilisateur_id, sum(compte)::int FROM (
                SELECT c.utilisateur_id, c.compte FROM ligne_inventaire_compte c WHERE c.ligne_id = ANY($1)
                UNION ALL
                SELECT li.compte_par, li.compte FROM ligne_inventaire li
                WHERE li.id = ANY($1) AND li.compte IS NOT NULL AND li.compte_par IS NOT NULL
                  AND NOT EXISTS (SELECT 1 FROM ligne_inventaire_compte c WHERE c.ligne_id = li.id)) x
            GROUP BY utilisateur_id ORDER BY utilisateur_id
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(lignes);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) avant.Add((r.GetInt64(0), r.GetInt32(1)));
        }
        await using (var cmd = new NpgsqlCommand("DELETE FROM ligne_inventaire_compte WHERE ligne_id = ANY($1)", cnx, tx))
        {
            cmd.Parameters.AddWithValue(lignes);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Mouvements pendant le comptage (script 234) : le recomptage part de l'étagère actuelle, la question n'a plus d'objet ; seuls restent
        // ceux aux boîtes toutes identifiées (boîtes scannées gardées comptées ci-dessous, réponse automatique)
        if (await MouvementsComptageSql.PresentAsync(cnx, tx, ct))
            await using (var cmd = new NpgsqlCommand(
                "DELETE FROM ligne_inventaire_mouvement m WHERE m.ligne_id = ANY($1) AND NOT (" + MouvementsComptageSql.Identifiees + ")", cnx, tx))
            {
                cmd.Parameters.AddWithValue(lignes);
                await cmd.ExecuteNonQueryAsync(ct);
            }
        // Boîtes identifiées déjà vues à cet inventaire sur ces lots : jamais rescannables ici, elles restent comptées (au nom de celui qui
        // repart de zéro) ; le reste de la ligne est à recompter
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO ligne_inventaire_compte (ligne_id, utilisateur_id, compte)
            SELECT li.id, $2, count(*)::int FROM ligne_inventaire li
            JOIN boite b ON b.lot_id = li.lot_id
            JOIN boite_evenement e ON e.boite_id = b.id AND e.type = 'inventaire' AND e.inventaire_id = li.inventaire_id
            WHERE li.id = ANY($1) GROUP BY li.id
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(lignes);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        int gardees;
        await using (var cmd = new NpgsqlCommand("""
            WITH t AS (SELECT li.id, (SELECT sum(c.compte)::int FROM ligne_inventaire_compte c WHERE c.ligne_id = li.id) AS total
                       FROM ligne_inventaire li WHERE li.id = ANY($1)),
                 m AS (UPDATE ligne_inventaire li
                       SET compte = t.total, statut = CASE WHEN t.total IS NULL THEN 'a_compter' ELSE 'compte' END,
                           compte_par = CASE WHEN t.total IS NULL THEN NULL ELSE $2 END,
                           compte_le = CASE WHEN t.total IS NULL THEN NULL ELSE now() END,
                           theorique = CASE WHEN t.total IS NULL THEN NULL ELSE (SELECT l.quantite_disponible FROM lot l WHERE l.id = li.lot_id) END
                       FROM t WHERE li.id = t.id RETURNING t.total)
            SELECT COALESCE(sum(total), 0)::int FROM m
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(lignes);
            cmd.Parameters.AddWithValue(utilisateurId);
            gardees = (int)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await tx.CommitAsync(ct);
        return new RemiseAZeroInventaire(avant, gardees);
    }

    public async Task<bool> NoterAideAsync(long campagneId, string rayon, long utilisateurId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            INSERT INTO campagne_rayon_employe (campagne_id, rayon, utilisateur_id, nature, par) VALUES ($1, $2, $3, 'aide', $3)
            ON CONFLICT (campagne_id, rayon, utilisateur_id) DO NOTHING
            """);
        cmd.Parameters.AddWithValue(campagneId);
        cmd.Parameters.AddWithValue(rayon);
        cmd.Parameters.AddWithValue(utilisateurId);
        return await cmd.ExecuteNonQueryAsync(ct) == 1;
    }

    public async Task AttribuerAsync(long campagneId, string rayon, long employeId, long par, CancellationToken ct = default)
    {
        // Un employé qui avait aidé sur ce rayon le reçoit : l'aide devient une attribution
        await using var cmd = db.CreateCommand("""
            INSERT INTO campagne_rayon_employe (campagne_id, rayon, utilisateur_id, nature, par) VALUES ($1, $2, $3, 'attribue', $4)
            ON CONFLICT (campagne_id, rayon, utilisateur_id) DO UPDATE SET nature = 'attribue', par = EXCLUDED.par, le = now()
            """);
        cmd.Parameters.AddWithValue(campagneId);
        cmd.Parameters.AddWithValue(rayon);
        cmd.Parameters.AddWithValue(employeId);
        cmd.Parameters.AddWithValue(par);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<bool> RetirerAsync(long campagneId, string rayon, long employeId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            DELETE FROM campagne_rayon_employe WHERE campagne_id = $1 AND rayon = $2 AND utilisateur_id = $3 AND nature = 'attribue'
            """);
        cmd.Parameters.AddWithValue(campagneId);
        cmd.Parameters.AddWithValue(rayon);
        cmd.Parameters.AddWithValue(employeId);
        return await cmd.ExecuteNonQueryAsync(ct) > 0;
    }

    public async Task<IReadOnlyList<RayonAttribue>> AttributionsAsync(long campagneId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT c.rayon, c.utilisateur_id, u.nom_complet FROM campagne_rayon_employe c JOIN utilisateur u ON u.id = c.utilisateur_id
            WHERE c.campagne_id = $1 AND c.nature = 'attribue'
            ORDER BY c.rayon, u.nom_complet
            """);
        cmd.Parameters.AddWithValue(campagneId);
        var liste = new List<RayonAttribue>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(new RayonAttribue(r.GetString(0), r.GetInt64(1), r.GetString(2)));
        return liste;
    }

    public async Task<IReadOnlyList<EmployeInventaire>> EmployesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT u.id, u.nom_complet FROM utilisateur u WHERE u.actif AND a_permission(u.id, 'stock.ajuster') ORDER BY u.nom_complet, u.id
            """);
        var liste = new List<EmployeInventaire>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) liste.Add(new EmployeInventaire(r.GetInt64(0), r.GetString(1)));
        return liste;
    }
}
