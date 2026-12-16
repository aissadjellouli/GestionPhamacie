-- =====================================================================
-- Tests du script central 142 (chèque client revenu impayé) et de son retour, en transaction ANNULÉE, sur une base où les scripts
-- centraux jusqu'au 142 sont passés (002_tables_miroir.sql régénéré après le script officine 258) :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/142_cheque_impaye_tests.sql
-- Retour ×2 puis aller ×2 ; crédit d'une vente avec un chèque impayé ; conservation (gardés).
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

SET client_min_messages = warning;
\ir ../retour/142_cheque_impaye_retour.sql
\ir ../retour/142_cheque_impaye_retour.sql

DO $$
BEGIN
    ASSERT pg_get_functiondef('cloud_miroir_credit_accorde(uuid, bigint)'::regprocedure) !~ 'cheque_impaye_vente', 'retour : crédit du 141';
    ASSERT NOT EXISTS (SELECT 1 FROM cloud_conservation_miroir WHERE nom_table LIKE 'cheque_impaye%'), 'retour : classement retiré';
END $$;

\ir ../142_cheque_impaye.sql
\ir ../142_cheque_impaye.sql

DO $$
BEGIN
    ASSERT pg_get_functiondef('cloud_miroir_credit_accorde(uuid, bigint)'::regprocedure) ~ 'cheque_impaye_vente', 'crédit : chèque impayé compté';
    ASSERT pg_get_functiondef('cloud_miroir_credit_accorde(uuid, bigint)'::regprocedure) ~ 'bordereau_vente', 'crédit : sommes du 141 gardées';
    ASSERT (SELECT count(*) FROM cloud_conservation_miroir WHERE nom_table IN ('cheque_impaye', 'cheque_impaye_vente') AND regle = 'garde') = 2,
        'impayés gardés';
    RAISE NOTICE 'Tests 142 : OK';
END $$;

ROLLBACK;
\echo 'Tests du script central 142 : tous réussis (transaction annulée)'
