-- =====================================================================
-- Tests du script 054 (orthographe de deux wilayas du référentiel de référence alignée sur le JO), en transaction ANNULÉE :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/054_ref_wilayas_orthographe_jo_tests.sql
-- =====================================================================
SET client_encoding = 'UTF8';
BEGIN;

DO $$ BEGIN
    ASSERT (SELECT nom FROM ref_wilaya WHERE code = '65') = 'Aïn Ouessara', 'wilaya 65 : orthographe du JO';
    ASSERT (SELECT nom FROM ref_wilaya WHERE code = '68') IN ('Bou Saada', 'Bou Saâda'), 'wilaya 68 : « Bou Saâda » au décret 26-206 après le script central 135';
    ASSERT EXISTS (SELECT 1 FROM ref_commune WHERE wilaya_code = '65' AND nom = 'Aïn Ouessara'), 'même orthographe que la commune chef-lieu';
END $$;

\echo 'Tests 054 : tous réussis (transaction annulée)'
ROLLBACK;
