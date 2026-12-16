-- =====================================================================
-- 141 -- Vente au détail, suite (script officine 257) : purge du miroir central d'un lot et d'une boîte qui ont encore des unités.
--   * lot : « épuisé » seulement sans boîte entière ET sans unité entamée (lot.unites_entamees) ; la date de référence est le dernier
--     mouvement de boîtes OU d'unités (une vente au détail après l'ouverture de la dernière boîte repousse la purge).
--   * boite : une boîte ouverte au détail (statut « entamee ») est encore en stock, jamais purgée.
--   cloud_miroir_regle redéfinie (définition du 073 reprise, seuls ces deux cas changent).
-- Aucune donnée existante modifiée. Retour : retour/141_conservation_lot_unites_entamees_retour.sql. Idempotent. A exécuter après 140 et
-- après 002_tables_miroir.sql régénéré (colonnes boite.unites_restantes et mouvement_detail.boite_id, script officine 257).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_miroir_regle(text)') IS NULL OR to_regclass('public.mouvement_detail') IS NULL
       OR NOT EXISTS (SELECT 1 FROM cloud_conservation_miroir WHERE nom_table = 'mouvement_detail') THEN
        RAISE EXCEPTION 'Passer 140_conservation_mouvement_detail.sql avant 141. Rien n''a été modifié.';
    END IF;
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'lot' AND column_name = 'unites_entamees') THEN
        RAISE EXCEPTION 'Miroir lot sans unites_entamees : repasser 002_tables_miroir.sql régénéré. Rien n''a été modifié.';
    END IF;
END $prerequis$;

CREATE OR REPLACE FUNCTION public.cloud_miroir_regle(p_table text, OUT mode text, OUT prefiltre text, OUT condition text, OUT reference text)
 RETURNS record
 LANGUAGE plpgsql
 IMMUTABLE
