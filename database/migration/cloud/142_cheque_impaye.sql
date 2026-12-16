-- =====================================================================
-- 142 -- Chèque client revenu impayé (script officine 258) au central :
--   * cloud_miroir_credit_accorde : le crédit d'une vente compte aussi la dette d'un chèque impayé rattachée à elle
--     (miroir cheque_impaye_vente), comme v_credit_accorde à l'officine (définition du dernier script reprise, une somme de plus).
--   * cloud_conservation_miroir : cheque_impaye et cheque_impaye_vente gardés (jamais purgés : dette d'un patient).
-- Aucune donnée existante modifiée. Retour : retour/142_cheque_impaye_retour.sql. Idempotent. A exécuter après 141 et après
-- 002_tables_miroir.sql régénéré (miroirs cheque_impaye et cheque_impaye_vente).
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regprocedure('public.cloud_miroir_credit_accorde(uuid, bigint)') IS NULL OR to_regclass('public.cloud_conservation_miroir') IS NULL
       OR NOT EXISTS (SELECT 1 FROM cloud_conservation_miroir WHERE nom_table = 'mouvement_detail') THEN
        RAISE EXCEPTION 'Passer 141_conservation_lot_unites_entamees.sql avant 142. Rien n''a été modifié.';
    END IF;
    IF to_regclass('public.cheque_impaye_vente') IS NULL OR to_regclass('public.cheque_impaye') IS NULL THEN
        RAISE EXCEPTION 'Miroirs cheque_impaye absents : repasser 002_tables_miroir.sql régénéré (script officine 258). Rien n''a été modifié.';
    END IF;
END $prerequis$;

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
                    + coalesce((SELECT sum(ci.montant) FROM cheque_impaye_vente ci WHERE ci.officine_id = p_off AND ci.vente_id = p_vente), 0)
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

INSERT INTO cloud_conservation_miroir (nom_table, regle, mere, lien, ordre, colonne_date, motif) VALUES
    ('cheque_impaye', 'garde', NULL, NULL, NULL, NULL, 'dette d''un patient née d''un chèque impayé (script officine 258 ; classé au script 142)'),
    ('cheque_impaye_vente', 'garde', NULL, NULL, NULL, NULL, 'part de cette dette rattachée à une vente (script officine 258 ; classé au script 142)')
ON CONFLICT (nom_table) DO UPDATE SET regle = EXCLUDED.regle, mere = EXCLUDED.mere, lien = EXCLUDED.lien, ordre = EXCLUDED.ordre,
    colonne_date = EXCLUDED.colonne_date, motif = EXCLUDED.motif;
DO $appliquer$ BEGIN PERFORM cloud_conservation_miroir_appliquer(); END $appliquer$;
