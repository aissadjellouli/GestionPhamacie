-- =====================================================================
-- Tests du script 239 (réglage « Les officines du groupe peuvent voir tout mon stock ») et de son retour arrière, en transaction
-- ANNULÉE, depuis la racine du dépôt, sur une base où les scripts 001 à 238 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/239_reseau_voir_tout_stock_groupe_tests.sql
-- Aller, retour, aller (deux fois chacun) ; désactivé par défaut ; permis pour le groupe seulement ; la ligne part au central
-- (table montante).
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../239_reseau_voir_tout_stock_groupe.sql
\ir ../retour/239_reseau_voir_tout_stock_groupe_retour.sql
\ir ../retour/239_reseau_voir_tout_stock_groupe_retour.sql
DO $$
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'reseau_adhesion' AND column_name = 'voir_tout_stock'), 'retour : réglage retiré';
END $$;
\ir ../239_reseau_voir_tout_stock_groupe.sql
\ir ../239_reseau_voir_tout_stock_groupe.sql

DO $$
BEGIN
    ASSERT (SELECT count(*) FROM pg_constraint WHERE conname = 'ck_reseau_adhesion_voir_tout_stock') = 1, 'contrainte posée une fois';
    ASSERT NOT EXISTS (SELECT 1 FROM reseau_adhesion WHERE voir_tout_stock), 'désactivé par défaut';
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'reseau_adhesion') = 'montante', 'table montante (part au central)';
    BEGIN
        UPDATE reseau_adhesion SET voir_tout_stock = true WHERE cercle = 'zone';
        ASSERT false, 'hors groupe : refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    UPDATE reseau_adhesion SET voir_tout_stock = true WHERE cercle = 'groupe';
    ASSERT (SELECT voir_tout_stock FROM reseau_adhesion WHERE cercle = 'groupe'), 'groupe : permis';
END $$;

\echo 'Tests 239 : tous réussis (transaction annulée)'
ROLLBACK;
