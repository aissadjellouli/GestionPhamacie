-- =====================================================================
-- Tests du script 182 (position du centre de chaque commune) et de son retour arrière, en transaction ANNULÉE, depuis la racine du
-- dépôt, après 181 :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/182_commune_position_tests.sql
-- 1 541 communes positionnées, sources réparties, positions dans l'Algérie, Kouba près d'Alger ; rejeu sans changement ; retour, aller.
-- =====================================================================
BEGIN;

\ir ../migration/182_commune_position.sql
\ir ../migration/182_commune_position.sql
SELECT (SELECT count(*) FROM commune WHERE latitude IS NOT NULL) = 1541
   AND (SELECT string_agg(position_source || '=' || n, ',' ORDER BY position_source) FROM (SELECT position_source, count(*) n FROM commune GROUP BY 1) x)
       = 'daïra (approché)=30,GeoNames=1274,GeoNames (nom proche)=214,wilaya (approché)=23' AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION '1 541 positions attendues (1 274 GeoNames, 214 nom proche, 30 daïra, 23 wilaya)'; END $$;
\endif
-- Kouba (wilaya 16) à moins de 15 km du centre d'Alger (36,75 ; 3,06)
SELECT (SELECT 6371 * 2 * asin(sqrt(power(sin(radians(latitude - 36.75) / 2), 2)
        + cos(radians(36.75)) * cos(radians(latitude)) * power(sin(radians(longitude - 3.06) / 2), 2)))
        FROM commune WHERE wilaya_code = '16' AND nom = 'Kouba') < 15 AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'Kouba : position invraisemblable'; END $$;
\endif

\ir ../migration/retour/182_commune_position_retour.sql
\ir ../migration/retour/182_commune_position_retour.sql
SELECT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'commune' AND column_name IN ('latitude', 'longitude', 'position_source')) AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour doit retirer les trois colonnes'; END $$;
\endif
\ir ../migration/182_commune_position.sql
SELECT (SELECT count(*) FROM commune WHERE latitude IS NOT NULL) = 1541 AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour : 1 541 positions'; END $$;
\endif

\echo 'Tests 182 : OK (transaction annulée)'
ROLLBACK;
