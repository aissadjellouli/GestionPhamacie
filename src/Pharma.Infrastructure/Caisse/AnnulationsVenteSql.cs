using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Caisse;
using Pharma.Domain.Commun;

namespace Pharma.Infrastructure.Caisse;

/// <summary>Annulation d'une vente (027_annulation_vente.sql) : tout en une transaction.</summary>
public sealed class AnnulationsVenteSql(NpgsqlDataSource db) : IAnnulationsVente, IVentesParBoite
{
    private const string Select = $"""
        SELECT v.id, v.numero, v.date_vente, u.nom_complet, NULLIF(trim(concat_ws(' ', pa.nom, pa.prenom)), ''),
               v.montant_total, v.part_patient, v.part_organisme,
               (SELECT p.mode FROM paiement p WHERE p.vente_id = v.id AND p.mode <> 'avoir' ORDER BY p.id LIMIT 1),
               v.statut, COALESCE(s.fermee_le IS NULL, false),
            v.bordereau_id IS NOT NULL OR EXISTS (SELECT 1 FROM bordereau_vente bv JOIN bordereau bb ON bb.id = bv.bordereau_id
                                                  WHERE bv.vente_id = v.id AND bb.statut <> 'preparation'),
               -- Déjà rendu par des retours (argent ou dette diminuée) sur la part du patient, part de la régularisation rendue exclue
               -- (script 158), dette actuelle du patient, facture en vigueur
               {DejaRenduPartPatient},
               COALESCE(pa.solde_credit, 0),
               (SELECT fc.numero FROM facture_client_ligne fl JOIN facture_client fc ON fc.id = fl.facture_id
                WHERE fl.vente_id = v.id AND fc.type = 'facture' AND fc.statut IN ('emise', 'rejetee') ORDER BY fc.id LIMIT 1),
               v.utilisateur_id, v.patient_id,
               -- Vente à crédit : remboursements réellement versés (ni correction ni abandon de dette) imputés à cette vente, les plus
               -- anciennes dettes d'abord (ouverture et reprise, puis ventes à crédit nettes de leurs retours et annulations)
               {PayeSurVenteSql},
               -- « Remis à » / « Pour » (script 091)
               {RemiseVenteSql.RemisA}, {RemiseVenteSql.Pour},
               -- Régularisation de part organisme active (097, 098) ; à la charge du patient : part déjà payée, la part à crédit de la
               -- vente étant réputée payée d'abord (v_vente_credit : crédit accordé de la vente = part à crédit + régularisation)
               -- Script 158 : la part déjà rendue par des retours (boîtes rendues) n'est plus due ; la part payée porte sur ce qui reste
               g.id, g.sort, g.montant_patient,
               CASE WHEN g.sort = 'charge_patient' THEN COALESCE((
                   SELECT LEAST(g.montant_patient - rr.rendu, GREATEST(0, vc.regle - (vc.montant - (g.montant_patient - rr.rendu))))
                   FROM v_vente_credit vc WHERE vc.vente_id = v.id), 0) ELSE 0 END,
               -- Part payée par l'avoir du patient (script 106)
               (SELECT COALESCE(SUM(p.montant), 0) FROM paiement p WHERE p.vente_id = v.id AND p.mode = 'avoir'),
               -- Part déjà recréditée en avoir par des retours (script 109)
               (SELECT COALESCE(SUM(rc.montant_rembourse), 0) FROM retour_client rc WHERE rc.vente_id = v.id AND rc.mode = 'avoir'),
               -- Portée sur un bordereau déposé (sorti de « préparation ») : ni annulation ni retour avec part organisme (script 155)
               EXISTS (SELECT 1 FROM bordereau_vente bv JOIN bordereau bb ON bb.id = bv.bordereau_id
                       WHERE bv.vente_id = v.id AND bb.statut <> 'preparation'),
               -- Part de la régularisation à la charge du patient déjà rendue par des retours (script 158) ; « rendu au patient » : part déjà
               -- retenue par des retours (script 159)
               CASE WHEN g.sort = 'avoir_patient' THEN {AvoirRetenu} ELSE rr.rendu END,
               -- Vente non annulable (instance reprise, reste d'ordonnance), raison affichée au poste (lot 3b)
               {MarqueNonAnnulable},
               -- Script 259 : somme remise en espèces et part payée en espèces (rendu = différence)
               pe.montant_recu, pe.montant,
               -- Script 258 : chèque de la vente revenu impayé (annulée comme une vente à crédit)
               EXISTS (SELECT 1 FROM cheque_impaye ci JOIN paiement pc ON pc.id = ci.paiement_id WHERE pc.vente_id = v.id)
        FROM vente v
        LEFT JOIN LATERAL (SELECT p.montant_recu, p.montant FROM paiement p
                           WHERE p.vente_id = v.id AND p.mode = 'especes' AND p.montant_recu IS NOT NULL ORDER BY p.id LIMIT 1) pe ON true
        JOIN utilisateur u ON u.id = v.utilisateur_id
        LEFT JOIN patient pa ON pa.id = v.patient_id
        LEFT JOIN session_caisse s ON s.id = v.session_caisse_id
        LEFT JOIN regularisation_part_organisme g ON g.vente_id = v.id AND g.statut = 'active'
        CROSS JOIN LATERAL (SELECT {RegularisationRendue} AS rendu) rr
        """;