AS $function$
BEGIN
    mode := 'curseur'; condition := 'true';
    CASE p_table
    WHEN 'avoir_mouvement' THEN
        mode := 'patient'; prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'credit_mouvement' THEN
        prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
        condition := 'x.id <= (SELECT max(z.id) FROM credit_mouvement z WHERE z.officine_id = $OFF AND z.patient_id = x.patient_id AND z.solde_apres = 0 AND z.cree_le < $LIM)';
    WHEN 'vente' THEN
        prefiltre := 'x.date_vente < $LIM'; reference := 'x.date_vente';
        condition := $c$NOT EXISTS (SELECT 1 FROM credit_mouvement c WHERE c.officine_id = $OFF AND c.vente_id = x.id)
            AND NOT EXISTS (SELECT 1 FROM credit_imputation c WHERE c.officine_id = $OFF AND c.vente_id = x.id)
            AND NOT EXISTS (SELECT 1 FROM avoir_mouvement a WHERE a.officine_id = $OFF AND a.vente_id = x.id)
            AND NOT EXISTS (SELECT 1 FROM paiement p WHERE p.officine_id = $OFF AND p.vente_id = x.id AND p.mode = 'cheque'
                            AND NOT EXISTS (SELECT 1 FROM remise_cheque_paiement r JOIN remise_cheques m ON m.officine_id = r.officine_id AND m.id = r.remise_id
                                            WHERE r.officine_id = $OFF AND r.paiement_id = p.id AND cloud_conservation_instant(m.date_remise) < $LIM))
            AND NOT EXISTS (SELECT 1 FROM facture_client_ligne l WHERE l.officine_id = $OFF AND l.vente_id = x.id
                            AND coalesce(cloud_miroir_facture_soldee_le($OFF, l.facture_id) < $LIM, false) = false)
            AND (x.statut IS DISTINCT FROM 'validee' OR coalesce(x.part_organisme, 0) <= 0
                 OR EXISTS (SELECT 1 FROM bordereau_vente b WHERE b.officine_id = $OFF AND b.vente_id = x.id AND cloud_miroir_bordereau_solde_le($OFF, b.bordereau_id) < $LIM)
                 OR (x.bordereau_id IS NOT NULL AND cloud_miroir_bordereau_solde_le($OFF, x.bordereau_id) < $LIM)
                 OR EXISTS (SELECT 1 FROM facture_client_ligne l WHERE l.officine_id = $OFF AND l.vente_id = x.id AND cloud_miroir_facture_soldee_le($OFF, l.facture_id) < $LIM))$c$;
    WHEN 'paiement' THEN
        -- Script 073 : paiement SANS vente seulement (passe propre) ; un paiement de vente part avec sa vente
        prefiltre := 'x.vente_id IS NULL AND x.cree_le < $LIM'; reference := 'x.cree_le';
        condition := $c$NOT EXISTS (SELECT 1 FROM credit_mouvement c WHERE c.officine_id = $OFF AND c.patient_id = x.patient_id AND c.cree_le <= x.cree_le)
            AND NOT EXISTS (SELECT 1 FROM avoir_mouvement a WHERE a.officine_id = $OFF AND a.paiement_id = x.id)
            AND (x.mode IS DISTINCT FROM 'cheque'
                 OR EXISTS (SELECT 1 FROM remise_cheque_paiement r JOIN remise_cheques m ON m.officine_id = r.officine_id AND m.id = r.remise_id
                            WHERE r.officine_id = $OFF AND r.paiement_id = x.id AND cloud_conservation_instant(m.date_remise) < $LIM))$c$;
    WHEN 'bordereau' THEN
        prefiltre := 'x.statut = ''solde'' AND cloud_conservation_instant(x.date_envoi) < $LIM';
        reference := 'cloud_miroir_bordereau_solde_le($OFF, x.id)';
        condition := $c$cloud_miroir_bordereau_solde_le($OFF, x.id) < $LIM
            AND NOT EXISTS (SELECT 1 FROM bordereau_vente b JOIN vente v ON v.officine_id = b.officine_id AND v.id = b.vente_id WHERE b.officine_id = $OFF AND b.bordereau_id = x.id)$c$;
    WHEN 'facture_client' THEN
        prefiltre := 'cloud_conservation_instant(x.date_facture) < $LIM';
        reference := 'cloud_miroir_facture_soldee_le($OFF, x.id)';
        condition := $c$cloud_miroir_facture_soldee_le($OFF, x.id) < $LIM
            AND NOT EXISTS (SELECT 1 FROM facture_client_ligne l JOIN vente v ON v.officine_id = l.officine_id AND v.id = l.vente_id WHERE l.officine_id = $OFF AND l.facture_id = x.id)
            AND (x.facture_origine_id IS NULL OR NOT EXISTS (SELECT 1 FROM facture_client o WHERE o.officine_id = $OFF AND o.id = x.facture_origine_id))$c$;
    WHEN 'remise_cheques' THEN
        -- Script 073 : la remise attend TOUS ses paiements (de vente, ou sans vente purgés par leur propre passe)
        prefiltre := 'cloud_conservation_instant(x.date_remise) < $LIM'; reference := 'cloud_conservation_instant(x.date_remise)';
        condition := $c$NOT EXISTS (SELECT 1 FROM remise_cheque_paiement r JOIN paiement p ON p.officine_id = r.officine_id AND p.id = r.paiement_id
                                    WHERE r.officine_id = $OFF AND r.remise_id = x.id)$c$;
    WHEN 'session_caisse' THEN prefiltre := 'x.fermee_le < $LIM'; reference := 'x.fermee_le';
    WHEN 'lot' THEN
        -- Script 141 : vente au détail, un lot sans boîte entière mais avec des unités entamées reste ; le dernier mouvement
        -- compte aussi les mouvements d'unités (ventes au détail après l'ouverture de la dernière boîte)
        prefiltre := 'x.quantite_disponible <= 0 AND coalesce(x.unites_entamees, 0) <= 0';
        reference := $r$greatest((SELECT max(m.cree_le) FROM mouvement_stock m WHERE m.officine_id = $OFF AND m.lot_id = x.id),
            (SELECT max(d.cree_le) FROM mouvement_detail d WHERE d.officine_id = $OFF AND d.lot_id = x.id))$r$;
        condition := $c$greatest((SELECT max(m.cree_le) FROM mouvement_stock m WHERE m.officine_id = $OFF AND m.lot_id = x.id),
            (SELECT max(d.cree_le) FROM mouvement_detail d WHERE d.officine_id = $OFF AND d.lot_id = x.id)) < $LIM
            AND NOT EXISTS (SELECT 1 FROM mouvement_stock m WHERE m.officine_id = $OFF AND m.lot_id = x.id AND m.cree_le IS NULL)$c$;
    WHEN 'boite' THEN
        prefiltre := 'x.statut IS DISTINCT FROM ''en_stock'' AND x.statut IS DISTINCT FROM ''entamee''';   -- 141 : boîte ouverte au détail gardée
        reference := 'greatest(x.scannee_le, (SELECT max(e.cree_le) FROM boite_evenement e WHERE e.officine_id = $OFF AND e.boite_id = x.id))';
        condition := 'greatest(x.scannee_le, (SELECT max(e.cree_le) FROM boite_evenement e WHERE e.officine_id = $OFF AND e.boite_id = x.id)) < $LIM';
    WHEN 'mouvement_stock' THEN prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'commande_fournisseur' THEN prefiltre := 'x.date_commande < $LIM'; reference := 'x.date_commande';
    WHEN 'reception' THEN
        prefiltre := 'x.date_reception < $LIM';
        reference := $c$greatest(x.date_reception, (SELECT max(cloud_conservation_instant(g.date_reglement)) FROM reglement_facture f
            JOIN reglement_fournisseur g ON g.officine_id = f.officine_id AND g.id = f.reglement_id WHERE f.officine_id = $OFF AND f.reception_id = x.id AND g.statut = 'valide'))$c$;
        condition := $c$coalesce(x.montant_ttc, 0) - coalesce((SELECT sum(f.montant) FROM reglement_facture f JOIN reglement_fournisseur g ON g.officine_id = f.officine_id AND g.id = f.reglement_id
                                                           WHERE f.officine_id = $OFF AND f.reception_id = x.id AND g.statut = 'valide'), 0) <= 0
            AND coalesce((SELECT max(cloud_conservation_instant(g.date_reglement)) FROM reglement_facture f JOIN reglement_fournisseur g ON g.officine_id = f.officine_id AND g.id = f.reglement_id
                          WHERE f.officine_id = $OFF AND f.reception_id = x.id AND g.statut = 'valide'), '-infinity') < $LIM$c$;
    WHEN 'reglement_fournisseur' THEN
        prefiltre := 'cloud_conservation_instant(x.date_reglement) < $LIM'; reference := 'cloud_conservation_instant(x.date_reglement)';
        condition := $c$NOT EXISTS (SELECT 1 FROM reglement_facture f JOIN reception r ON r.officine_id = f.officine_id AND r.id = f.reception_id
                                    WHERE f.officine_id = $OFF AND f.reglement_id = x.id)$c$;
    WHEN 'retour_fournisseur' THEN prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'fournisseur_mouvement' THEN prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'mouvement_tresorerie' THEN prefiltre := 'cloud_conservation_instant(x.date_mouvement) < $LIM'; reference := 'cloud_conservation_instant(x.date_mouvement)';
    WHEN 'paiement_effet' THEN prefiltre := 'cloud_conservation_instant(x.date_paiement) < $LIM'; reference := 'cloud_conservation_instant(x.date_paiement)';
    WHEN 'remboursement_titulaire' THEN prefiltre := 'cloud_conservation_instant(x.date_remboursement) < $LIM'; reference := 'cloud_conservation_instant(x.date_remboursement)';
    WHEN 'utilisation_financement' THEN prefiltre := 'cloud_conservation_instant(x.date_usage) < $LIM'; reference := 'cloud_conservation_instant(x.date_usage)';
    WHEN 'pret_bancaire' THEN
        prefiltre := 'cloud_conservation_instant(x.date_pret) < $LIM';
        reference := $c$greatest(cloud_conservation_instant(x.date_pret),
            (SELECT max(cloud_conservation_instant(e.date_echeance)) FROM echeance_pret e WHERE e.officine_id = $OFF AND e.pret_id = x.id),
            (SELECT max(cloud_conservation_instant(p.date_paiement)) FROM echeance_pret e JOIN paiement_echeance_pret p ON p.officine_id = e.officine_id AND p.echeance_id = e.id
             WHERE e.officine_id = $OFF AND e.pret_id = x.id),
            (SELECT max(cloud_conservation_instant(r.date_paiement)) FROM remboursement_anticipe_pret r WHERE r.officine_id = $OFF AND r.pret_id = x.id))$c$;
        condition := reference || ' < $LIM';
    WHEN 'inventaire' THEN prefiltre := 'x.termine_le < $LIM'; reference := 'x.termine_le';
    WHEN 'campagne_inventaire' THEN prefiltre := 'x.cloture_le < $LIM'; reference := 'x.cloture_le';
    -- Registre : règle gardée pour une réactivation (gardé au catalogue par le script 073, durée légale À VÉRIFIER)
    WHEN 'registre_psychotrope' THEN prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'forcage_alerte_psychotrope' THEN prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'alerte' THEN
        prefiltre := 'x.statut IN (''traitee'', ''resolue'') AND greatest(x.cree_le, x.traitee_le, x.mise_a_jour_le) < $LIM';
        reference := 'greatest(x.cree_le, x.traitee_le, x.mise_a_jour_le)';
    WHEN 'alerte_surveillance' THEN
        prefiltre := 'x.statut = ''traitee'' AND greatest(x.cree_le, x.traitee_le, x.mise_a_jour_le) < $LIM';
        reference := 'greatest(x.cree_le, x.traitee_le, x.mise_a_jour_le)';
    WHEN 'connexion_employe' THEN prefiltre := 'x.cree_le < $LIM'; reference := 'x.cree_le';
    WHEN 'demande_patient' THEN
        prefiltre := 'x.statut IN (''servie'', ''annulee'') AND greatest(x.cree_le, x.prevenu_le, x.cloture_le) < $LIM';
        reference := 'greatest(x.cree_le, x.prevenu_le, x.cloture_le)';
    WHEN 'journal_sauvegarde' THEN prefiltre := 'greatest(x.debut, x.fin) < $LIM'; reference := 'greatest(x.debut, x.fin)';
    WHEN 'sync_ordre_resultat' THEN
        mode := 'direct'; prefiltre := 'x.statut IS DISTINCT FROM ''a_confirmer'' AND x.traite_le < $LIM'; reference := 'x.traite_le';
    WHEN 'remise_automatique' THEN
        -- Script 073 : fin réelle (arrêt anticipé compris, jour d'Algérie) ; une remise en cours ou à venir finit après la limite
        prefiltre := 'cloud_conservation_instant(LEAST(x.date_fin, (x.arretee_le AT TIME ZONE ''Africa/Algiers'')::date)) < $LIM';
        reference := 'cloud_conservation_instant(LEAST(x.date_fin, (x.arretee_le AT TIME ZONE ''Africa/Algiers'')::date))';
    WHEN 'rupture_grossiste' THEN
        -- Script 073 : rupture terminée ; en cours (fin vide) jamais purgée
        prefiltre := 'x.fin < $LIM'; reference := 'x.fin';
    ELSE
        RAISE EXCEPTION 'Table mère sans règle de conservation : %', p_table USING ERRCODE = 'P0001';
    END CASE;
END $function$
;
