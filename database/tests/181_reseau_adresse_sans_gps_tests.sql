-- =====================================================================
-- Tests du script 181 (coordonnées GPS retirées) et de son retour arrière, en transaction ANNULÉE, depuis la racine du dépôt, après 180 :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/181_reseau_adresse_sans_gps_tests.sql
-- Colonnes et contrainte retirées, rejeu sans erreur, adresse gardée ; retour (colonnes recréées vides), puis aller de nouveau.
-- =====================================================================
BEGIN;

\ir ../migration/181_reseau_adresse_sans_gps.sql
\ir ../migration/181_reseau_adresse_sans_gps.sql
SELECT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'pharmacie' AND column_name IN ('latitude', 'longitude'))
   AND NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_pharmacie_coordonnees')
   AND EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'pharmacie' AND column_name = 'adresse') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'coordonnées retirées, adresse gardée'; END $$;
\endif

\ir ../migration/retour/181_reseau_adresse_sans_gps_retour.sql
\ir ../migration/retour/181_reseau_adresse_sans_gps_retour.sql
SELECT (SELECT count(*) FROM information_schema.columns WHERE table_name = 'pharmacie' AND column_name IN ('latitude', 'longitude')) = 2
   AND EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_pharmacie_coordonnees') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour recrée les deux colonnes et la contrainte'; END $$;
\endif
\ir ../migration/181_reseau_adresse_sans_gps.sql
SELECT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'pharmacie' AND column_name IN ('latitude', 'longitude')) AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour : coordonnées retirées'; END $$;
\endif

\echo 'Tests 181 : OK (transaction annulée)'
ROLLBACK;
