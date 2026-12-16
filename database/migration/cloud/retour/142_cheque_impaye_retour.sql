-- =====================================================================
-- Retour du script 142 : définition du 141 (sans chèque impayé) et classement de conservation retiré. Les miroirs cheque_impaye
-- et cheque_impaye_vente restent (002_tables_miroir.sql) ; idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

CREATE OR REPLACE FUNCTION public.cloud_miroir_credit_accorde(p_off uuid, p_vente bigint) RETURNS numeric
    LANGUAGE sql STABLE
    AS $$
    WITH v AS (SELECT x.statut, x.patient_id FROM vente x WHERE x.officine_id = p_off AND x.id = p_vente),
         r AS (SELECT coalesce(sum(rc.dette_avoir_retenu), 0) AS retenue, coalesce(sum(rc.montant_rembourse), 0) AS rembourse
               FROM retour_client rc WHERE rc.officine_id = p_off AND rc.vente_id = p_vente),
         m AS (SELECT coalesce((SELECT sum(p.montant) FROM paiement p WHERE p.officine_id = p_off AND p.vente_id = p_vente AND p.mode = 'credit'), 0)
                    + coalesce((SELECT sum(g.montant_patient) FROM regularisation_part_organisme g WHERE g.officine_id = p_off AND g.vente_id = p_vente
                                AND g.sort = 'charge_patient' AND g.statut = 'active'), 0)
                    + coalesce((SELECT sum(b.montant_rejete) FROM bordereau_vente b WHERE b.officine_id = p_off AND b.vente_id = p_vente AND b.suite = 'patient'), 0)
                    + (SELECT retenue FROM r) AS montant,
                      EXISTS (SELECT 1 FROM paiement p WHERE p.officine_id = p_off AND p.vente_id = p_vente AND p.mode = 'credit') AS a_credit)
    SELECT greatest(coalesce(CASE
        WHEN v.patient_id IS NULL THEN 0
        WHEN v.statut = 'validee' THEN m.montant - CASE WHEN m.a_credit THEN (SELECT rembourse FROM r)
            ELSE coalesce((SELECT sum(rl.montant_regularisation) FROM retour_client rc JOIN retour_client_ligne rl ON rl.officine_id = rc.officine_id AND rl.retour_id = rc.id
                           WHERE rc.officine_id = p_off AND rc.vente_id = p_vente), 0) END
        WHEN v.statut = 'annulee' THEN (SELECT retenue FROM r)
        ELSE 0 END, 0), 0)
    FROM v, m
$$;

DELETE FROM cloud_conservation_miroir WHERE nom_table IN ('cheque_impaye', 'cheque_impaye_vente');
DO $appliquer$ BEGIN PERFORM cloud_conservation_miroir_appliquer(); END $appliquer$;
