-- =====================================================================
-- Tests du script 184 (orthographe de deux wilayas alignée sur le JO) et de son retour arrière, en transaction ANNULÉE, depuis la
-- racine du dépôt, après 183 :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/184_wilayas_orthographe_jo_tests.sql
-- Noms du JO posés, rejeu sans effet, nom de la wilaya égal à celui de sa première commune ; retour, puis aller.
-- =====================================================================
BEGIN;

\ir ../184_wilayas_orthographe_jo.sql
\ir ../184_wilayas_orthographe_jo.sql
-- Wilaya 68 : plus touchée par le 184 (décret 26-206 : « Bou Saâda », script 249, 2026-12-13)
SELECT (SELECT nom FROM wilaya WHERE code = '65') = 'Aïn Ouessara'
   AND EXISTS (SELECT 1 FROM commune WHERE wilaya_code = '65' AND nom = 'Aïn Ouessara') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'orthographe du JO attendue pour la wilaya 65 (comme sa commune chef-lieu)'; END $$;
\endif

\ir ../retour/184_wilayas_orthographe_jo_retour.sql
SELECT (SELECT nom FROM wilaya WHERE code = '65') = 'Aïn Oussera' AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour remet les anciens noms'; END $$;
\endif
\ir ../184_wilayas_orthographe_jo.sql
SELECT (SELECT nom FROM wilaya WHERE code = '65') = 'Aïn Ouessara' AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour'; END $$;
\endif

\echo 'Tests 184 : OK (transaction annulée)'
ROLLBACK;
