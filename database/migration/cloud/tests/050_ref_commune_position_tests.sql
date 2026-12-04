-- =====================================================================
-- Tests du script 050 (position du centre de chaque commune au central), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/050_ref_commune_position_tests.sql
-- 1 541 positions, sources réparties comme dans le script local 182, aucun droit direct.
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT (SELECT count(*) FROM ref_commune WHERE latitude IS NOT NULL) = 1541, '1 541 positions';
    ASSERT (SELECT string_agg(position_source || '=' || n, ',' ORDER BY position_source) FROM (SELECT position_source, count(*) n FROM ref_commune GROUP BY 1) x)
         = 'daïra (approché)=30,GeoNames=1274,GeoNames (nom proche)=214,wilaya (approché)=23', 'sources identiques au script local 182';
    ASSERT NOT has_table_privilege('pharma_cloud_ecrans', 'ref_commune', 'SELECT'), 'référentiel : aucun droit direct';
END $$;

\echo 'Tests 050 : tous réussis (transaction annulée)'
ROLLBACK;
