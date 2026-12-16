using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Commun;
using Pharma.Application.Stock;
using Pharma.Domain.Commun;
using Pharma.Domain.Stock;

namespace Pharma.Infrastructure.Lecture;

/// <summary>
/// Inventaire tournant. Un lot appartient au rayon de l'emplacement de vente de son produit
/// (à défaut, de sa réserve, sinon « (Sans emplacement) ») : on compte toutes ses boîtes, réserve comprise, pour éviter les faux écarts.
/// </summary>
public sealed class InventairesSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null) : IInventaires
{
    /// <summary>
    /// Lot déjà dans un inventaire en cours, ou dont un écart attend encore la validation du titulaire (ligne « a_valider » d'un inventaire
    /// terminé, revue) : jamais ajouté à un autre (sinon son écart serait ajusté deux fois).
    /// </summary>
    private static string DejaEnCours(string lot) =>
        $"SELECT 1 FROM ligne_inventaire x JOIN inventaire i ON i.id = x.inventaire_id WHERE x.lot_id = {lot} AND (i.statut = 'en_cours' OR x.statut = 'a_valider')";

    private const string LotsParRayon = """
        SELECT COALESCE(ev.rayon, er.rayon, '(Sans emplacement)') AS rayon, l.id AS lot_id, l.date_a_verifier
        FROM lot l
        JOIN produit p ON p.id = l.produit_id
        LEFT JOIN emplacement ev ON ev.id = p.emplacement_id
        LEFT JOIN emplacement er ON er.id = p.reserve_id
        WHERE (l.quantite_disponible > 0 OR l.unites_entamees > 0)
        """;