    /// <summary>Remplacé par <see cref="NonAnnulableSql"/> selon les tables présentes (scripts 229 et 231).</summary>
    private const string MarqueNonAnnulable = "/*non_annulable*/ NULL::text";

    /// <summary>
    /// Raison pour laquelle la vente v ne s'annule pas (instance d'ordonnance reprise, reste d'ordonnance) ; NULL sinon. Correction du
    /// 2026-12-11 : chaque partie n'est lue que si son script est passé (229 : vente_instance ; 231 : reste_ordonnance et
    /// reste_ordonnance_delivrance), sinon la requête échouait sur une base pas encore à jour (API livrée avant les scripts), comme
    /// RetoursClientSql.RestesLiesAsync. Le script 233 (ancienne ordonnance) n'est pas lu ici.
    /// </summary>
    internal static string NonAnnulableSql(bool instances, bool restes)
    {
        var instance = instances
            ? "(SELECT 'Cette vente a repris l’instance d’ordonnance ' || vi.numero FROM vente_instance vi WHERE vi.vente_id = v.id LIMIT 1)"
            : "NULL::text";
        var reste = restes
            ? """
              CASE WHEN EXISTS (SELECT 1 FROM reste_ordonnance ro WHERE ro.vente_id = v.id)
                     OR EXISTS (SELECT 1 FROM reste_ordonnance_delivrance rd WHERE rd.vente_id = v.id)
                   THEN 'Cette vente a gardé ou délivré un reste d’ordonnance' END
              """
            : "NULL::text";
        return $"COALESCE({instance}, {reste})";
    }

    /// <summary>Tables des scripts 229 et 231 présentes : la raison de non-annulation est lue ; sinon NULL.</summary>
    private static async Task<string> NonAnnulableAsync(NpgsqlConnection cx, NpgsqlTransaction? tx, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand("""
            SELECT to_regclass('public.vente_instance') IS NOT NULL,
                   to_regclass('public.reste_ordonnance') IS NOT NULL AND to_regclass('public.reste_ordonnance_delivrance') IS NOT NULL
            """, cx, tx);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        await r.ReadAsync(ct);
        return NonAnnulableSql(r.GetBoolean(0), r.GetBoolean(1));
    }

