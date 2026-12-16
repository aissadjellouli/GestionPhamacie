-- =====================================================================
-- Retour du script 258 (chèque client). A n'utiliser qu'avant toute déclaration d'impayé : refusé si un chèque impayé existe
-- (sa dette resterait sans origine). Les colonnes du chèque sur paiement sont retirées avec leurs valeurs (n°, banque, date,
-- tireur des chèques reçus depuis le 258) : confirmer avec le titulaire avant de le passer.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $garde$
DECLARE
    v_impayes boolean := false;
BEGIN
    IF to_regclass('public.cheque_impaye') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM cheque_impaye)' INTO v_impayes;
    END IF;
    IF v_impayes OR EXISTS (SELECT 1 FROM credit_mouvement WHERE type = 'cheque_impaye') THEN
        RAISE EXCEPTION 'Des chèques impayés sont enregistrés : retour du 258 refusé. Rien n''a été modifié.';
    END IF;
END $garde$;

-- Vues : définitions du script 257 (sans chèque impayé), recopiées du 258 sans les ajouts
DO $vues$
DECLARE
    v_def text;
BEGIN
    IF to_regclass('public.cheque_impaye_vente') IS NULL THEN RETURN; END IF;
    v_def := pg_get_viewdef('v_credit_accorde'::regclass, true);
    v_def := replace(v_def, ' + COALESCE(( SELECT sum(ci.montant) AS sum
                   FROM cheque_impaye_vente ci
                  WHERE ci.vente_id = v.id), 0::numeric)', '');
    EXECUTE 'CREATE OR REPLACE VIEW v_credit_accorde AS ' || v_def;
    v_def := pg_get_viewdef('v_mouvement_tresorerie'::regclass, true);
    v_def := left(v_def, strpos(v_def, E'UNION ALL\n SELECT r.compte_id,\n    c.date_rejet') - 1);
    EXECUTE 'CREATE OR REPLACE VIEW v_mouvement_tresorerie AS ' || rtrim(v_def);
END $vues$;

DELETE FROM sync_table WHERE nom_table IN ('cheque_impaye', 'cheque_impaye_vente');
UPDATE sync_table SET colonnes_exclues = '{cle_idempotence}' WHERE nom_table = 'paiement';
DROP TABLE IF EXISTS cheque_impaye_vente;
DROP TABLE IF EXISTS cheque_impaye;

ALTER TABLE credit_mouvement DROP CONSTRAINT IF EXISTS credit_mouvement_type_check;
ALTER TABLE credit_mouvement ADD CONSTRAINT credit_mouvement_type_check CHECK (type = ANY (ARRAY['ouverture', 'reprise',
    'vente_credit', 'remboursement', 'retour', 'annulation', 'correction']));

ALTER TABLE paiement DROP CONSTRAINT IF EXISTS ck_paiement_cheque_complet;
ALTER TABLE paiement DROP CONSTRAINT IF EXISTS ck_paiement_cheque_champs;
ALTER TABLE paiement DROP COLUMN IF EXISTS cheque_tireur;
ALTER TABLE paiement DROP COLUMN IF EXISTS cheque_date;
ALTER TABLE paiement DROP COLUMN IF EXISTS cheque_banque;
ALTER TABLE paiement DROP COLUMN IF EXISTS cheque_numero;

DO $$ BEGIN PERFORM sync_installer_declencheurs(); END $$;
