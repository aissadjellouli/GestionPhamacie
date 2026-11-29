-- =====================================================================
-- Tests du script 185 (commentaires de la localisation de la pharmacie), de son retour arrière et de la garde de rejeu du script 178,
-- en transaction ANNULÉE, depuis la racine du dépôt, après 184 :
--   psql -U pharma_app -d <base jetable> -v ON_ERROR_STOP=1 -f database/tests/185_reseau_commentaires_localisation_tests.sql
-- Plus aucun commentaire « coordonnées » ; rejouer le 178 après le 181 et le 185 ne remet ni les colonnes GPS ni les anciens
-- commentaires ; retour (anciens commentaires), puis aller.
-- =====================================================================
BEGIN;

\ir ../migration/185_reseau_commentaires_localisation.sql
\ir ../migration/185_reseau_commentaires_localisation.sql
SELECT NOT EXISTS (SELECT 1 FROM pg_description d JOIN pg_attribute a ON a.attrelid = d.objoid AND a.attnum = d.objsubid
                   WHERE d.objoid = 'pharmacie'::regclass AND a.attname IN ('wilaya_code', 'commune') AND d.description ILIKE '%coordonn%') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aucun commentaire de pharmacie.wilaya_code ou commune ne doit parler de coordonnées'; END $$;
\endif

-- Rejeu du 178 sur une base plus récente (181 et 185 passés) : ni colonnes GPS, ni contrainte, ni ancien commentaire
\ir ../migration/178_reseau_officines_socle.sql
SELECT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'pharmacie' AND column_name IN ('latitude', 'longitude'))
       AND NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'ck_pharmacie_coordonnees')
       AND NOT EXISTS (SELECT 1 FROM pg_description d JOIN pg_attribute a ON a.attrelid = d.objoid AND a.attnum = d.objsubid
                       WHERE d.objoid = 'pharmacie'::regclass AND a.attname IN ('wilaya_code', 'commune') AND d.description ILIKE '%coordonn%') AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le rejeu du 178 ne doit remettre ni les coordonnées GPS ni leurs anciens commentaires'; END $$;
\endif

\ir ../migration/retour/185_reseau_commentaires_localisation_retour.sql
SELECT (SELECT col_description('pharmacie'::regclass, a.attnum) FROM pg_attribute a WHERE a.attrelid = 'pharmacie'::regclass AND a.attname = 'wilaya_code') LIKE '%ni coordonnées ni commune%' AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'le retour remet l''ancien commentaire'; END $$;
\endif
\ir ../migration/185_reseau_commentaires_localisation.sql
SELECT (SELECT col_description('pharmacie'::regclass, a.attnum) FROM pg_attribute a WHERE a.attrelid = 'pharmacie'::regclass AND a.attname = 'wilaya_code') LIKE '%script%185%' AS ok \gset
\if :ok
\else
    DO $$ BEGIN RAISE EXCEPTION 'aller après retour'; END $$;
\endif

\echo 'Tests 185 : OK (transaction annulée)'
ROLLBACK;
