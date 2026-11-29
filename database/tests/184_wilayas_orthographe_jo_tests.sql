-- =====================================================================
-- Tests du script 184 (orthographe de deux wilayas alignée sur le JO) et de son retour arrière, en transaction ANNULÉE, depuis la
-- racine du dépôt, après 183 :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/184_wilayas_orthographe_jo_tests.sql
-- Noms du JO posés, rejeu sans effet, nom de la wilaya égal à celui de sa première commune ; retour, puis aller.
-- =====================================================================
BEGIN;

\ir ../migration/184_wilayas_orthographe_jo.sql
\ir ../migration/184_wilayas_orthographe_jo.sql
SELECT (SELECT nom FROM wilaya WHERE code = '65') = 'Aïn Ouessara' AND (SELECT nom FROM wilaya WHERE code = '68') = 'Bou Saada'
   AND EXISTS (SELECT 1 FROM commune WHERE wilaya_code = '65' AND nom = 'Aïn Ouessara')
   AND EXISTS (SELECT 1 FROM commune WHERE wilaya_code = '68' AND nom = 'Bou Saada') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'orthographe du JO attendue pour les wilayas 65 et 68 (comme leur commune chef-lieu)'; END $$;
\endif

\ir ../migration/retour/184_wilayas_orthographe_jo_retour.sql
SELECT (SELECT nom FROM wilaya WHERE code = '65') = 'Aïn Oussera' AND (SELECT nom FROM wilaya WHERE code = '68') = 'Bou Saâda' AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour remet les anciens noms'; END $$;
\endif
\ir ../migration/184_wilayas_orthographe_jo.sql
SELECT (SELECT nom FROM wilaya WHERE code = '65') = 'Aïn Ouessara' AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour'; END $$;
\endif

\echo 'Tests 184 : OK (transaction annulée)'
ROLLBACK;
