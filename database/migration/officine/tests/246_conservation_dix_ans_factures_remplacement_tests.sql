-- =====================================================================
-- Tests du script 246 (conservation 10 ans, plus de nouvelle version de facture) et de son retour, en transaction ANNULÉE, depuis
-- la racine du dépôt, sur une base où les scripts 001 à 243 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/246_conservation_dix_ans_factures_remplacement_tests.sql
-- Aller, retour, retour, aller, aller.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../246_conservation_dix_ans_factures_remplacement.sql
\ir ../retour/246_conservation_dix_ans_factures_remplacement_retour.sql
\ir ../retour/246_conservation_dix_ans_factures_remplacement_retour.sql
DO $$
BEGIN
    ASSERT to_regprocedure('public.facture_version_interdite()') IS NULL, 'retour : fonction retirée';
    ASSERT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_parametre_fiscal_conservation'
                   AND pg_get_constraintdef(oid) LIKE '%conservation_annees >= 6)%'), 'retour : minimum 6';
END $$;
\ir ../246_conservation_dix_ans_factures_remplacement.sql
\ir ../246_conservation_dix_ans_factures_remplacement.sql

DO $$
DECLARE v_f bigint;
BEGIN
    ASSERT (SELECT conservation_annees FROM parametre_fiscal WHERE id = 1) >= 10, 'conservation au moins 10 ans';
    ASSERT (SELECT column_default FROM information_schema.columns WHERE table_name = 'parametre_fiscal' AND column_name = 'conservation_annees') = '10',
        'défaut 10';
    BEGIN
        PERFORM set_config('pharma.reglage_central', 'on', true);
        UPDATE parametre_fiscal SET conservation_annees = 9 WHERE id = 1;
        ASSERT false, '9 ans refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    UPDATE parametre_fiscal SET conservation_annees = 30 WHERE id = 1;
    UPDATE parametre_fiscal SET conservation_annees = 10 WHERE id = 1;
    SELECT id INTO v_f FROM facture_client WHERE type = 'facture' LIMIT 1;
    IF v_f IS NOT NULL THEN
        BEGIN
            INSERT INTO facture_client_version (facture_id, version, contenu, utilisateur_id)
            SELECT v_f, 999, '{}'::jsonb, (SELECT id FROM utilisateur LIMIT 1);
            ASSERT false, 'nouvelle version refusée';
        EXCEPTION WHEN raise_exception THEN NULL;
        END;
    END IF;
END $$;

\echo 'Tests 246 : tous réussis (transaction annulée)'
ROLLBACK;