    /// <summary>Requête de lecture des ventes, raison de non-annulation selon les scripts passés.</summary>
    private async Task<string> SelectAsync(CancellationToken ct)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        return Select.Replace(MarqueNonAnnulable, await NonAnnulableAsync(cx, null, ct), StringComparison.Ordinal);
    }

    /// <summary>
    /// Vente à crédit : remboursements réellement versés (ni correction ni abandon de dette) imputés à la vente v, les plus anciennes dettes
    /// d'abord (ouverture et reprise, puis ventes à crédit nettes de leurs retours et annulations).
    /// Script 258 : la dette d'un chèque de vente revenu impayé (mouvement « cheque_impaye » rattaché à la vente) est une dette de cette vente ;
    /// un chèque de règlement de dette revenu impayé (mouvement sans vente) n'a jamais été versé : il est retiré des remboursements.
    /// </summary>
    internal const string PayeSurVenteSql = """
        COALESCE((
            WITH m AS (SELECT * FROM credit_mouvement WHERE patient_id = v.patient_id),
            dettes AS (
                SELECT 0 AS rang, min(cree_le) AS le, NULL::bigint AS vente_id, sum(montant) AS net FROM m WHERE type IN ('ouverture', 'reprise')
                UNION ALL
                SELECT 1, min(cree_le), vente_id, sum(montant) FROM m
                WHERE vente_id IS NOT NULL AND type IN ('vente_credit', 'retour', 'annulation', 'cheque_impaye') GROUP BY vente_id),
            cumul AS (SELECT vente_id, GREATEST(net, 0) AS net,
                             COALESCE(sum(GREATEST(net, 0)) OVER (ORDER BY rang, le, vente_id ROWS BETWEEN UNBOUNDED PRECEDING AND 1 PRECEDING), 0) AS avant
                      FROM dettes WHERE net IS NOT NULL)
            SELECT LEAST(GREATEST((SELECT COALESCE(-sum(montant), 0) FROM m WHERE type = 'remboursement')
                                  - (SELECT COALESCE(sum(montant), 0) FROM m WHERE type = 'cheque_impaye' AND vente_id IS NULL) - c.avant, 0), c.net)
            FROM cumul c WHERE c.vente_id = v.id), 0)
        """;

    /// <summary>Part de la régularisation à la charge du patient rendue par les retours de la vente v (script 158).</summary>
    internal const string RegularisationRendue = """
        (SELECT COALESCE(SUM(rl.montant_regularisation), 0) FROM retour_client_ligne rl JOIN ligne_vente lr ON lr.id = rl.ligne_vente_id
         WHERE lr.vente_id = v.id)
        """;

    /// <summary>Part de la régularisation « rendu au patient » retenue par les retours de la vente v (script 159).</summary>
    internal const string AvoirRetenu = """
        (SELECT COALESCE(SUM(rl.montant_avoir_retenu), 0) FROM retour_client_ligne rl JOIN ligne_vente lr ON lr.id = rl.ligne_vente_id
         WHERE lr.vente_id = v.id)
        """;

    /// <summary>
    /// Déjà rendu par les retours de la vente v sur la part du patient (argent, dette diminuée, avoir, imputation sur ses dettes) : la part
    /// de la régularisation rendue en est retirée (script 158), elle ne fait pas partie de ce que le patient a payé pour la vente ; la retenue
    /// couverte par le remboursement (script 159 : retenue moins la dette ajoutée) y est rajoutée : la part du patient des boîtes rendues
    /// est rendue en entier, la retenue n'en est qu'une compensation.
    /// </summary>
    internal const string DejaRenduPartPatient = $"""
        ((SELECT COALESCE(SUM(rc.montant_rembourse), 0) - COALESCE(SUM(rc.dette_avoir_retenu), 0) FROM retour_client rc WHERE rc.vente_id = v.id)
         - {RegularisationRendue} + {AvoirRetenu})
        """;

    public async Task<VenteAnnulable?> TrouverAsync(long? venteId, string? numero, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"{await SelectAsync(ct)} WHERE ($1::bigint IS NOT NULL AND v.id = $1) OR ($2::text IS NOT NULL AND v.numero = $2)");
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)venteId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)numero ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        return (await LireAsync(cmd, ct)).FirstOrDefault();
    }

    public async Task<IReadOnlyList<VenteAnnulable>> DernieresAsync(long sessionCaisseId, int limite, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand($"{await SelectAsync(ct)} WHERE v.session_caisse_id = $1 AND v.statut IN ('validee', 'annulee') ORDER BY v.id DESC LIMIT $2");
        cmd.Parameters.AddWithValue(sessionCaisseId);
        cmd.Parameters.AddWithValue(limite);
        return await LireAsync(cmd, ct);
    }

    public async Task<Pharma.Application.Commun.Page<VenteAnnulable>> VentesSessionAsync(long sessionCaisseId, Pharma.Application.Commun.DemandePage page,
        CancellationToken ct = default)
    {
        const string Ou = "WHERE v.session_caisse_id = $1 AND v.statut IN ('validee', 'annulee')";
        await using var cmd = db.CreateCommand($"{await SelectAsync(ct)} {Ou} ORDER BY v.id DESC LIMIT $2 OFFSET $3");
        cmd.Parameters.AddWithValue(sessionCaisseId);
        cmd.Parameters.AddWithValue(page.Taille);
        cmd.Parameters.AddWithValue(page.Decalage);
        var lignes = await LireAsync(cmd, ct);
        await using var compte = db.CreateCommand($"SELECT count(*) FROM vente v {Ou}");
        compte.Parameters.AddWithValue(sessionCaisseId);
        var total = Convert.ToInt32(await compte.ExecuteScalarAsync(ct));
        return new(lignes, total, page.Page, page.Taille);
    }

    public async Task<long?> VenteDeLaBoiteAsync(long boiteId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT l.vente_id FROM boite b JOIN ligne_vente l ON l.id = b.ligne_vente_id JOIN vente v ON v.id = l.vente_id
            WHERE b.id = $1 AND b.statut = 'vendue' AND v.statut = 'validee'
            """);
        cmd.Parameters.AddWithValue(boiteId);
        return await cmd.ExecuteScalarAsync(ct) is long id ? id : null;
    }

    public async Task<IReadOnlyList<VenteAnnulable>> ParProduitAsync(long produitId, long? lotId, string? numeroLot, DateOnly depuis, long? patientId,
        CancellationToken ct = default)
    {
        var select = await SelectAsync(ct);
        await using var cmd = db.CreateCommand($"""
            {select}
            WHERE v.statut = 'validee' AND v.date_vente >= $2::date
              AND (($5::bigint IS NULL AND v.patient_id IS NULL) OR v.patient_id = $5)
              AND EXISTS (SELECT 1 FROM ligne_vente l JOIN lot lo ON lo.id = l.lot_id
                          WHERE l.vente_id = v.id AND l.produit_id = $1
                            AND ($3::bigint IS NULL OR l.lot_id = $3) AND ($4::text IS NULL OR lo.numero_lot = $4)
                            AND l.quantite > COALESCE((SELECT SUM(r.quantite) FROM retour_client_ligne r WHERE r.ligne_vente_id = l.id), 0))
            ORDER BY v.date_vente DESC LIMIT 50
            """);
        cmd.Parameters.AddWithValue(produitId);
        cmd.Parameters.AddWithValue(depuis);
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)lotId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)numeroLot ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
        cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)patientId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        return await LireAsync(cmd, ct);
    }

    public async Task<bool> DejaRendueAsync(long boiteId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT type = 'retour_client' FROM boite_evenement
            WHERE boite_id = $1 AND type IN ('vente', 'retour_client') ORDER BY id DESC LIMIT 1
            """);
        cmd.Parameters.AddWithValue(boiteId);
        return await cmd.ExecuteScalarAsync(ct) is true;
    }

    public async Task<string?> NomProduitAsync(long produitId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT nom_commercial FROM produit WHERE id = $1");
        cmd.Parameters.AddWithValue(produitId);
        return await cmd.ExecuteScalarAsync(ct) as string;
    }

    private async Task<IReadOnlyList<VenteAnnulable>> LireAsync(NpgsqlCommand cmd, CancellationToken ct)
    {
        var ventes = new List<(long Id, VenteAnnulable V)>();
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                ventes.Add((r.GetInt64(0), new VenteAnnulable(r.GetInt64(0), r.GetString(1), r.GetDateTime(2), r.GetString(3),
                    r.IsDBNull(4) ? null : r.GetString(4), r.GetDecimal(5), r.GetDecimal(6), r.GetDecimal(7),
                    r.IsDBNull(8) ? null : r.GetString(8), r.GetString(9), r.GetBoolean(10), r.GetBoolean(11), [],
                    r.GetDecimal(12), r.GetDecimal(13), r.IsDBNull(14) ? null : r.GetString(14), r.GetInt64(15), r.IsDBNull(16) ? null : r.GetInt64(16), r.GetDecimal(17),
                    RemiseVente.Complement(r.IsDBNull(18) ? null : r.GetString(18), r.IsDBNull(19) ? null : r.GetString(19)),
                    r.IsDBNull(20) ? null : new RegularisationVente(r.GetInt64(20), r.GetString(21), r.GetDecimal(22), r.GetDecimal(23), r.GetDecimal(27)), r.GetDecimal(24), r.GetDecimal(25),
                    r.GetBoolean(26), r.IsDBNull(28) ? null : r.GetString(28),
                    r.IsDBNull(29) ? null : r.GetDecimal(29), r.IsDBNull(30) ? null : r.GetDecimal(30), r.GetBoolean(31))));
        if (ventes.Count == 0) return [];

        var lignes = new Dictionary<long, List<LigneVenteAnnulable>>();
        await using (var c = db.CreateCommand("""
            SELECT l.vente_id, COALESCE(p.nom_commercial, l.libelle), l.quantite, l.prix_unitaire * l.quantite, lo.numero_lot
            FROM ligne_vente l LEFT JOIN produit p ON p.id = l.produit_id LEFT JOIN lot lo ON lo.id = l.lot_id   -- prestation : sans lot
            WHERE l.vente_id = ANY($1) ORDER BY l.id
            """))
        {
            c.Parameters.AddWithValue(ventes.Select(v => v.Id).ToArray());
            await using var r = await c.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct))
            {
                if (!lignes.TryGetValue(r.GetInt64(0), out var l)) lignes[r.GetInt64(0)] = l = [];
                l.Add(new LigneVenteAnnulable(r.GetString(1), r.GetInt32(2), r.GetDecimal(3), r.IsDBNull(4) ? null : r.GetString(4)));
            }
        }
        return ventes.Select(v => v.V with { Lignes = lignes.GetValueOrDefault(v.Id) ?? [] }).ToList();
    }

    /// <summary>Quantité encore chez le patient par lot : vendue moins déjà rendue (retours clients).</summary>
    private const string RestantParLot = """
        SELECT l.lot_id, SUM(l.quantite - COALESCE((SELECT SUM(r.quantite) FROM retour_client_ligne r WHERE r.ligne_vente_id = l.id), 0))::int AS q
        FROM ligne_vente l WHERE l.vente_id = $1 AND l.lot_id IS NOT NULL   -- prestation (script 105) : aucun stock à remettre
          AND l.unites_par_boite IS NULL                                     -- vente au détail (script 256) : unités remises à part
        GROUP BY l.lot_id
        HAVING SUM(l.quantite - COALESCE((SELECT SUM(r.quantite) FROM retour_client_ligne r WHERE r.ligne_vente_id = l.id), 0)) > 0
        """;

    public async Task<int> AnnulationsSessionAsync(long sessionCaisseId, CancellationToken ct = default)
    {
        // Annulations faites depuis cette caisse (la vente annulée peut venir d'une caisse plus ancienne)
        await using var cmd = db.CreateCommand("SELECT count(*)::int FROM annulation_vente WHERE session_caisse_id = $1");
        cmd.Parameters.AddWithValue(sessionCaisseId);
        return (int)(await cmd.ExecuteScalarAsync(ct))!;
    }

    public async Task<MouvementTiroirEcrit?> AnnulerAsync(AnnulationAEcrire a, CancellationToken ct = default)
    {
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);

        // 1. La vente passe à « annulée » (une seule fois, même si deux postes annulent en même temps) ; sous le verrou de la ligne,
        //    elle n'est toujours sur aucun bordereau (rattachement fait entre la lecture et l'annulation : refus, script 155)
        // Vente qui a repris une instance d'ordonnance (script 229, lot 3b, décision du titulaire du 2026-12-11) ou qui a gardé ou délivré un
        // reste d'ordonnance (script 231) : jamais annulée, l'instance ou le reste ne se rouvre pas ; une erreur se corrige par un retour (avoir)
        await using (var cmd = new NpgsqlCommand($"SELECT {await NonAnnulableAsync(cx, tx, ct)} FROM vente v WHERE v.id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(a.VenteId);
            if (await cmd.ExecuteScalarAsync(ct) is string raison)
                throw new RegleMetierException($"{raison} : elle ne s’annule pas. Corrigez-la par un retour (avoir).");
        }
        string numero;
        long? patientId;
        await using (var cmd = new NpgsqlCommand("""
            UPDATE vente v SET statut = 'annulee' WHERE v.id = $1 AND v.statut = 'validee' AND v.bordereau_id IS NULL
              AND NOT EXISTS (SELECT 1 FROM bordereau_vente bv JOIN bordereau b ON b.id = bv.bordereau_id
                              WHERE bv.vente_id = v.id AND b.statut <> 'preparation')
            RETURNING v.numero, v.patient_id
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(a.VenteId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (!await r.ReadAsync(ct)) throw new RegleMetierException("Cette vente vient d’être annulée, n’est plus encaissée ou vient d’être portée sur un bordereau Chifa : rechargez-la.");
            (numero, patientId) = (r.GetString(0), r.IsDBNull(1) ? null : r.GetInt64(1));
        }
        // Vente verrouillée : un retour enregistré entre la lecture et l'annulation changerait le montant à rendre (double remboursement)
        if (a.DejaRenduLu is { } lu)
            await using (var cmd = new NpgsqlCommand($"SELECT {DejaRenduPartPatient} FROM vente v WHERE v.id = $1", cx, tx))
            {
                cmd.Parameters.AddWithValue(a.VenteId);
                if ((decimal)(await cmd.ExecuteScalarAsync(ct))! != lu)
                    throw new RegleMetierException("Un retour vient d’être enregistré sur cette vente : rechargez-la avant de l’annuler.");
            }
        await VerifierLectureAsync(cx, tx, a.VenteId, a.Lecture, ct);
        var reference = $"Annulation {numero}";

        // 2. Stock remis sur le même lot, sauf les boîtes déjà rendues par un retour client (déjà remises en stock ou détruites) ;
        //    le mouvement « retour_client » inscrit les psychotropes au registre (024)
        await using (var cmd = new NpgsqlCommand($"""
            SELECT l.id FROM lot l WHERE l.id IN (SELECT lot_id FROM ({RestantParLot}) verrou) ORDER BY l.id FOR UPDATE
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(a.VenteId);
            await using var verrous = await cmd.ExecuteReaderAsync(ct);
            while (await verrous.ReadAsync(ct)) { }
        }
        await using (var cmd = new NpgsqlCommand($"""
            WITH lignes AS ({RestantParLot}),
                 maj AS (UPDATE lot l SET quantite_disponible = l.quantite_disponible + lignes.q FROM lignes WHERE l.id = lignes.lot_id RETURNING l.id)
            SELECT count(*) FROM maj
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(a.VenteId);
            await cmd.ExecuteScalarAsync(ct);
        }
        await using (var cmd = new NpgsqlCommand($"""
            INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id)
            SELECT lot_id, 'retour_client', q, $2, $3 FROM ({RestantParLot}) lignes
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(a.VenteId);
            cmd.Parameters.AddWithValue(reference);
            cmd.Parameters.AddWithValue(a.UtilisateurId);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // 2 bis. Vente au détail (script 256) : unités non rendues par un retour, remises dans les boîtes ouvertes du lot
        var detail = new List<(long Ligne, long Lot, int Unites)>();
        await using (var cmd = new NpgsqlCommand("""
            SELECT l.id, l.lot_id, (l.quantite - COALESCE((SELECT SUM(r.quantite) FROM retour_client_ligne r WHERE r.ligne_vente_id = l.id), 0))::int
            FROM ligne_vente l WHERE l.vente_id = $1 AND l.unites_par_boite IS NOT NULL ORDER BY l.lot_id, l.id
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(a.VenteId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) detail.Add((r.GetInt64(0), r.GetInt64(1), r.GetInt32(2)));
        }
        foreach (var (ligne, lot, unites) in detail)
            await VenteDetailSql.RemettreAsync(cx, tx, lot, ligne, unites, "annulation_vente", reference, a.UtilisateurId, ct);

        // 3. Boîtes identifiées : retour inscrit à leur historique, puis remises en stock
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO boite_evenement (boite_id, type, ligne_vente_id, patient_id, utilisateur_id, commentaire)
            SELECT b.id, 'retour_client', b.ligne_vente_id, $3, $2, $4
            FROM boite b JOIN ligne_vente l ON l.id = b.ligne_vente_id WHERE l.vente_id = $1
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(a.VenteId);
            cmd.Parameters.AddWithValue(a.UtilisateurId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)patientId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            cmd.Parameters.AddWithValue($"{reference} : {a.Motif}");
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await using (var cmd = new NpgsqlCommand("""
            UPDATE boite b SET statut = 'en_stock', ligne_vente_id = NULL
            FROM ligne_vente l WHERE l.id = b.ligne_vente_id AND l.vente_id = $1
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(a.VenteId);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // 4. Dette diminuée (vente à crédit, ou remboursement retiré de la dette au choix du caissier) ; si elle a bougé entre-temps, on refuse
        if (a.ReductionDette > 0 && (a.PatientDetteId ?? patientId) is { } patient)
        {
            // Vente payée dont l'argent à rendre est déduit des dettes (accord du client) : c'est un règlement de ses dettes, écrit comme
            // « Encaisser une dette » (mouvement « remboursement », imputé sur les ventes à crédit les plus anciennes), comme le retour ;
            // sinon le règlement serait perdu pour « déjà payé » des ventes à crédit (revue). Vente à crédit : dette de la vente annulée.
            var restes = new List<(long, decimal)>();
            if (a.AccordClient)
            {
                await using var lire = new NpgsqlCommand(
                    "SELECT vente_id, reste FROM v_vente_credit WHERE patient_id = $1 AND reste > 0 ORDER BY date_vente, vente_id", cx, tx);
                lire.Parameters.AddWithValue(patient);
                await using var r = await lire.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) restes.Add((r.GetInt64(0), r.GetDecimal(1)));
            }
            if (a.AccordClient)
                await ReleveCredit.ContexteAsync(cx, tx, ReleveCredit.Remboursement, null, a.UtilisateurId, a.Poste,
                    $"Encaissement de dette ({reference}, sans argent : déduit du remboursement avec l’accord du client)", ct, a.SessionCaisseId);
            else
                await ReleveCredit.ContexteAsync(cx, tx, ReleveCredit.Annulation, a.VenteId, a.UtilisateurId, a.Poste, $"{reference} : {a.Motif}", ct);
            await using (var cmd = new NpgsqlCommand("UPDATE patient SET solde_credit = solde_credit - $2 WHERE id = $1 AND solde_credit >= $2", cx, tx))
            {
                cmd.Parameters.AddWithValue(patient);
                cmd.Parameters.AddWithValue(a.ReductionDette);
                if (await cmd.ExecuteNonQueryAsync(ct) == 0)
                    throw new RegleMetierException("La dette du patient vient de changer : rechargez la vente avant d’annuler.");
            }
            if (a.AccordClient)
                foreach (var (vente, montant) in Pharma.Domain.Ventes.RegleReglementCredit.Imputer(a.ReductionDette, restes))
                    await ReleveCredit.ImputerAsync(cx, tx, vente, montant, ct);
        }

        // 4 bis. Régularisation de part organisme (script 098) : jamais supprimée, passée à « annulée » (date, auteur, effet)
        MouvementTiroirEcrit? bon = null;
        if (a.Regularisation is { } g)
            bon = await AnnulerRegularisationAsync(cx, tx, g, a, numero, patientId, ct);

        // 4 ter. Vente à crédit en partie payée (2026-11-15) : trop-payé déduit des autres dettes choisies (restes relus) ; avoir (script 106) :
        //        trop-payé laissé en avoir et avoir utilisé en paiement rendu à l'avoir, sous verrou du patient
        if (a.ImputationsVente is { Count: > 0 } imputations)
        {
            var patientImpute = patientId ?? throw new RegleMetierException("Vente sans patient : aucune autre dette à solder.");
            await ImputerAsync(cx, tx, patientImpute, imputations, a, $"Annulation de la vente {numero} : trop-payé déduit des autres dettes (choix du patient)", ct);
        }
        if (a.AvoirVente > 0)
            await EcritureAvoir.CrediterAsync(cx, tx, patientId ?? throw new RegleMetierException("Vente sans patient : aucun avoir possible."),
                a.AvoirVente, Pharma.Domain.Ventes.RegleAvoir.OrigineAnnulationVente, a.VenteId, $"Annulation de la vente {numero} : {a.Motif}", a.UtilisateurId, ct);

        // 5. Trace de l'annulation et de l'argent rendu (caisse ouverte du poste)
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO annulation_vente (vente_id, motif, utilisateur_id, valide_par, ancienne, mode, montant_rembourse, session_caisse_id, poste)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9)
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(a.VenteId);
            cmd.Parameters.AddWithValue(a.Motif);
            cmd.Parameters.AddWithValue(a.UtilisateurId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.ValidePar ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            cmd.Parameters.AddWithValue(a.Ancienne);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.Mode ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.AddWithValue(a.MontantRembourse);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.SessionCaisseId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            cmd.Parameters.AddWithValue(a.Poste);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        await Securite.JournalSql.EcrireEntreesAsync(cx, tx, a.Journaux, new Pharma.Application.Commun.ContexteJournal(a.VenteId, numero, bon?.Numero), ct);
        await tx.CommitAsync(ct);
        return bon;
    }

    /// <summary>
    /// Patient verrouillé (FOR UPDATE) puis dette et part payée de la vente relues dans la transaction : refus si elles diffèrent de ce que
    /// le caissier a vu (un règlement, une autre vente à crédit ou un autre retour est passé entre-temps). Le verrou garde ces valeurs
    /// jusqu'à la fin de la transaction.
    /// </summary>
    internal static async Task VerifierLectureAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long venteId, LectureDette? lecture, CancellationToken ct)
    {
        if (lecture is null) return;
        await using (var cmd = new NpgsqlCommand("SELECT solde_credit FROM patient WHERE id = $1 FOR UPDATE", cx, tx))
        {
            cmd.Parameters.AddWithValue(lecture.PatientId);
            if (await cmd.ExecuteScalarAsync(ct) is not decimal solde || solde != lecture.Solde)
                throw new RegleMetierException("La dette du patient a changé depuis l’affichage de la vente : rechargez-la avant de continuer.");
        }
        if (lecture.PayeSurVente is not { } lu) return;
        await using var paye = new NpgsqlCommand($"SELECT {PayeSurVenteSql} FROM vente v WHERE v.id = $1", cx, tx);
        paye.Parameters.AddWithValue(venteId);
        if (await paye.ExecuteScalarAsync(ct) is not decimal actuel || actuel != lu)
            throw new RegleMetierException("Ce que le patient a déjà payé sur cette vente a changé depuis l’affichage : rechargez la vente avant de continuer.");
    }

    public async Task<IReadOnlyDictionary<long, decimal>> AutresDettesAsync(long patientId, long venteId, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("SELECT vente_id, reste FROM v_vente_credit WHERE patient_id = $1 AND vente_id <> $2 AND reste > 0");
        cmd.Parameters.AddWithValue(patientId);
        cmd.Parameters.AddWithValue(venteId);
        var d = new Dictionary<long, decimal>();
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) d[r.GetInt64(0)] = r.GetDecimal(1);
        return d;
    }

    /// <summary>
    /// À la charge du patient : 1) écriture inverse au relevé de la part encore due (rattachée à la vente) ; 2) trop-payé réparti au choix
    /// du patient : déduit de ses autres ventes choisies (mouvement « correction » imputé sur chacune, 087, restes relus ici) et/ou rendu par
    /// le tiroir (sortie « Remboursement d'un client » de la caisse du poste, bon de sortie). Toute dette changée entre-temps : refus.
    /// </summary>
    private static async Task<MouvementTiroirEcrit?> AnnulerRegularisationAsync(NpgsqlConnection cx, NpgsqlTransaction tx, RegularisationAAnnuler g,
        AnnulationAEcrire a, string numero, long? patientId, CancellationToken ct)
    {
        long? mouvement = null;
        if (patientId is { } patient)
        {
            if (g.DetteAnnulee > 0)
            {
                await DiminuerDetteAsync(cx, tx, patient, g.DetteAnnulee, a, $"Annulation de la vente {numero} : régularisation de part organisme annulée", ct);
                await using var lu = new NpgsqlCommand("SELECT currval(pg_get_serial_sequence('credit_mouvement', 'id'))", cx, tx);
                mouvement = (long)(await lu.ExecuteScalarAsync(ct))!;
            }
            if (g.Impute > 0)
                await ImputerAsync(cx, tx, patient, g.Imputations, a,
                    $"Annulation de la vente {numero} : trop-payé de la régularisation déduit des autres dettes (choix du patient)", ct);
            // Trop-payé laissé en avoir (script 106)
            if (g.Avoir > 0)
                await EcritureAvoir.CrediterAsync(cx, tx, patient, g.Avoir, Pharma.Domain.Ventes.RegleAvoir.OrigineTropPayeRegularisation, a.VenteId,
                    $"Annulation de la vente {numero} : trop-payé de la régularisation de part organisme", a.UtilisateurId, ct);
        }
        else if (g.Impute > 0 || g.Avoir > 0) throw new RegleMetierException("Vente sans patient : aucune autre dette à solder ni avoir.");

        MouvementTiroirEcrit? bon = null;
        if (g.Rembourse > 0)
        {
            var session = a.SessionCaisseId ?? throw new RegleMetierException("Ouvrez la caisse du poste : le remboursement du patient sort du tiroir.");
            await TiroirSql.ExigerDansTiroirAsync(cx, tx, session, g.Rembourse, ct);
            string libelle;
            await using (var cmd = new NpgsqlCommand(
                "SELECT libelle FROM motif_reglable WHERE liste = 'tiroir' AND code = 'remboursement_client'", cx, tx))
                libelle = await cmd.ExecuteScalarAsync(ct) as string ?? "Remboursement d’un client";
            long evenement;
            await using (var cmd = new NpgsqlCommand("""
                INSERT INTO evenement_caisse (type, utilisateur_id, poste, session_caisse_id, montant, detail)
                VALUES ('tiroir_ouvert', $1, $2, $3, $4, $5) RETURNING id
                """, cx, tx))
            {
                cmd.Parameters.AddWithValue(a.UtilisateurId);
                cmd.Parameters.AddWithValue(a.Poste);
                cmd.Parameters.AddWithValue(session);
                cmd.Parameters.AddWithValue(g.Rembourse);
                cmd.Parameters.AddWithValue(libelle);
                evenement = (long)(await cmd.ExecuteScalarAsync(ct))!;
            }
            bon = await TiroirSql.InsererAsync(cx, tx, evenement, session, a.UtilisateurId, a.Poste, "remboursement_client", libelle,
                Pharma.Domain.Caisse.RegleTiroir.Sortie, "patient", g.Rembourse, null, null, null, null, null, patientId,
                $"Trop-payé de la régularisation de part organisme, vente {numero} annulée", null, null, g.ValidePar, null, null, ct);
        }

        await using var maj = new NpgsqlCommand("""
            UPDATE regularisation_part_organisme
            SET statut = 'annulee', annulee_le = now(), annulee_par = $2, motif_annulation = $3, annulation_credit_mouvement_id = $4,
                annulation_dette_annulee = $5, annulation_trop_paye_impute = $6, annulation_rembourse = $7, annulation_mouvement_tiroir_id = $8
            WHERE id = $1 AND statut = 'active'
            """, cx, tx);
        maj.Parameters.AddWithValue(g.Id);
        maj.Parameters.AddWithValue(a.UtilisateurId);
        maj.Parameters.AddWithValue($"Annulation de la vente {numero} : {a.Motif}");
        maj.Parameters.Add(new NpgsqlParameter { Value = (object?)mouvement ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        maj.Parameters.AddWithValue(g.DetteAnnulee);
        maj.Parameters.AddWithValue(g.Impute);
        maj.Parameters.AddWithValue(g.Rembourse);
        maj.Parameters.Add(new NpgsqlParameter { Value = (object?)bon?.Id ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
        if (await maj.ExecuteNonQueryAsync(ct) == 0)
            throw new RegleMetierException("La régularisation de part organisme de cette vente vient d’être annulée : rechargez la vente.");
        return bon;
    }

    /// <summary>Trop-payé déduit des autres ventes à crédit choisies : restes relus (refus s'ils ont changé), dette diminuée, imputé (087).</summary>
    private static async Task ImputerAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long patient, IReadOnlyList<(long VenteId, decimal Montant)> imputations,
        AnnulationAEcrire a, string texte, CancellationToken ct)
    {
        foreach (var (vente, montant) in imputations)
        {
            await using var cmd = new NpgsqlCommand("SELECT reste FROM v_vente_credit WHERE vente_id = $1 AND patient_id = $2", cx, tx);
            cmd.Parameters.AddWithValue(vente);
            cmd.Parameters.AddWithValue(patient);
            if (await cmd.ExecuteScalarAsync(ct) is not decimal reste || reste < montant)
                throw new RegleMetierException("Une autre dette du patient vient de changer : rechargez la vente avant d’annuler.");
        }
        // Trop-payé déduit des autres dettes : un règlement de ces dettes (mouvement « remboursement », comme le retour), compté dans le
        // « déjà payé » des ventes à crédit (revue) ; jamais une correction de la vente annulée
        await DiminuerDetteAsync(cx, tx, patient, imputations.Sum(i => i.Montant), a, texte, ct, ReleveCredit.Remboursement);
        foreach (var (vente, montant) in imputations) await ReleveCredit.ImputerAsync(cx, tx, vente, montant, ct);
    }

    private static async Task DiminuerDetteAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long patient, decimal montant, AnnulationAEcrire a, string texte,
        CancellationToken ct, string type = ReleveCredit.Correction)
    {
        if (type == ReleveCredit.Remboursement)
            await ReleveCredit.ContexteAsync(cx, tx, type, null, a.UtilisateurId, a.Poste, texte, ct, a.SessionCaisseId);
        else
            await ReleveCredit.ContexteAsync(cx, tx, type, a.VenteId, a.UtilisateurId, a.Poste, texte, ct);
        await using var cmd = new NpgsqlCommand("UPDATE patient SET solde_credit = solde_credit - $2 WHERE id = $1 AND solde_credit >= $2", cx, tx);
        cmd.Parameters.AddWithValue(patient);
        cmd.Parameters.AddWithValue(montant);
        if (await cmd.ExecuteNonQueryAsync(ct) == 0)
            throw new RegleMetierException("La dette du patient vient de changer : rechargez la vente avant d’annuler.");
    }
}
