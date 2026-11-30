-- =====================================================================
-- Tests du script 180 (référentiel des daïras et des communes, régions) et de son retour arrière, en transaction ANNULÉE, depuis la
-- racine du dépôt, après 179 :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/180_referentiel_dairas_communes_tests.sql
-- 1 541 communes dans les 69 wilayas (article 3 de la loi 26-06), 548 daïras, 5 régions ; nombre de communes des wilayas créées en
-- 2026 conforme au JO ; deux communes à daïra à confirmer ; rejeu sans doublon ; aller, retour, aller.
-- =====================================================================
BEGIN;

\ir ../migration/180_referentiel_dairas_communes.sql
\ir ../migration/180_referentiel_dairas_communes.sql

SELECT (SELECT count(*) FROM commune) = 1541 AND (SELECT count(DISTINCT wilaya_code) FROM commune) = 69
   AND (SELECT count(*) FROM daira) = 548 AND (SELECT count(*) FROM region) = 5 AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION '1 541 communes, 69 wilayas, 548 daïras et 5 régions attendus'; END $$;
\endif
-- Nombre de communes des wilayas créées en 2026 (JO n° 25, articles 52 bis 10 à 52 bis 20) et de quelques wilayas mères
SELECT bool_and(n = attendu) AS ok FROM (
    SELECT w.code, w.attendu, (SELECT count(*) FROM commune c WHERE c.wilaya_code = w.code) AS n
    FROM (VALUES ('59', 12), ('60', 8), ('61', 5), ('62', 4), ('63', 4), ('64', 6), ('65', 10), ('66', 8), ('67', 21), ('68', 23), ('69', 7),
                 ('03', 12), ('05', 53), ('26', 43), ('32', 15)) w(code, attendu)) x \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'nombre de communes par wilaya différent du JO 2026'; END $$;
\endif
SELECT (SELECT string_agg(nom, ',' ORDER BY nom) FROM commune WHERE daira_a_confirmer) = 'El Aricha,El Gor'
   AND NOT EXISTS (SELECT 1 FROM commune c JOIN daira d ON d.id = c.daira_id WHERE d.wilaya_code <> c.wilaya_code) AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'daïras : deux communes à confirmer, et jamais une daïra d''une autre wilaya'; END $$;
\endif
SELECT NOT EXISTS (SELECT 1 FROM wilaya WHERE region_code IS NULL AND code ~ '^[0-9]{2}$' AND code::int <= 69)
   AND (SELECT string_agg(region_code || '=' || n, ',' ORDER BY region_code) FROM (SELECT region_code, count(*) n FROM wilaya WHERE code::int <= 69 GROUP BY 1) x)
       = 'centre=10,est=8,hauts_plateaux=24,ouest=7,sud=20' AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'régions : 69 wilayas rattachées (centre 10, est 8, hauts plateaux 24, ouest 7, sud 20)'; END $$;
\endif
SELECT (SELECT wilaya_code FROM commune WHERE nom = 'Tabelbala') = '52' AND (SELECT wilaya_code FROM commune WHERE nom = 'El Borma') = '55' AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'Tabelbala (52) et El Borma (55) : rangement du JO 2019'; END $$;
\endif

-- Retour arrière (rejouable), puis aller de nouveau
\ir ../migration/retour/180_referentiel_dairas_communes_retour.sql
\ir ../migration/retour/180_referentiel_dairas_communes_retour.sql
SELECT to_regclass('public.commune') IS NULL AND to_regclass('public.daira') IS NULL AND to_regclass('public.region') IS NULL
   AND NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'pharmacie' AND column_name = 'commune_id') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour doit tout retirer'; END $$;
\endif
\ir ../migration/180_referentiel_dairas_communes.sql
SELECT (SELECT count(*) FROM commune) = 1541 AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour : 1 541 communes attendues'; END $$;
\endif

-- Revue de code du 2026-11-30, n° 77 : une commune retirée (ordre du serveur central, ligne inutilisée) ne revient pas au rejeu
DELETE FROM commune WHERE id = (SELECT max(c.id) FROM commune c WHERE NOT EXISTS (SELECT 1 FROM pharmacie p WHERE p.commune_id = c.id));
\ir ../migration/180_referentiel_dairas_communes.sql
SELECT (SELECT count(*) FROM commune) = 1540 AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'commune retirée revenue au rejeu du script 180 (revue n° 77)'; END $$;
\endif
\echo 'Tests 180 : OK (transaction annulée)'
ROLLBACK;