    public async Task<ParametresInventaire> ParametresAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT seuil_boites, seuil_montant FROM parametre_inventaire WHERE id = 1");
        await using var r = await cmd.ExecuteReaderAsync(ct);
        if (!await r.ReadAsync(ct)) throw new InvalidOperationException("Réglages d'inventaire absents : exécutez database/migration/officine/017_inventaire.sql.");
        return new ParametresInventaire(r.GetInt32(0), r.GetDecimal(1));
    }

    public async Task ModifierParametresAsync(ParametresInventaire p, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("UPDATE parametre_inventaire SET seuil_boites = $1, seuil_montant = $2 WHERE id = 1");
        cmd.Parameters.AddWithValue(p.SeuilBoites);
        cmd.Parameters.AddWithValue(p.SeuilMontant);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<RayonInventaire>> RayonsAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"""
            WITH lots AS ({LotsParRayon}),
                 -- Rayons des emplacements actifs, et de tout lot en stock (revue : un rayon dont les emplacements sont désactivés
                 -- mais qui porte encore des produits reste comptable, comme dans la campagne d'inventaire)
                 rayons AS (SELECT DISTINCT rayon FROM emplacement WHERE actif
                            UNION SELECT DISTINCT rayon FROM lots)
            SELECT r.rayon,
                   (SELECT max(i.termine_le) FROM inventaire i WHERE i.rayon = r.rayon AND i.statut = 'termine'),
                   (SELECT count(*) FROM lots WHERE lots.rayon = r.rayon)::int,
                   (SELECT count(*) FROM lots WHERE lots.rayon = r.rayon AND lots.date_a_verifier)::int,
                   (SELECT i.id FROM inventaire i WHERE i.rayon = r.rayon AND i.statut = 'en_cours')
            FROM rayons r
            ORDER BY r.rayon
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<RayonInventaire>();
        while (await r.ReadAsync(ct))
            liste.Add(new RayonInventaire(r.GetString(0), r.IsDBNull(1) ? null : r.GetDateTime(1), r.GetInt32(2), r.GetInt32(3),
                r.IsDBNull(4) ? null : r.GetInt64(4)));
        return liste;
    }

    /// <summary>
    /// Création d'inventaire (rayon, produit, produits sensibles) une à la fois, jusqu'à la fin de la transaction : la recherche des
    /// lots déjà pris par un inventaire en cours voit alors les lots de l'inventaire créé juste avant, et un lot n'entre jamais dans
    /// deux inventaires créés au même instant.
    /// </summary>
    private static async Task VerrouCreationAsync(NpgsqlConnection cnx, NpgsqlTransaction tx, CancellationToken ct)
    {
        await using var verrou = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext('inventaire_creation'))", cnx, tx);
        await verrou.ExecuteNonQueryAsync(ct);
    }

    public async Task<long> CreerAsync(string rayon, long utilisateurId, CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await VerrouCreationAsync(cnx, tx, ct);
        long id;
        // Pendant un inventaire complet, le rayon compté lui est rattaché
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO inventaire (rayon, commence_par, campagne_id)
            VALUES ($1, $2, (SELECT id FROM campagne_inventaire WHERE statut = 'en_cours')) RETURNING id
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(rayon);
            cmd.Parameters.AddWithValue(utilisateurId);
            id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await using (var cmd = new NpgsqlCommand($"""
            INSERT INTO ligne_inventaire (inventaire_id, lot_id)
            SELECT $1, lot_id FROM ({LotsParRayon}) lots WHERE lots.rayon = $2
              AND NOT EXISTS ({DejaEnCours("lots.lot_id")})
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(rayon);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task<long?> CreerProduitAsync(long produitId, long utilisateurId, CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await VerrouCreationAsync(cnx, tx, ct);
        // Un seul inventaire en cours par produit (verrou sur le produit pendant la création)
        await using (var cmd = new NpgsqlCommand("SELECT 1 FROM produit WHERE id = $1 FOR UPDATE", cnx, tx))
        {
            cmd.Parameters.AddWithValue(produitId);
            if (await cmd.ExecuteScalarAsync(ct) is null) return null;
        }
        await using (var cmd = new NpgsqlCommand("SELECT id FROM inventaire WHERE produit_id = $1 AND statut = 'en_cours'", cnx, tx))
        {
            cmd.Parameters.AddWithValue(produitId);
            if (await cmd.ExecuteScalarAsync(ct) is long enCours) return enCours;
        }
        long id;
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO inventaire (rayon, commence_par, produit_id)
            -- Libellé unique par produit (revue : deux produits de même nom commercial, dosages différents, se heurtaient à
            -- l'index ux_inventaire_en_cours avec un message trompeur)
            SELECT 'Produit : ' || concat_ws(' ', nom_commercial, dosage, forme) || ' (n° ' || id || ')', $2, id FROM produit WHERE id = $1
            RETURNING id
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(produitId);
            cmd.Parameters.AddWithValue(utilisateurId);
            id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        int lignes;
        await using (var cmd = new NpgsqlCommand($"""
            INSERT INTO ligne_inventaire (inventaire_id, lot_id)
            SELECT $1, l.id FROM lot l WHERE l.produit_id = $2 AND (l.quantite_disponible > 0 OR l.unites_entamees > 0) AND NOT EXISTS ({DejaEnCours("l.id")})
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(produitId);
            lignes = await cmd.ExecuteNonQueryAsync(ct);
        }
        if (lignes == 0) return null;   // rien à compter : la transaction est abandonnée
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task<InventaireDetail?> DetailAsync(long id, CancellationToken ct = default)
    {
        InventaireDetail? entete = null;
        await using (var cmd = db.CreateCommand("""
            SELECT i.id, i.rayon, i.statut, i.commence_le, u.nom_complet, i.termine_le, CASE WHEN c.statut = 'en_cours' THEN c.id END
            FROM inventaire i JOIN utilisateur u ON u.id = i.commence_par
            LEFT JOIN campagne_inventaire c ON c.id = i.campagne_id
            WHERE i.id = $1
            """))
        {
            cmd.Parameters.AddWithValue(id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return null;
            entete = new InventaireDetail(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetDateTime(3), r.GetString(4),
                r.IsDBNull(5) ? null : r.GetDateTime(5), [], r.IsDBNull(6) ? null : r.GetInt64(6));
        }

        // Compte de chaque employé (script 230), par ligne
        var comptes = new Dictionary<long, List<CompteEmploye>>();
        await using (var cmd = db.CreateCommand("""
            SELECT c.ligne_id, c.utilisateur_id, u.nom_complet, c.compte, c.compte_le
            FROM ligne_inventaire_compte c JOIN ligne_inventaire li ON li.id = c.ligne_id JOIN utilisateur u ON u.id = c.utilisateur_id
            WHERE li.inventaire_id = $1
            ORDER BY u.nom_complet, c.utilisateur_id
            """))
        {
            cmd.Parameters.AddWithValue(id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                if (!comptes.TryGetValue(r.GetInt64(0), out var l)) comptes[r.GetInt64(0)] = l = [];
                l.Add(new CompteEmploye(r.GetInt64(1), r.GetString(2), r.GetInt32(3), r.GetDateTime(4)));
            }
        }

        await using var lignes = db.CreateCommand("""
            SELECT li.id, l.id, p.nom_commercial, l.numero_lot, l.date_peremption, l.date_a_verifier,
                   concat_ws(' + réserve ', ev.code, er.code), COALESCE(vl.prix_unitaire, l.prix_achat_ht), li.compte, li.date_verifiee, li.statut,
                   li.theorique, li.ecart, li.valeur_ecart, p.id, rs.utilisateur_id, ur.nom_complet,
                   li.compte_unites, li.theorique_unites, l.unites_entamees, p.contenance
            FROM ligne_inventaire li
            JOIN lot l ON l.id = li.lot_id
            LEFT JOIN v_valeur_lot vl ON vl.lot_id = l.id
            JOIN produit p ON p.id = l.produit_id
            LEFT JOIN emplacement ev ON ev.id = p.emplacement_id
            LEFT JOIN emplacement er ON er.id = p.reserve_id
            LEFT JOIN inventaire_reservation rs ON rs.inventaire_id = li.inventaire_id AND rs.produit_id = p.id
            LEFT JOIN utilisateur ur ON ur.id = rs.utilisateur_id
            WHERE li.inventaire_id = $1
            ORDER BY l.date_a_verifier DESC, ev.code NULLS LAST, p.nom_commercial, l.date_peremption
            """);
        lignes.Parameters.AddWithValue(id);
        await using var rl = await lignes.ExecuteReaderAsync(ct);
        var liste = new List<LigneInventaire>();
        while (await rl.ReadAsync(ct))
            liste.Add(new LigneInventaire(rl.GetInt64(0), rl.GetInt64(1), rl.GetString(2), rl.GetString(3), rl.GetFieldValue<DateOnly>(4),
                rl.GetBoolean(5), rl.IsDBNull(6) || rl.GetString(6) == "" ? null : rl.GetString(6), rl.GetDecimal(7),
                rl.IsDBNull(8) ? null : rl.GetInt32(8), rl.IsDBNull(9) ? null : rl.GetFieldValue<DateOnly>(9), rl.GetString(10),
                rl.IsDBNull(11) ? null : rl.GetInt32(11), rl.IsDBNull(12) ? null : rl.GetInt32(12), rl.IsDBNull(13) ? null : rl.GetDecimal(13),
                rl.GetInt64(14), comptes.GetValueOrDefault(rl.GetInt64(0)) ?? [], rl.IsDBNull(15) ? null : rl.GetInt64(15), rl.IsDBNull(16) ? null : rl.GetString(16),
                rl.IsDBNull(17) ? null : rl.GetInt32(17), rl.IsDBNull(18) ? null : rl.GetInt32(18), rl.GetInt32(19), rl.IsDBNull(20) ? null : rl.GetInt32(20)));
        return entete with { Lignes = liste };
    }

    /// <summary>
    /// Ligne verrouillée jusqu'à la fin de la transaction (deux employés qui comptent la même ligne passent l'un après l'autre) ; une ligne
    /// comptée sans compte d'employé (comptée avant le script 230) reçoit d'abord le compte de son dernier employé, pour que la somme
    /// reste égale au compte de la ligne.
    /// </summary>
    private static async Task VerrouLigneAsync(NpgsqlConnection cnx, NpgsqlTransaction tx, long ligneId, CancellationToken ct)
    {
        // FOR NO KEY UPDATE (revue du 2026-12-16) : bloque un autre comptage de la ligne, mais pas la vente du lot, dont le déclencheur du
        // script 234 écrit ligne_inventaire_mouvement (clé étrangère : FOR KEY SHARE sur la ligne). Avec FOR UPDATE, la vente (lot puis ligne)
        // et le comptage (ligne puis lot) s'attendaient l'un l'autre : interblocage, l'un des deux annulé.
        await using (var verrou = new NpgsqlCommand("SELECT 1 FROM ligne_inventaire WHERE id = $1 FOR NO KEY UPDATE", cnx, tx))
        {
            verrou.Parameters.AddWithValue(ligneId);
            await verrou.ExecuteNonQueryAsync(ct);
        }
        await using var reprise = new NpgsqlCommand("""
            INSERT INTO ligne_inventaire_compte (ligne_id, utilisateur_id, compte, compte_le)
            SELECT li.id, li.compte_par, li.compte, COALESCE(li.compte_le, now()) FROM ligne_inventaire li
            WHERE li.id = $1 AND li.compte IS NOT NULL AND li.compte_par IS NOT NULL AND li.compte <= 100000
              AND NOT EXISTS (SELECT 1 FROM ligne_inventaire_compte c WHERE c.ligne_id = li.id)
            """, cnx, tx);
        reprise.Parameters.AddWithValue(ligneId);
        await reprise.ExecuteNonQueryAsync(ct);
    }

    /// <summary>Somme des comptes des employés de la ligne.</summary>
    private static async Task<long> TotalAsync(NpgsqlConnection cnx, NpgsqlTransaction tx, long ligneId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT COALESCE(sum(compte), 0)::bigint FROM ligne_inventaire_compte WHERE ligne_id = $1", cnx, tx);
        cmd.Parameters.AddWithValue(ligneId);
        return (long)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task EnregistrerComptageAsync(long ligneId, int compte, DateOnly? dateVerifiee, long utilisateurId, CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await ExigerEnCoursAsync(cnx, tx, ligneId, ct);
        await VerrouLigneAsync(cnx, tx, ligneId, ct);
        await VerrouLotAsync(cnx, tx, ligneId, ct);
        // Saisie à la main : remplace le compte de l'employé qui saisit, jamais celui d'un collègue (script 230)
        await using (var mien = new NpgsqlCommand("""
            INSERT INTO ligne_inventaire_compte (ligne_id, utilisateur_id, compte) VALUES ($1, $2, $3)
            ON CONFLICT (ligne_id, utilisateur_id) DO UPDATE SET compte = EXCLUDED.compte, compte_le = clock_timestamp()
            """, cnx, tx))
        {
            mien.Parameters.AddWithValue(ligneId);
            mien.Parameters.AddWithValue(utilisateurId);
            mien.Parameters.AddWithValue(compte);
            await mien.ExecuteNonQueryAsync(ct);
        }
        var total = await TotalAsync(cnx, tx, ligneId, ct);
        if (total > RegleInventaire.QuantiteMax) throw new RegleMetierException($"Quantité comptée entre 0 et {RegleInventaire.QuantiteMax} (total des employés).");
        await using var cmd = new NpgsqlCommand("""
            UPDATE ligne_inventaire li
            SET compte = $2, theorique = l.quantite_disponible, date_verifiee = COALESCE($3, li.date_verifiee),
                compte_par = $4, compte_le = clock_timestamp(), statut = 'compte'
            FROM lot l
            WHERE li.id = $1 AND l.id = li.lot_id
            """, cnx, tx);
        cmd.Parameters.AddWithValue(ligneId);
        cmd.Parameters.AddWithValue((int)total);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)dateVerifiee ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.AddWithValue(utilisateurId);
        if (await cmd.ExecuteNonQueryAsync(ct) == 0)
            throw new RegleMetierException("Cet inventaire n’est plus en cours : le comptage n’est pas enregistré.");
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Vente au détail (script 257) : unités comptées dans les boîtes ouvertes du lot ; les unités entamées du lot sont relues au même
    /// instant, sous le même verrou que le comptage des boîtes.
    /// </summary>
    public async Task EnregistrerUnitesAsync(long ligneId, int? unites, long utilisateurId, CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await ExigerEnCoursAsync(cnx, tx, ligneId, ct);
        await VerrouLotAsync(cnx, tx, ligneId, ct);
        // Jamais écrasé (relecture du 2026-12-16) : un comptage déjà saisi est d'abord effacé (null), même entre deux postes
        await using var cmd = new NpgsqlCommand("""
            UPDATE ligne_inventaire li SET compte_unites = $2, theorique_unites = CASE WHEN $2 IS NULL THEN NULL ELSE l.unites_entamees END
            FROM lot l WHERE li.id = $1 AND l.id = li.lot_id AND ($2 IS NULL OR li.compte_unites IS NULL)
            RETURNING 1
            """, cnx, tx);
        cmd.Parameters.AddWithValue(ligneId);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)unites ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Integer });
        if (await cmd.ExecuteScalarAsync(ct) is null)
        {
            await using var deja = new NpgsqlCommand("SELECT compte_unites FROM ligne_inventaire WHERE id = $1", cnx, tx);
            deja.Parameters.AddWithValue(ligneId);
            throw await deja.ExecuteScalarAsync(ct) is int n
                ? new RegleMetierException(RegleInventaire.MessageUnitesDejaComptees(n), RegleInventaire.ChampUnites)
                : new RegleMetierException("Cet inventaire n’est plus en cours : le comptage n’est pas enregistré.");
        }
        await tx.CommitAsync(ct);
    }

    /// <summary>
    /// Verrouille le lot de la ligne (FOR SHARE) avant de relire son stock et de dater le compte (relecture du 2026-12-11) : une vente
    /// en cours sur ce lot est attendue, le stock relu la contient et son mouvement (daté sous le même verrou par le déclencheur du
    /// script 234) précède le compte ; une vente qui arrive après attend la fin du comptage et sera datée après le compte.
    /// Ainsi une vente n'est jamais à la fois dans le stock relu et dans les questions. Heures : clock_timestamp (heure réelle).
    /// </summary>
    private static async Task VerrouLotAsync(NpgsqlConnection cnx, NpgsqlTransaction tx, long ligneId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("SELECT 1 FROM lot l JOIN ligne_inventaire li ON li.lot_id = l.id WHERE li.id = $1 FOR SHARE OF l", cnx, tx);
        cmd.Parameters.AddWithValue(ligneId);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Verrouille l'inventaire de la ligne (FOR SHARE : les comptages se font en parallèle, la clôture, qui le prend FOR UPDATE, les attend)
    /// et refuse si l'inventaire n'est plus en cours.
    /// </summary>
    private static async Task ExigerEnCoursAsync(NpgsqlConnection cnx, NpgsqlTransaction tx, long ligneId, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT i.statut FROM ligne_inventaire li JOIN inventaire i ON i.id = li.inventaire_id WHERE li.id = $1 FOR SHARE OF i
            """, cnx, tx);
        cmd.Parameters.AddWithValue(ligneId);
        var statut = await cmd.ExecuteScalarAsync(ct) as string ?? throw new RegleMetierException("Ligne d’inventaire introuvable.");
        if (statut != "en_cours") throw new RegleMetierException("Cet inventaire n’est plus en cours : le comptage n’est pas enregistré.");
    }

    public async Task<int?> AjouterBoiteAsync(long ligneId, int compteMax, long utilisateurId, long? boiteId = null, CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        await ExigerEnCoursAsync(cnx, tx, ligneId, ct);
        // Boîte identifiée : vue à cet inventaire (boîtes fantômes), une seule fois (index ux_boite_vue_inventaire)
        if (boiteId is { } b)
        {
            await using var vue = new NpgsqlCommand("""
                INSERT INTO boite_evenement (boite_id, type, utilisateur_id, inventaire_id, commentaire)
                SELECT $1, 'inventaire', $2, li.inventaire_id, 'Vue à l''inventaire' FROM ligne_inventaire li WHERE li.id = $3
                ON CONFLICT DO NOTHING
                """, cnx, tx);
            vue.Parameters.AddWithValue(b);
            vue.Parameters.AddWithValue(utilisateurId);
            vue.Parameters.AddWithValue(ligneId);
            if (await vue.ExecuteNonQueryAsync(ct) == 0)
                throw new RegleMetierException("Cette boîte a déjà été comptée dans cet inventaire : passez à la suivante.");
        }
        // Ligne verrouillée : deux scans simultanés du même lot comptent deux boîtes, l'un après l'autre
        await VerrouLigneAsync(cnx, tx, ligneId, ct);
        await VerrouLotAsync(cnx, tx, ligneId, ct);
        if (await TotalAsync(cnx, tx, ligneId, ct) >= compteMax) return null;   // maximum atteint : la boîte n'est pas notée vue
        // Une boîte de plus au compte de l'employé qui scanne (script 230), puis la ligne reprend la somme des comptes
        await using (var mien = new NpgsqlCommand("""
            INSERT INTO ligne_inventaire_compte (ligne_id, utilisateur_id, compte) VALUES ($1, $2, 1)
            ON CONFLICT (ligne_id, utilisateur_id) DO UPDATE SET compte = ligne_inventaire_compte.compte + 1, compte_le = clock_timestamp()
            """, cnx, tx))
        {
            mien.Parameters.AddWithValue(ligneId);
            mien.Parameters.AddWithValue(utilisateurId);
            await mien.ExecuteNonQueryAsync(ct);
        }
        await using var cmd = new NpgsqlCommand("""
            UPDATE ligne_inventaire li
            SET compte = (SELECT sum(c.compte) FROM ligne_inventaire_compte c WHERE c.ligne_id = li.id), theorique = l.quantite_disponible,
                compte_par = $2, compte_le = clock_timestamp(), statut = 'compte'
            FROM lot l
            WHERE li.id = $1 AND l.id = li.lot_id
            RETURNING li.compte
            """, cnx, tx);
        cmd.Parameters.AddWithValue(ligneId);
        cmd.Parameters.AddWithValue(utilisateurId);
        if (await cmd.ExecuteScalarAsync(ct) is not int compte) return null;
        await tx.CommitAsync(ct);
        return compte;
    }

    public async Task<long?> BoiteParCodeAsync(string code, CancellationToken ct = default)
    {
        // Étiquette interne de la boîte, sinon n° de série du Data Matrix (GTIN, lot, série)
        await using (var cmd = db.CreateCommand("SELECT id FROM boite WHERE code_etiquette = $1"))
        {
            cmd.Parameters.AddWithValue(code);
            if (await cmd.ExecuteScalarAsync(ct) is long id) return id;
        }
        if (!Gs1DataMatrix.TryParse(code, out var dm) || dm?.NumeroSerie is null) return null;
        // Une boîte est unique par (GTIN, n° de série) : deux produits peuvent porter le même n° de série
        await using var serie = db.CreateCommand("SELECT id FROM boite WHERE gtin = $1 AND numero_serie = $2");
        serie.Parameters.AddWithValue(dm.Gtin);
        serie.Parameters.AddWithValue(dm.NumeroSerie);
        return await serie.ExecuteScalarAsync(ct) as long?;
    }

    public async Task<EtatSensibles> EtatSensiblesAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT (SELECT count(*) FROM produit WHERE sensible AND actif)::int,
                   (SELECT max(termine_le) FROM inventaire WHERE rayon = $1 AND statut = 'termine'),
                   (SELECT id FROM inventaire WHERE rayon = $1 AND statut = 'en_cours' ORDER BY id DESC LIMIT 1)
            """);
        cmd.Parameters.AddWithValue(CommencerInventaireSensibles.Rayon);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return new EtatSensibles(r.GetInt32(0), r.IsDBNull(1) ? null : r.GetDateTime(1), r.IsDBNull(2) ? null : r.GetInt64(2));
    }

    public async Task<long?> CreerSensiblesAsync(long utilisateurId, CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        // Un seul comptage « Produits sensibles » en cours, même lancé sur deux postes à la fois
        await using (var verrou = new NpgsqlCommand("SELECT pg_advisory_xact_lock(hashtext('inventaire_sensibles'))", cnx, tx))
            await verrou.ExecuteNonQueryAsync(ct);
        await VerrouCreationAsync(cnx, tx, ct);
        await using (var enCours = new NpgsqlCommand("SELECT id FROM inventaire WHERE rayon = $1 AND statut = 'en_cours' ORDER BY id DESC LIMIT 1", cnx, tx))
        {
            enCours.Parameters.AddWithValue(CommencerInventaireSensibles.Rayon);
            if (await enCours.ExecuteScalarAsync(ct) is long existant) return existant;
        }
        long id;
        await using (var cmd = new NpgsqlCommand("INSERT INTO inventaire (rayon, commence_par) VALUES ($1, $2) RETURNING id", cnx, tx))
        {
            cmd.Parameters.AddWithValue(CommencerInventaireSensibles.Rayon);
            cmd.Parameters.AddWithValue(utilisateurId);
            id = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        await using (var cmd = new NpgsqlCommand($"""
            INSERT INTO ligne_inventaire (inventaire_id, lot_id)
            SELECT $1, l.id FROM lot l JOIN produit p ON p.id = l.produit_id WHERE p.sensible AND p.actif AND (l.quantite_disponible > 0 OR l.unites_entamees > 0)
              AND NOT EXISTS ({DejaEnCours("l.id")})
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            if (await cmd.ExecuteNonQueryAsync(ct) == 0) return null;   // rien à compter : la transaction est abandonnée
        }
        await tx.CommitAsync(ct);
        return id;
    }

    public async Task<long?> LotParCodeAsync(string code, CancellationToken ct = default)
    {
        // Étiquette interne de boîte ou code interne du lot
        await using (var cmd = db.CreateCommand("SELECT lot_id FROM rechercher_par_code($1) WHERE source <> 'code_fabricant' LIMIT 1"))
        {
            cmd.Parameters.AddWithValue(code);
            if (await cmd.ExecuteScalarAsync(ct) is long lot) return lot;
        }
        if (!Gs1DataMatrix.TryParse(code, out var dm) || dm is null) return null;
        // Boîte identifiée par son n° de série (GTIN + série, regles-metier « lot de la boîte ») : son lot, jamais celui qui a le plus
        // de stock (revue : même n° de lot fabricant reçu de deux grossistes)
        if (dm.NumeroSerie is { } numeroSerie)
        {
            await using var boite = db.CreateCommand("SELECT lot_id, statut FROM boite WHERE gtin = $1 AND numero_serie = $2");
            boite.Parameters.AddWithValue(dm.Gtin);
            boite.Parameters.AddWithValue(numeroSerie);
            await using var r = await boite.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
            {
                // Boîte ouverte au détail (script 257, relecture du 2026-12-16) : ce n'est plus une boîte entière, ses unités se comptent à part
                if (r.GetString(1) == "entamee")
                    throw new RegleMetierException("Boîte ouverte au détail : ne la comptez pas comme une boîte ; ajoutez ses unités dans « + unités des boîtes ouvertes » de son lot.",
                        RegleInventaire.ChampUnites);
                if (r.GetString(1) != "en_stock")
                    throw new RegleMetierException("Cette boîte n’est pas en stock (vendue, rendue ou sortie) : mettez-la de côté et signalez-la.");
                return r.GetInt64(0);
            }
        }
        // Data Matrix sans boîte connue : GTIN, numéro de lot et péremption lue ; plusieurs lots possibles : saisie à la main
        if (dm.Lot is null) return null;
        await using var lotDm = db.CreateCommand("""
            SELECT l.id FROM lot l JOIN produit p ON p.id = l.produit_id
            WHERE (p.code_barre = $1 OR (length($1) = 14 AND left($1, 1) = '0' AND p.code_barre = substr($1, 2)))
              AND upper(l.numero_lot) = upper($2) AND ($3::date IS NULL OR l.date_peremption = $3)
            ORDER BY l.id LIMIT 2
            """);
        lotDm.Parameters.AddWithValue(dm.Gtin);
        lotDm.Parameters.AddWithValue(dm.Lot);
        lotDm.Parameters.Add(new NpgsqlParameter { Value = (object?)dm.Peremption ?? DBNull.Value, NpgsqlDbType = NpgsqlTypes.NpgsqlDbType.Date });
        var lots = new List<long>();
        await using (var r = await lotDm.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct)) lots.Add(r.GetInt64(0));
        return lots.Count == 1 ? lots[0] : null;
    }

    public async Task TerminerAsync(long id, IReadOnlyList<DecisionLigne> decisions, long utilisateurId, JournalDansTransaction? journal = null, CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        string rayon;
        await using (var cmd = new NpgsqlCommand("SELECT rayon FROM inventaire WHERE id = $1 AND statut = 'en_cours' FOR UPDATE", cnx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            rayon = await cmd.ExecuteScalarAsync(ct) as string ?? throw new RegleMetierException("Cet inventaire est déjà terminé.");
        }

        // Comptes relus sous le verrou : les écarts ont été calculés sur une lecture antérieure ; si un comptage a changé entre-temps, rien n'est ajusté.
        // FOR NO KEY UPDATE : une vente pendant la clôture (déclencheur du script 234) ne s'interbloque pas avec ce verrou (revue du 2026-12-16)
        var relus = new Dictionary<long, (int? Compte, int? Theorique, int? CompteUnites, int? TheoriqueUnites)>();
        await using (var cmd = new NpgsqlCommand(
            "SELECT id, compte, theorique, compte_unites, theorique_unites FROM ligne_inventaire WHERE inventaire_id = $1 FOR NO KEY UPDATE", cnx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
                relus[r.GetInt64(0)] = (r.IsDBNull(1) ? null : r.GetInt32(1), r.IsDBNull(2) ? null : r.GetInt32(2),
                    r.IsDBNull(3) ? null : r.GetInt32(3), r.IsDBNull(4) ? null : r.GetInt32(4));
        }
        // Unités des boîtes ouvertes (script 257) : un comptage d'unités changé pendant la clôture refuse aussi
        if (relus.Count != decisions.Count || decisions.Any(d => !relus.TryGetValue(d.LigneId, out var lu)
                || lu.Compte is null || (d.Compte is not null && (d.Compte != lu.Compte || d.Theorique != lu.Theorique))
                || d.CompteUnites != lu.CompteUnites || (d.CompteUnites is not null && d.TheoriqueUnites != lu.TheoriqueUnites)))
            throw new RegleMetierException("Un comptage a changé pendant la clôture : rouvrez l’inventaire et terminez-le à nouveau.");
        // Lots de l'inventaire verrouillés d'emblée, produits puis lots (id croissant), même ordre que la vente : pas d'interblocage avec un poste
        // qui vend pendant la clôture (revue du 2026-12-05)
        await using (var cmd = new NpgsqlCommand("""
            SELECT p.id FROM produit p WHERE p.id IN (SELECT l.produit_id FROM lot l JOIN ligne_inventaire li ON li.lot_id = l.id WHERE li.inventaire_id = $1)
            ORDER BY p.id FOR UPDATE OF p
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await using (var cmd = new NpgsqlCommand("SELECT id FROM lot WHERE id IN (SELECT lot_id FROM ligne_inventaire WHERE inventaire_id = $1) ORDER BY id FOR UPDATE", cnx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Mouvements pendant le comptage (script 234), relus sous les verrous de l'inventaire et des lots (plus aucun mouvement possible) :
        // refus s'il reste une question sans réponse ou si une correction a changé depuis le calcul des écarts (relecture du 2026-12-11) ;
        // puis réponses automatiques (boîtes toutes identifiées) figées
        await MouvementsComptageSql.VerifierSousVerrouAsync(cnx, tx, id,
            decisions.ToDictionary(d => d.LigneId, d => d.Ecart - (relus[d.LigneId].Compte!.Value - (relus[d.LigneId].Theorique ?? 0))), ct);
        await MouvementsComptageSql.FigerAutomatiquesAsync(cnx, tx, id, ct);

        foreach (var d in decisions)
        {
            var statut = d.Decision switch { DecisionEcart.Conforme => "conforme", DecisionEcart.Ajuste => "ajuste", _ => "a_valider" };
            await using (var cmd = new NpgsqlCommand(
                "UPDATE ligne_inventaire SET ecart = $2, valeur_ecart = $3, statut = $4, ecart_unites = $5, valeur_ecart_unites = $6 WHERE id = $1", cnx, tx))
            {
                cmd.Parameters.AddWithValue(d.LigneId);
                cmd.Parameters.AddWithValue(d.Ecart);
                cmd.Parameters.AddWithValue(d.ValeurEcart);
                cmd.Parameters.AddWithValue(statut);
                cmd.Parameters.Add(new NpgsqlParameter { Value = d.CompteUnites is null ? DBNull.Value : d.EcartUnites, NpgsqlDbType = NpgsqlDbType.Integer });
                cmd.Parameters.Add(new NpgsqlParameter { Value = d.CompteUnites is null ? DBNull.Value : d.ValeurEcartUnites, NpgsqlDbType = NpgsqlDbType.Numeric });
                await cmd.ExecuteNonQueryAsync(ct);
            }
            if (d.Decision == DecisionEcart.Ajuste)
            {
                await Ajuster(cnx, tx, d.LigneId, d.Ecart, $"Inventaire n° {id} (rayon {rayon})", utilisateurId, ct);
                await AjusterUnites(cnx, tx, d.LigneId, d.EcartUnites, $"Inventaire n° {id} (rayon {rayon})", utilisateurId, ct);
            }
        }

        // Dates confirmées pendant le comptage : le lot n'est plus « date à vérifier » (un lot dont la date a été corrigée entre-temps n'est pas touché)
        await using (var cmd = new NpgsqlCommand("""
            UPDATE lot l SET date_peremption = li.date_verifiee, date_a_verifier = false
            FROM ligne_inventaire li WHERE li.inventaire_id = $1 AND li.lot_id = l.id AND li.date_verifiee IS NOT NULL AND l.date_a_verifier
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await using (var cmd = new NpgsqlCommand(
            "UPDATE inventaire SET statut = 'termine', termine_le = now(), termine_par = $2 WHERE id = $1", cnx, tx))
        {
            cmd.Parameters.AddWithValue(id);
            cmd.Parameters.AddWithValue(utilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        if (journal is not null)
            await Securite.JournalSql.EcrireAsync(cnx, tx, utilisateurId, journal.Action, journal.TableCible, journal.EnregistrementId, journal.Details,
                journal.PermissionCode, ct, autorisation?.AutoriseParId);
        await tx.CommitAsync(ct);
    }

    /// <summary>Ajoute l'écart au stock ACTUEL du lot (des ventes ont pu avoir lieu depuis le comptage) et trace le mouvement.</summary>
    private static async Task Ajuster(NpgsqlConnection cnx, NpgsqlTransaction tx, long ligneId, int ecart, string reference, long utilisateurId, CancellationToken ct)
    {
        // 1. Stock actuel, ligne verrouillée jusqu'à la fin de la transaction
        long lotId;
        int avant;
        await using (var lire = new NpgsqlCommand("""
            SELECT l.id, l.quantite_disponible FROM lot l JOIN ligne_inventaire li ON li.lot_id = l.id
            WHERE li.id = $1 FOR UPDATE OF l
            """, cnx, tx))
        {
            lire.Parameters.AddWithValue(ligneId);
            await using var r = await lire.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) return;
            (lotId, avant) = (r.GetInt64(0), r.GetInt32(1));
        }
        var apres = Math.Max(0, avant + ecart);
        if (apres == avant) return;

        // 2. Nouveau stock, 3. mouvement tracé avec l'écart réellement appliqué
        await using (var maj = new NpgsqlCommand("UPDATE lot SET quantite_disponible = $2 WHERE id = $1", cnx, tx))
        {
            maj.Parameters.AddWithValue(lotId);
            maj.Parameters.AddWithValue(apres);
            await maj.ExecuteNonQueryAsync(ct);
        }
        await using var mvt = new NpgsqlCommand("""
            INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id) VALUES ($1, 'ajustement_inventaire', $2, $3, $4)
            """, cnx, tx);
        mvt.Parameters.AddWithValue(lotId);
        mvt.Parameters.AddWithValue(apres - avant);
        mvt.Parameters.AddWithValue(reference);
        mvt.Parameters.AddWithValue(utilisateurId);
        await mvt.ExecuteNonQueryAsync(ct);
    }

    /// <summary>
    /// Écart en unités des boîtes ouvertes (script 257), appliqué aux unités entamées ACTUELLES du lot : en moins, retirées des boîtes
    /// sans identité puis des boîtes identifiées ouvertes (une boîte vidée passe « manquante ») ; en plus, ajoutées aux boîtes ouvertes
    /// sans identité. Mouvement d'unités « inventaire ».
    /// </summary>
    private static async Task AjusterUnites(NpgsqlConnection cnx, NpgsqlTransaction tx, long ligneId, int ecart, string reference, long utilisateurId,
        CancellationToken ct)
    {
        if (ecart == 0) return;
        long lotId;
        await using (var cmd = new NpgsqlCommand("SELECT lot_id FROM ligne_inventaire WHERE id = $1", cnx, tx))
        {
            cmd.Parameters.AddWithValue(ligneId);
            lotId = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }
        if (ecart < 0)
            await Caisse.VenteDetailSql.RetirerAsync(cnx, tx, lotId, -ecart, "inventaire", "manquante", "inventaire", reference, utilisateurId, ct,
                auPlusLeStock: true);
        else
            await Caisse.VenteDetailSql.AjouterAsync(cnx, tx, lotId, ecart, "inventaire", reference, utilisateurId, ct);
    }

    public async Task AnnulerAsync(long id, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("UPDATE inventaire SET statut = 'annule', termine_le = now() WHERE id = $1 AND statut = 'en_cours'");
        cmd.Parameters.AddWithValue(id);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    public async Task<IReadOnlyList<EcartAValider>> EcartsAValiderAsync(CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT li.id, i.id, i.rayon, p.nom_commercial, l.numero_lot, li.theorique, li.compte, li.ecart, li.valeur_ecart,
                   u.nom_complet, li.compte_le, i.campagne_id, li.ecart_unites, li.valeur_ecart_unites
            FROM ligne_inventaire li
            JOIN inventaire i ON i.id = li.inventaire_id
            JOIN lot l ON l.id = li.lot_id
            JOIN produit p ON p.id = l.produit_id
            JOIN utilisateur u ON u.id = li.compte_par
            WHERE li.statut = 'a_valider'
            ORDER BY abs(li.valeur_ecart + COALESCE(li.valeur_ecart_unites, 0)) DESC
            """);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        var liste = new List<EcartAValider>();
        while (await r.ReadAsync(ct))
            liste.Add(new EcartAValider(r.GetInt64(0), r.GetInt64(1), r.GetString(2), r.GetString(3), r.GetString(4), r.GetInt32(5),
                r.GetInt32(6), r.GetInt32(7), r.GetDecimal(8), r.GetString(9), r.GetDateTime(10), r.IsDBNull(11) ? null : r.GetInt64(11),
                r.IsDBNull(12) ? null : r.GetInt32(12), r.IsDBNull(13) ? null : r.GetDecimal(13)));
        return liste;
    }

    public async Task DeciderAsync(long ligneId, bool valider, long utilisateurId, CancellationToken ct = default)
    {
        await using var cnx = await db.OpenConnectionAsync(ct);
        await using var tx = await cnx.BeginTransactionAsync(ct);
        int ecart, ecartUnites;
        long inventaireId;
        await using (var cmd = new NpgsqlCommand("""
            UPDATE ligne_inventaire SET statut = $2, decide_par = $3, decide_le = now()
            WHERE id = $1 AND statut = 'a_valider' RETURNING ecart, inventaire_id, COALESCE(ecart_unites, 0)
            """, cnx, tx))
        {
            cmd.Parameters.AddWithValue(ligneId);
            cmd.Parameters.AddWithValue(valider ? "valide" : "refuse");
            cmd.Parameters.AddWithValue(utilisateurId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new RegleMetierException("Cet écart a déjà été traité.");
            (ecart, inventaireId, ecartUnites) = (r.GetInt32(0), r.GetInt64(1), r.GetInt32(2));
        }
        if (valider)
        {
            await Ajuster(cnx, tx, ligneId, ecart, $"Inventaire n° {inventaireId}, écart validé par le titulaire", utilisateurId, ct);
            await AjusterUnites(cnx, tx, ligneId, ecartUnites, $"Inventaire n° {inventaireId}, écart validé par le titulaire", utilisateurId, ct);
        }
        await tx.CommitAsync(ct);
    }

    public async Task<Pharma.Application.Commun.Page<InventaireResume>> HistoriquePageAsync(FiltreHistoriqueInventaire filtre, Pharma.Application.Commun.DemandePage page,
        CancellationToken ct = default)
    {
        // Une seule requête : le total (lignes groupées qui répondent aux filtres) vient de count(*) OVER ()
        await using var cmd = db.CreateCommand($"""
            SELECT i.id, i.rayon, i.statut, i.commence_le, u.nom_complet, i.termine_le,
                   count(li.id)::int,
                   count(li.id) FILTER (WHERE li.ecart <> 0)::int,
                   count(li.id) FILTER (WHERE li.statut = 'a_valider')::int,
                   COALESCE(sum(li.valeur_ecart), 0),
                   {PaginationSql.Total}
            FROM inventaire i JOIN utilisateur u ON u.id = i.commence_par
            LEFT JOIN ligne_inventaire li ON li.inventaire_id = i.id
            WHERE ($1::text IS NULL OR i.rayon = $1) AND ($2::text IS NULL OR i.statut = $2)
              AND ($3::date IS NULL OR i.commence_le >= $3::date) AND ($4::date IS NULL OR i.commence_le < $4::date + 1)
            GROUP BY i.id, u.nom_complet
            ORDER BY i.commence_le DESC, i.id DESC {PaginationSql.Limite(5)}
            """);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Rayon ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Statut ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Du ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)filtre.Au ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
        PaginationSql.Parametres(cmd, page);
        return await PaginationSql.LireAsync(cmd, page, 10, r => new InventaireResume(r.GetInt64(0), r.GetString(1), r.GetString(2), r.GetDateTime(3),
            r.GetString(4), r.IsDBNull(5) ? null : r.GetDateTime(5), r.GetInt32(6), r.GetInt32(7), r.GetInt32(8), r.GetDecimal(9)), ct);
    }
}
