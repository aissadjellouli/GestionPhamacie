using Microsoft.Extensions.Logging;
using Npgsql;
using NpgsqlTypes;
using Pharma.Application.Caisse;
using Pharma.Domain.Commun;
using Pharma.Domain.Securite;
using Pharma.Domain.Ventes;
using Pharma.Infrastructure.Securite;

namespace Pharma.Infrastructure.Caisse;

/// <summary>
/// Enregistre une vente en une transaction. Les déclencheurs restent le filet de sécurité :
/// lot périmé ou bloqué (verifier_lot_vendable), patient obligatoire (verifier_tracabilite_vente).
/// </summary>
public sealed class VentesEcritureSql(NpgsqlDataSource db, Pharma.Application.Securite.AutorisationCourante? autorisation = null,
    ILogger<VentesEcritureSql>? log = null) : IVentesEcriture
{
    public async Task<(long Id, string Numero)> EnregistrerAsync(VenteAEnregistrer a, CancellationToken ct = default)
    {
        var v = a.Vente;
        await using var cx = await db.OpenConnectionAsync(ct);
        await using var tx = await cx.BeginTransactionAsync(ct);
        var synchrone = await Pharma.Infrastructure.SecondServeur.ReplicationSynchrone.ActiverAsync(cx, tx, ct);

        // La caisse doit être encore ouverte, et le rester jusqu'à la fin de la transaction : le verrou partagé fait
        // attendre une clôture simultanée (SessionsCaisseSql.CloturerAsync), qui relit ensuite les espèces attendues
        if (v.SessionCaisseId is { } sessionId)
        {
            await using var cmd = new NpgsqlCommand("SELECT 1 FROM session_caisse WHERE id = $1 AND fermee_le IS NULL FOR SHARE", cx, tx);
            cmd.Parameters.AddWithValue(sessionId);
            if (await cmd.ExecuteScalarAsync(ct) is null)
                throw new RegleMetierException("La caisse de ce poste vient d’être clôturée : rouvrez-la avant d’encaisser.");
        }

        // Vente en attente reprise par ce poste (script 176) : supprimée dans la même transaction que la vente, jamais encaissée deux fois.
        // Tenue par un autre poste (réservation passée puis reprise ailleurs) : encaissement refusé ; déjà supprimée : rien à faire.
        // Script 220 : attente cumulée et dernier motif lus avant la suppression, pour les durées de service de la vente
        (int Secondes, int Mises, string? Code, string? Texte)? attente = null;
        if (a.RepriseAttenteId is { } reprise)
        {
            await using (var lire = new NpgsqlCommand("""
                SELECT attente_secondes + COALESCE(GREATEST(0, EXTRACT(EPOCH FROM now() - attente_depuis))::integer, 0), mises_en_attente, motif_code, motif_texte
                FROM panier_attente WHERE id = $1
                """, cx, tx))
            {
                lire.Parameters.AddWithValue(reprise);
                await using var r = await lire.ExecuteReaderAsync(ct);
                if (await r.ReadAsync(ct))
                    attente = (r.GetInt32(0), r.GetInt32(1), r.IsDBNull(2) ? null : r.GetString(2), r.IsDBNull(3) ? null : r.GetString(3));
            }
            await TerminerRepriseAsync(cx, tx, reprise, a.Poste, ct);
        }

        var numero = (string)(await Scalaire(cx, tx, "SELECT prochain_numero_vente()", ct))!;

        // 1. Ordonnance (obligatoire pour un psychotrope)
        long? ordonnanceId = null, medecinId = null;
        if (a.Ordonnance is { } o)
        {
            medecinId = o.MedecinId;
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO ordonnance (patient_id, medecin_id, date_prescription, numero, chemin_scan, texte_reconnu)
                VALUES ($1, $2, $3, $4, $5, $6) RETURNING id
                """, cx, tx);
            cmd.Parameters.Add(Valeur(v.PatientId, NpgsqlDbType.Bigint));
            cmd.Parameters.Add(Valeur(o.MedecinId, NpgsqlDbType.Bigint));
            cmd.Parameters.AddWithValue(o.DatePrescription);
            cmd.Parameters.Add(Valeur(o.Numero, NpgsqlDbType.Text));
            cmd.Parameters.Add(Valeur(o.JetonScan, NpgsqlDbType.Text));
            cmd.Parameters.Add(Valeur(o.TexteReconnu, NpgsqlDbType.Text));
            ordonnanceId = (long)(await cmd.ExecuteScalarAsync(ct))!;
        }

        // 2. Vente (en cours jusqu'à la fin : le contrôle de traçabilité s'applique au passage à « validee »)
        // Clé d'encaissement : un même panier n'est enregistré qu'une fois (ux_vente_cle_encaissement). Un envoi simultané du même
        // panier attend ici la fin de l'autre transaction, puis est refusé par l'index : l'encaissement rend alors la vente enregistrée
        long venteId;
        await using (var cmd = new NpgsqlCommand("""
            INSERT INTO vente (numero, utilisateur_id, patient_id, ordonnance_id, type, organisme_id,
                               montant_total, part_organisme, part_patient, statut, session_caisse_id,
                               remise_pct, montant_remise, taux_tiers_payant, reste_saisi, remise_additionnee, montant_don,
                               cle_encaissement)
            VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, 'en_cours', $10, $11, $12, $13, $14, $15, $16, $17)
            RETURNING id
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(numero);
            cmd.Parameters.AddWithValue(v.UtilisateurId);
            cmd.Parameters.Add(Valeur(v.PatientId, NpgsqlDbType.Bigint));
            cmd.Parameters.Add(Valeur(ordonnanceId, NpgsqlDbType.Bigint));
            cmd.Parameters.AddWithValue(v.Type.Code());
            cmd.Parameters.Add(Valeur(v.OrganismeId, NpgsqlDbType.Bigint));
            cmd.Parameters.AddWithValue(v.MontantTotal);
            cmd.Parameters.AddWithValue(v.PartOrganisme);
            cmd.Parameters.AddWithValue(v.PartPatient);
            cmd.Parameters.Add(Valeur(v.SessionCaisseId, NpgsqlDbType.Bigint));
            cmd.Parameters.AddWithValue(v.RemisePct);
            cmd.Parameters.AddWithValue(v.MontantRemise);
            cmd.Parameters.Add(Valeur(v.TauxTiersPayant, NpgsqlDbType.Numeric));
            cmd.Parameters.AddWithValue(v.ResteSaisi is not null);
            cmd.Parameters.AddWithValue(v.RemiseAdditionnee);
            cmd.Parameters.AddWithValue(v.MontantDon);
            cmd.Parameters.Add(Valeur(a.CleEncaissement, NpgsqlDbType.Uuid));
            try { venteId = (long)(await cmd.ExecuteScalarAsync(ct))!; }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation && e.ConstraintName == "ux_vente_cle_encaissement"
                                              && a.CleEncaissement is { } cle)
            {
                throw new EncaissementDejaEnregistreException(cle);
            }
        }

        // Script 220 : durées de service (début donné par le poste, borné ici ; attente et motif de la vente en attente reprise).
        // Reste dans l'officine. Début dans le futur (horloge du poste) ou vieux de plus de 7 jours : ignoré.
        // Écriture statistique, isolée par un point de sauvegarde : elle ne fait jamais échouer une vente (table absente tant que le script
        // 220 n'est pas passé, valeur refusée par une contrainte). La durée est alors perdue, avec un avertissement.
        if (a.DebutLe is not null || attente is not null)
        {
            await using var duree = new NpgsqlCommand("""
                INSERT INTO vente_duree (vente_id, debut_le, attente_secondes, mises_en_attente, attente_motif_code, attente_motif_texte)
                VALUES ($1, CASE WHEN $2::timestamptz <= now() + interval '2 minutes' AND $2::timestamptz >= now() - interval '7 days'
                                 THEN LEAST($2::timestamptz, now()) END, $3, $4, $5, $6)
                """, cx, tx);
            duree.Parameters.AddWithValue(venteId);
            duree.Parameters.Add(new NpgsqlParameter { Value = (object?)a.DebutLe?.ToUniversalTime() ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.TimestampTz });
            duree.Parameters.AddWithValue(attente?.Secondes ?? 0);
            duree.Parameters.AddWithValue(attente?.Mises ?? 0);
            duree.Parameters.Add(Valeur(attente?.Code, NpgsqlDbType.Text));
            duree.Parameters.Add(Valeur(string.IsNullOrWhiteSpace(attente?.Texte) ? null : attente?.Texte, NpgsqlDbType.Text));
            await tx.SaveAsync("vente_duree", ct);
            try
            {
                await duree.ExecuteNonQueryAsync(ct);
                await tx.ReleaseAsync("vente_duree", ct);
            }
            catch (PostgresException e)
            {
                await tx.RollbackAsync("vente_duree", ct);
                log?.LogWarning(e, "Durée de service non enregistrée pour la vente {VenteId} (erreur {CodeSql}) : la vente est gardée", venteId, e.SqlState);
            }
        }

        // Retrait d'une réservation Tracodex Qarib (lot E3) : la file de rattrapage est écrite AVEC la vente, dans la même transaction (jamais une vente sans sa ligne,
        // jamais une ligne sans vente). Une réservation ne s'encaisse qu'une fois (uq_patient_retrait_local_reservation). Le code de retrait n'est jamais gardé.
        if (a.ReservationQarib is { } reservation)
        {
            await using var cmd = new NpgsqlCommand("INSERT INTO patient_retrait_local (reservation_id, vente_id, utilisateur_id) VALUES ($1, $2, $3)", cx, tx);
            cmd.Parameters.AddWithValue(reservation);
            cmd.Parameters.AddWithValue(venteId);
            cmd.Parameters.AddWithValue(v.UtilisateurId);
            try { await cmd.ExecuteNonQueryAsync(ct); }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                throw new RegleMetierException("Cette réservation Tracodex Qarib a déjà été encaissée à la caisse.", "reservation");
            }
            // Statistiques (script 217) : « retiree » dans la transaction de la vente (annulé avec elle) ; dossier lu dans la mise de côté, à défaut la réservation
            string dossierRetrait = reservation;
            await using (var dossier = new NpgsqlCommand("SELECT dossier_id FROM patient_stock_reserve WHERE reservation_id = $1 ORDER BY id LIMIT 1", cx, tx))
            {
                dossier.Parameters.AddWithValue(reservation);
                if (await dossier.ExecuteScalarAsync(ct) is string d) dossierRetrait = d;
            }
            await Pharma.Infrastructure.Patients.Qarib.JournalQaribSql.NoterAsync(cx, tx, log, dossierRetrait, reservation, "retiree", null, "employe", v.UtilisateurId, venteId, null, ct);
        }

        // Script 215 : la vente du retrait consomme la mise de côté locale de cette réservation (même transaction), avant le contrôle du stock libre
        if (a.ReservationQarib is { } retiree)
        {
            await using var cmd = new NpgsqlCommand("UPDATE patient_stock_reserve SET etat = 'retiree', maj_le = now() WHERE reservation_id = $1 AND etat = 'active'", cx, tx);
            cmd.Parameters.AddWithValue(retiree);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // Volet Chifa repris : n° de facture, date et QR brut ; un même volet n'est repris qu'une fois (ux_vente_chifa_facture)
        if (a.VoletChifa is { } volet)
        {
            // Date de l'ordonnance (7e zone du QR) gardée aussi sur la vente (script 095), comme au rattachement d'un volet ;
            // date des soins reprise de la même zone (décision du 2026-12-16), modifiable ensuite dans Finances › Chifa
            await using var cmd = new NpgsqlCommand(
                "UPDATE vente SET chifa_facture = $2, chifa_date = $3, chifa_qr = $4, chifa_date_ordonnance = $5, chifa_date_soins = $6 WHERE id = $1", cx, tx);
            cmd.Parameters.AddWithValue(venteId);
            cmd.Parameters.AddWithValue(volet.NumeroFacture);
            cmd.Parameters.AddWithValue(volet.DateFacture);
            cmd.Parameters.AddWithValue(volet.Brut);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)volet.DateOrdonnance ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)volet.DateSoins ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Date });
            try { await cmd.ExecuteNonQueryAsync(ct); }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                throw new RegleMetierException($"Le volet Chifa n° {volet.NumeroFacture} vient d’être repris par une autre vente.", "volet_chifa");
            }
        }

        // Majoration et FAE Chifa calculés (script 203) : type, montant, règle à rejouer après un retour, FAE de la facture
        if (v.MajorationChifa is { } maj)
        {
            await using var cmd = new NpgsqlCommand("""
                UPDATE vente SET chifa_majoration_code = $2, chifa_majoration_montant = $3, chifa_majoration_taux = $4,
                                 chifa_majoration_par_ligne = $5, chifa_fae = $6
                WHERE id = $1
                """, cx, tx);
            cmd.Parameters.AddWithValue(venteId);
            cmd.Parameters.AddWithValue(maj.Code);
            cmd.Parameters.AddWithValue(maj.Montant);
            cmd.Parameters.Add(Valeur(maj.Taux, NpgsqlDbType.Numeric));
            cmd.Parameters.AddWithValue(maj.ParLigne);
            cmd.Parameters.AddWithValue(v.FaeChifa);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // « Remis à » / « Pour » (script 091) : fiche d'un patient ou nom libre ; la vente reste au nom de vente.patient_id
        if (a.RemisA is not null || a.Pour is not null)
        {
            await using var cmd = new NpgsqlCommand(
                "UPDATE vente SET remis_a_patient_id = $2, remis_a_nom = $3, pour_patient_id = $4, pour_nom = $5 WHERE id = $1", cx, tx);
            cmd.Parameters.AddWithValue(venteId);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.RemisA?.PatientId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.RemisA?.Nom ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.Pour?.PatientId ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.Pour?.Nom ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // Canal de la part organisme (script 089) ; vente Chifa sans volet : n° de facture Chifa saisi (même unicité que le volet)
        if (a.CanalOrganisme != CanalOrganisme.Logiciel || a.FactureChifa is not null)
        {
            await using var cmd = new NpgsqlCommand(
                """
                UPDATE vente SET canal_organisme = $2, chifa_facture = COALESCE($3, chifa_facture),
                                 chifa_attente_motif_code = $4, chifa_attente_motif_texte = $5,
                                 chifa_saisi_par = COALESCE($6, chifa_saisi_par)
                WHERE id = $1
                """, cx, tx);
            cmd.Parameters.AddWithValue(venteId);
            cmd.Parameters.AddWithValue(a.CanalOrganisme);
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.FactureChifa ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            // Vente Chifa sans n° de facture : motif choisi (script 097)
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.MotifSansVoletCode ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.MotifSansVoletTexte ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
            // « Saisie dans Chifa par » (lot A, 2026-12-01) : vendeur par défaut, ou employé actif choisi à la caisse (vérifié avant)
            cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)a.SaisieChifaPar ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Bigint });
            try { await cmd.ExecuteNonQueryAsync(ct); }
            catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.UniqueViolation)
            {
                throw new RegleMetierException($"La facture Chifa n° {a.FactureChifa} vient d’être rattachée à une autre vente.", "facture_chifa");
            }
        }

        // 3. Lignes, stock, mouvements, registre
        // Produits du panier verrouillés d'abord (id croissant), puis leurs lots : le contrôle du stock réservé Tracodex Qarib (3 bis) porte sur
        // tout le produit, deux ventes de lots différents du même produit ne peuvent plus passer ensemble sur la dernière boîte libre
        // (revue du 2026-12-05). Même ordre produit puis lot que la mise de côté Qarib (StockReserveQaribSql).
        await using (var cmd = new NpgsqlCommand("SELECT id FROM produit WHERE id = ANY($1) ORDER BY id FOR UPDATE", cx, tx))
        {
            cmd.Parameters.AddWithValue(v.Lignes.Where(l => l.ProduitId is not null).Select(l => l.ProduitId!.Value).Distinct().Order().ToArray());
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // Lots du panier verrouillés d'emblée, toujours dans le même ordre (id croissant) : deux postes qui vendent les mêmes lots
        // s'attendent au lieu de s'interbloquer
        await using (var cmd = new NpgsqlCommand("SELECT id FROM lot WHERE id = ANY($1) ORDER BY id FOR UPDATE", cx, tx))
        {
            // Prestations (script 105) : sans lot, rien à verrouiller
            cmd.Parameters.AddWithValue(v.Lignes.Where(l => l.LotId is not null).Select(l => l.LotId!.Value).Distinct().Order().ToArray());
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // 3 bis. Reprise d'une instance d'ordonnance (script 229, lot 3b) : instance relue sous verrou (toujours ouverte, même patient, mêmes
        // boîtes) ; ses boîtes, sorties à la prise, reviennent en stock (« instance_retour ») puis la boucle des lignes les sort par la vente :
        // jamais de double sortie. Instance close : régularisée, ou vendue sans ordonnance (V2).
        // Boîtes identifiées de l'instance reprise (script 234) : remises en stock ci-dessous, puis rattachées aux lignes de la vente de leur
        // lot comme des boîtes scannées (« boîte obligatoire » satisfaite, aucune boîte fantôme)
        Dictionary<long, List<long>> boitesInstance = [];
        if (a.RepriseInstance is { } ri)
        {
            await using (var cmd = new NpgsqlCommand("SELECT statut, patient_id FROM vente_instance WHERE id = $1 FOR UPDATE", cx, tx))
            {
                cmd.Parameters.AddWithValue(ri.InstanceId);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct) || r.GetString(0) != RegleInstance.Ouverte || r.GetInt64(1) != ri.PatientId)
                    throw new RegleMetierException($"L’instance {ri.Numero} vient d’être close ou modifiée sur un autre poste : rechargez-la.", "instance");
            }
            await using (var cmd = new NpgsqlCommand("SELECT array_agg(id ORDER BY id) FROM vente_instance_ligne WHERE instance_id = $1 AND sort IS NULL", cx, tx))
            {
                cmd.Parameters.AddWithValue(ri.InstanceId);
                var restantes = await cmd.ExecuteScalarAsync(ct) as long[] ?? [];
                if (!restantes.ToHashSet().SetEquals(ri.Lignes))
                    throw new RegleMetierException($"Les boîtes de l’instance {ri.Numero} ont changé sur un autre poste : rechargez-la.", "instance");
            }
            boitesInstance = await VentesEnInstanceSql.RemettreEtSolderAsync(cx, tx, ri.InstanceId, ri.Numero, ri.Lignes,
                ri.Statut == RegleInstance.Regularisee ? RegleInstance.SortRegularisee : RegleInstance.SortVendue, RegleInstance.SortPerdue, null, v.UtilisateurId, ct);
            await using (var cmd = new NpgsqlCommand("""
                UPDATE vente_instance SET statut = $2, vente_id = $3, cloture_le = now(), cloture_par = $4 WHERE id = $1
                """, cx, tx))
            {
                cmd.Parameters.AddWithValue(ri.InstanceId);
                cmd.Parameters.AddWithValue(ri.Statut);
                cmd.Parameters.AddWithValue(venteId);
                cmd.Parameters.AddWithValue(v.UtilisateurId);
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }

        // 3 ter. Reste d'ordonnance (script 231) : restes créés sur l'ordonnance de la vente, restes délivrés relus sous verrou
        if (a.Restes is { } restes) await RestesOrdonnanceSql.EcrireAsync(cx, tx, restes, venteId, ordonnanceId, v.UtilisateurId, ct);
        // 3 quater. Ancienne ordonnance du patient (script 233) : ordonnance relue sous verrou, compteur recompté, délivrance enregistrée ;
        // les boîtes sortent du stock par la boucle des lignes ci-dessous, comme toute vente (aucun chemin d'écriture parallèle)
        if (a.AncienneOrdonnance is { } ancienne)
            await AnciennesOrdonnancesSql.EcrireAsync(cx, tx, ancienne, venteId, v.UtilisateurId, autorisation?.AutoriseParId, ct);

        // 3 quinquies. Durée et posologie Chifa (script 261) : une ligne par produit, dans la transaction de la vente
        if (a.Traitements is { Count: > 0 } traitements) await Chifa.TraitementsChifaSql.EcrireVenteAsync(cx, tx, venteId, traitements, ct);

        var boitesRattachees = new HashSet<long>();
        foreach (var l in v.Lignes)
        {
            long ligneId;
            await using (var cmd = new NpgsqlCommand("""
                INSERT INTO ligne_vente (vente_id, produit_id, lot_id, quantite, prix_unitaire,
                                         base_remboursement, taux_remboursement, montant_organisme, montant_patient, shp, raison_lot,
                                         remise_auto_pct, reduction_auto, reduction_manuelle, don_partiel, prix_chifa, choix_prix_chifa,
                                         type_prestation_id, libelle, taux_tva, chifa_dans_majoration, unites_par_boite)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13, $14, $15, $16, $17, $18, $19, $20, $21, $22) RETURNING id
                """, cx, tx))
            {
                cmd.Parameters.AddWithValue(venteId);
                cmd.Parameters.Add(Valeur(l.ProduitId, NpgsqlDbType.Bigint));
                cmd.Parameters.Add(Valeur(l.LotId, NpgsqlDbType.Bigint));
                cmd.Parameters.AddWithValue(l.Quantite);
                cmd.Parameters.AddWithValue(l.PrixUnitaire);
                cmd.Parameters.AddWithValue(l.BaseRemboursement);
                cmd.Parameters.AddWithValue(l.TauxRemboursement);
                cmd.Parameters.AddWithValue(l.MontantOrganisme);
                cmd.Parameters.AddWithValue(l.MontantPatient);
                cmd.Parameters.AddWithValue(l.Shp);
                cmd.Parameters.Add(Valeur(l.RaisonLot, NpgsqlDbType.Text));
                cmd.Parameters.AddWithValue(l.RemiseAutoPct);
                cmd.Parameters.AddWithValue(l.ReductionAuto);
                cmd.Parameters.AddWithValue(l.ReductionManuelle);
                cmd.Parameters.AddWithValue(l.Medicament && l.Reduction > 0);
                cmd.Parameters.Add(Valeur(l.PrixChifa, NpgsqlDbType.Numeric));
                cmd.Parameters.Add(Valeur(l.ChoixPrixChifa, NpgsqlDbType.Text));
                cmd.Parameters.Add(Valeur(l.TypePrestationId, NpgsqlDbType.Bigint));
                cmd.Parameters.Add(Valeur(l.Libelle, NpgsqlDbType.Text));
                cmd.Parameters.Add(Valeur(l.TauxTva, NpgsqlDbType.Numeric));
                cmd.Parameters.AddWithValue(l.DansMajorationChifa);
                cmd.Parameters.Add(Valeur(l.UnitesParBoite, NpgsqlDbType.Integer));
                ligneId = (long)(await cmd.ExecuteScalarAsync(ct))!;
            }

            // Prestation (script 105) : ni boîte, ni stock, ni mouvement, ni registre
            if (l.LotId is not { } lotId || l.ProduitId is not { } produitId) continue;

            // Vente au détail (script 256) : unités des boîtes ouvertes d'abord, puis boîtes entières ouvertes (jamais un psychotrope)
            if (l.UnitesParBoite is { } contenance)
            {
                await VenteDetailSql.SortirAsync(cx, tx, lotId, ligneId, l.Quantite, contenance, numero, v.UtilisateurId, ct, l.BoiteOuverte);
                continue;
            }

            // Boîtes identifiées de ce lot : rattachées à la ligne (statut « vendue »), pour retrouver la vente au remboursement
            var boitesLot = boitesInstance.GetValueOrDefault(lotId) is { Count: > 0 } deLInstance
                ? deLInstance.Concat(a.BoitesParLot?.GetValueOrDefault(lotId) ?? []).ToList()
                : a.BoitesParLot?.GetValueOrDefault(lotId);
            if (boitesLot is { Count: > 0 } boites)
                foreach (var boite in boites.Except(boitesRattachees).Take(l.Quantite).ToList())
                {
                    await using var cmd = new NpgsqlCommand("SELECT vendre_boite($1, $2, $3)", cx, tx);
                    cmd.Parameters.AddWithValue(boite);
                    cmd.Parameters.AddWithValue(ligneId);
                    cmd.Parameters.AddWithValue(v.UtilisateurId);
                    try { await cmd.ExecuteNonQueryAsync(ct); }
                    catch (PostgresException e) when (e.SqlState == PostgresErrorCodes.RaiseException)
                    {
                        throw new RegleMetierException($"Boîte scannée : {e.MessageText}");
                    }
                    boitesRattachees.Add(boite);
                }

            int resteLot;
            await using (var cmd = new NpgsqlCommand("""
                UPDATE lot SET quantite_disponible = quantite_disponible - $2
                WHERE id = $1 AND quantite_disponible >= $2
                RETURNING quantite_disponible, numero_lot
                """, cx, tx))
            {
                cmd.Parameters.AddWithValue(lotId);
                cmd.Parameters.AddWithValue(l.Quantite);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct))
                    throw new RegleMetierException("Stock insuffisant : une boîte de ce lot vient d’être vendue sur un autre poste. Rescannez le produit.");
                resteLot = r.GetInt32(0);
            }

            await using (var cmd = new NpgsqlCommand("""
                INSERT INTO mouvement_stock (lot_id, type, quantite, reference, utilisateur_id)
                VALUES ($1, 'vente', $2, $3, $4)
                """, cx, tx))
            {
                cmd.Parameters.AddWithValue(lotId);
                cmd.Parameters.AddWithValue(-l.Quantite);
                cmd.Parameters.AddWithValue(numero);
                cmd.Parameters.AddWithValue(v.UtilisateurId);
                await cmd.ExecuteNonQueryAsync(ct);
            }

            if (a.ProduitsSousRegistre.Contains(produitId))
            {
                await using var cmd = new NpgsqlCommand("""
                    INSERT INTO registre_psychotrope (lot_id, ligne_vente_id, type_mouvement, quantite, solde_apres,
                                                      patient_id, medecin_id, ordonnance_id, utilisateur_id,
                                                      porteur_nom, porteur_adresse, porteur_piece, duree_traitement_jours, valideur_id)
                    VALUES ($1, $2, 'sortie', $3, $4, $5, $6, $7, $8, $9, $10, $11, $12, $13)
                    """, cx, tx);
                cmd.Parameters.AddWithValue(lotId);
                cmd.Parameters.AddWithValue(ligneId);
                cmd.Parameters.AddWithValue(l.Quantite);
                cmd.Parameters.AddWithValue(resteLot);
                cmd.Parameters.Add(Valeur(v.PatientId, NpgsqlDbType.Bigint));
                cmd.Parameters.Add(Valeur(medecinId, NpgsqlDbType.Bigint));
                cmd.Parameters.Add(Valeur(ordonnanceId, NpgsqlDbType.Bigint));
                cmd.Parameters.AddWithValue(v.UtilisateurId);
                var porteur = a.Ordonnance?.Porteur;
                cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)porteur?.Nom ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
                cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)porteur?.Adresse ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
                cmd.Parameters.Add(new NpgsqlParameter { Value = (object?)porteur?.PieceIdentite ?? DBNull.Value, NpgsqlDbType = NpgsqlDbType.Text });
                cmd.Parameters.Add(Valeur(a.Ordonnance?.DureeTraitementJours, NpgsqlDbType.Integer));
                // Délivrance sans image d'ordonnance : l'employé qui l'a validée (autre que le vendeur, décision du 2026-12-01, script 210)
                cmd.Parameters.Add(Valeur(a.ValideurSansImageId, NpgsqlDbType.Bigint));
                await cmd.ExecuteNonQueryAsync(ct);
            }
        }

        // 3 bis. Stock mis de côté pour une ordonnance Tracodex Qarib (script 215, décision du titulaire du 2026-12-05) : retiré de la vente jusqu'au
        // retrait ou à l'annulation. Une vente qui rendrait le stock libre négatif est refusée (la vente du retrait a déjà consommé sa réservation).
        await using (var cmd = new NpgsqlCommand("""
            SELECT p.nom_commercial, qarib_quantite_reservee(p.id)
            FROM produit p
            WHERE p.id IN (SELECT lv.produit_id FROM ligne_vente lv WHERE lv.vente_id = $1)
              AND qarib_stock_libre(p.id) < 0
            ORDER BY p.nom_commercial LIMIT 1
            """, cx, tx))
        {
            cmd.Parameters.AddWithValue(venteId);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            if (await r.ReadAsync(ct))
                throw new RegleMetierException($"{r.GetString(0)} : {r.GetInt32(1)} boîte(s) réservée(s) pour une ordonnance Tracodex Qarib. Elles ne peuvent pas être vendues à un autre client avant le retrait ou l'annulation de la réservation.");
        }

        // 4. Paiement de la part du patient (rien à encaisser si l'organisme paie tout)
        if (a.Reglement.Montant > 0)
        {
            // Script 258 : n°, banque, date et tireur d'un chèque
            await using var cmd = new NpgsqlCommand("""
                INSERT INTO paiement (vente_id, patient_id, mode, montant, utilisateur_id, session_caisse_id,
                                      cheque_numero, cheque_banque, cheque_date, cheque_tireur, montant_recu)
                VALUES ($1, $2, $3, $4, $5, $6, $7, $8, $9, $10, $11)
                """, cx, tx);
            cmd.Parameters.AddWithValue(venteId);
            cmd.Parameters.Add(Valeur(v.PatientId, NpgsqlDbType.Bigint));
            cmd.Parameters.AddWithValue(a.Reglement.Mode.Code());
            cmd.Parameters.AddWithValue(a.Reglement.Montant);
            cmd.Parameters.AddWithValue(v.UtilisateurId);
            cmd.Parameters.Add(Valeur(v.SessionCaisseId, NpgsqlDbType.Bigint));
            EcritureCheque.Parametres(cmd, a.Reglement.Cheque);
            // Script 259 : somme remise en espèces (le rendu s'en déduit), revérifiable en cas de contestation
            cmd.Parameters.Add(Valeur(a.Reglement.Mode == ModePaiement.Especes ? a.Reglement.MontantRecu : null, NpgsqlDbType.Numeric));
            await cmd.ExecuteNonQueryAsync(ct);
        }
        // 4 bis. Part payée par l'avoir du patient (script 106) : ligne de paiement « avoir » (jamais dans les espèces) et débit de l'avoir,
        //        solde relu sous verrou du patient (deux caisses ne consomment pas le même avoir)
        if (a.Reglement.Avoir > 0)
        {
            var patientAvoir = v.PatientId ?? throw new RegleMetierException("Paiement par avoir : choisissez le patient.");
            long paiementAvoir;
            await using (var cmd = new NpgsqlCommand("""
                INSERT INTO paiement (vente_id, patient_id, mode, montant, utilisateur_id, session_caisse_id)
                VALUES ($1, $2, 'avoir', $3, $4, $5) RETURNING id
                """, cx, tx))
            {
                cmd.Parameters.AddWithValue(venteId);
                cmd.Parameters.AddWithValue(patientAvoir);
                cmd.Parameters.AddWithValue(a.Reglement.Avoir);
                cmd.Parameters.AddWithValue(v.UtilisateurId);
                cmd.Parameters.Add(Valeur(v.SessionCaisseId, NpgsqlDbType.Bigint));
                paiementAvoir = (long)(await cmd.ExecuteScalarAsync(ct))!;
            }
            await EcritureAvoir.DebiterAsync(cx, tx, patientAvoir, a.Reglement.Avoir, Pharma.Domain.Ventes.RegleAvoir.OriginePaiement, venteId,
                paiementAvoir, null, $"Vente {numero}", v.UtilisateurId, ct);
        }

        // 5. Crédit : la dette du patient augmente
        if (a.CreditAccorde)
        {
            // Plafond revérifié dans la transaction : patient verrouillé, solde relu (deux ventes à crédit simultanées ne le
            // dépassent pas ensemble ; la seconde attend la première puis voit sa dette)
            await using (var verrou = new NpgsqlCommand("SELECT solde_credit, plafond_credit FROM patient WHERE id = $1 FOR UPDATE", cx, tx))
            {
                verrou.Parameters.AddWithValue(v.PatientId!.Value);
                await using var r = await verrou.ExecuteReaderAsync(ct);
                if (!await r.ReadAsync(ct)) throw new RegleMetierException("Crédit : patient introuvable.");
                var (solde, plafond) = (r.GetDecimal(0), r.GetDecimal(1));
                if (!PlafondEncaissement.Respecte(solde, a.Reglement.Montant, plafond, a.PeutDepasserPlafond))
                    throw new Pharma.Application.Commun.DroitRefuseException(Permissions.CreditDepasserPlafond, "dépasser le plafond de crédit",
                        PlafondEncaissement.Message(solde, a.Reglement.Montant, plafond));
            }
            await ReleveCredit.ContexteAsync(cx, tx, ReleveCredit.VenteCredit, venteId, v.UtilisateurId, null, $"Vente {numero}", ct, v.SessionCaisseId);
            await using var cmd = new NpgsqlCommand(
                "UPDATE patient SET solde_credit = solde_credit + $2 WHERE id = $1", cx, tx);
            cmd.Parameters.AddWithValue(v.PatientId!.Value);
            cmd.Parameters.AddWithValue(a.Reglement.Montant);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // 6. Validation (déclenche le contrôle de traçabilité en fin de transaction)
        await using (var cmd = new NpgsqlCommand("UPDATE vente SET statut = 'validee' WHERE id = $1", cx, tx))
        {
            cmd.Parameters.AddWithValue(venteId);
            await cmd.ExecuteNonQueryAsync(ct);
        }

        // 7. Journal des actions sensibles
        // Remise du vendeur (hors médicaments), don partiel sur des médicaments, remises automatiques : chacun inscrit au journal
        var remiseVendeur = v.Lignes.Where(l => !l.Medicament).Sum(l => l.ReductionManuelle);
        var donVendeur = v.Lignes.Where(l => l.Medicament).Sum(l => l.ReductionManuelle);
        if (remiseVendeur > 0)
            await JournalSql.EcrireAsync(cx, tx, v.UtilisateurId, "remise", "vente", venteId,
                new Dictionary<string, object?>
                {
                    ["ticket"] = numero, ["pourcentage"] = v.RemisePct, ["montant"] = remiseVendeur, ["additionnee"] = v.RemiseAdditionnee
                },
                Permissions.CaisseRemise, ct, autorisation?.AutoriseParId);
        if (donVendeur > 0)
            await JournalSql.EcrireAsync(cx, tx, v.UtilisateurId, "don_partiel", "vente", venteId,
                new Dictionary<string, object?> { ["ticket"] = numero, ["pourcentage"] = v.RemisePct, ["montant"] = donVendeur },
                Permissions.StockDonner, ct, autorisation?.AutoriseParId);
        if (v.MontantReductionsAuto > 0)
            await JournalSql.EcrireAsync(cx, tx, v.UtilisateurId, "remise_automatique_appliquee", "vente", venteId,
                new Dictionary<string, object?>
                {
                    ["ticket"] = numero, ["montant"] = v.MontantReductionsAuto,
                    ["dont_don_partiel"] = v.Lignes.Where(l => l.Medicament).Sum(l => l.ReductionAuto)
                }, null, ct);
        if (a.ProduitsSousRegistre.Count > 0 && v.Lignes.Any(l => a.ProduitsSousRegistre.Contains(l.ProduitId ?? 0)))
            await JournalSql.EcrireAsync(cx, tx, v.UtilisateurId, "delivrance_psychotrope", "vente", venteId,
                new Dictionary<string, object?> { ["ticket"] = numero, ["ordonnance_id"] = ordonnanceId },
                Permissions.PsychotropesDelivrer, ct, autorisation?.AutoriseParId);
        // Journaux obligatoires de la vente (produit bloqué, sans ordonnance, écarts Chifa, reste à charge saisi) : dans la même transaction
        await JournalSql.EcrireEntreesAsync(cx, tx, a.Journaux, new Pharma.Application.Commun.ContexteJournal(venteId, numero), ct);

        await Pharma.Infrastructure.SecondServeur.ReplicationSynchrone.ValiderAsync(db, cx, tx, synchrone, ct);
        return (venteId, numero);
    }

    public async Task<VenteDejaEncaissee?> VenteParCleAsync(Guid cle, CancellationToken ct = default)
    {
        await using var cmd = db.CreateCommand("""
            SELECT v.id, v.numero, v.montant_total, v.part_organisme, v.part_patient,
                   (SELECT p.mode FROM paiement p WHERE p.vente_id = v.id AND p.mode <> 'avoir' ORDER BY p.id LIMIT 1),
                   v.statut = 'annulee',
                   (SELECT COALESCE(SUM(p.montant), 0) FROM paiement p WHERE p.vente_id = v.id AND p.mode = 'avoir')
            FROM vente v
            WHERE v.cle_encaissement = $1 AND v.statut IN ('validee', 'annulee')
            """);
        cmd.Parameters.AddWithValue(cle);
        VenteDejaEncaissee vente;
        await using (var r = await cmd.ExecuteReaderAsync(ct))
        {
            if (!await r.ReadAsync(ct)) return null;
            vente = new VenteDejaEncaissee(r.GetInt64(0), r.GetString(1), r.GetDecimal(2), r.GetDecimal(3), r.GetDecimal(4),
                r.IsDBNull(5) ? null : CodesMetier.ModePaiementDepuisCode(r.GetString(5)), r.GetBoolean(6), PayeParAvoir: r.GetDecimal(7));
        }
        // Lignes enregistrées : comparées au panier renvoyé (contenu différent : refus)
        await using var lignes = db.CreateCommand("SELECT produit_id, lot_id, quantite, type_prestation_id FROM ligne_vente WHERE vente_id = $1 ORDER BY id");
        lignes.Parameters.AddWithValue(vente.VenteId);
        var liste = new List<LigneDejaEncaissee>();
        await using (var r = await lignes.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
                liste.Add(new LigneDejaEncaissee(r.IsDBNull(0) ? null : r.GetInt64(0), r.IsDBNull(1) ? null : r.GetInt64(1), r.GetInt32(2), r.IsDBNull(3) ? null : r.GetInt64(3)));
        return vente with { Lignes = liste };
    }

    private static async Task<object?> Scalaire(NpgsqlConnection cx, NpgsqlTransaction tx, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, cx, tx);
        return await cmd.ExecuteScalarAsync(ct);
    }

    private static NpgsqlParameter Valeur(object? valeur, NpgsqlDbType type) =>
        new() { Value = valeur ?? DBNull.Value, NpgsqlDbType = type };

    /// <summary>Message rendu quand la vente en attente reprise est désormais tenue par un autre poste.</summary>
    public const string MessageRepriseAilleurs =
        "Cette vente en attente a été reprise par un autre poste : elle n’est pas encaissée ici. Vérifiez la liste des ventes en attente.";

    /// <summary>
    /// Vente en attente reprise par ce poste, supprimée dans la transaction de la vente (le verrou de la ligne fait attendre une reprise
    /// simultanée). Tenue par un autre poste : refus ; déjà supprimée : rien.
    /// </summary>
    public static async Task TerminerRepriseAsync(NpgsqlConnection cx, NpgsqlTransaction tx, long reprise, string? poste, CancellationToken ct)
    {
        await using var lire = new NpgsqlCommand("SELECT reprise_poste FROM panier_attente WHERE id = $1 FOR UPDATE", cx, tx);
        lire.Parameters.AddWithValue(reprise);
        var tenant = await lire.ExecuteScalarAsync(ct);
        if (tenant is null) return;   // déjà supprimée
        if (tenant is not string p || !string.Equals(p.Trim(), poste?.Trim(), StringComparison.OrdinalIgnoreCase))
            throw new RegleMetierException(MessageRepriseAilleurs, "reprise_attente");
        await using var suppr = new NpgsqlCommand("DELETE FROM panier_attente WHERE id = $1", cx, tx);
        suppr.Parameters.AddWithValue(reprise);
        await suppr.ExecuteNonQueryAsync(ct);
    }
}
