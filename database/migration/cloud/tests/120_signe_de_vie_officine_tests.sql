-- =====================================================================
-- Tests du script 120 (signe de vie d'une officine sans le pack G) et de son retour, en transaction ANNULÉE, sur une base où les scripts
-- centraux jusqu'au 120 sont passés :
--   psql -U <propriétaire> -d <base centrale de test> -v ON_ERROR_STOP=1 -f database/migration/cloud/tests/120_signe_de_vie_officine_tests.sql
-- Droits ; cloud_noter_contact : officine courante seulement, dernière époque, au plus une fois par heure ; les deux fonctions lisent la plus
-- récente des deux dates (le reste de leur comportement est couvert par les tests 080 et 091, rejoués après 120) ; retour puis aller.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;
INSERT INTO officine (id, libelle) VALUES ('aaaaaaaa-0000-0000-0000-000000001201', 'Essai 120 A'), ('bbbbbbbb-0000-0000-0000-000000001202', 'Essai 120 B');
DO $$ BEGIN
    PERFORM set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000001201', true);
    INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES
        ('aaaaaaaa-0000-0000-0000-000000001201', 1, 4, now() - interval '40 days'),
        ('aaaaaaaa-0000-0000-0000-000000001201', 2, 3, now() - interval '20 days');
    PERFORM set_config('app.officine_id', 'bbbbbbbb-0000-0000-0000-000000001202', true);
    INSERT INTO officine_epoque (officine_id, epoque, dernier_lot, dernier_recu_le) VALUES ('bbbbbbbb-0000-0000-0000-000000001202', 1, 2, now() - interval '20 days');
    PERFORM set_config('app.officine_id', '', true);
END $$;

DO $t$
DECLARE v_a1 timestamptz; v_a2 timestamptz; v_b timestamptz;
BEGIN
    ASSERT has_function_privilege('pharma_cloud_api', 'cloud_noter_contact()', 'EXECUTE'), 'API : exécution permise';
    ASSERT NOT EXISTS (SELECT 1 FROM pg_proc p, aclexplode(p.proacl) a WHERE p.oid = 'cloud_noter_contact()'::regprocedure AND a.grantee = 0), 'PUBLIC : rien';
    IF EXISTS (SELECT 1 FROM pg_roles WHERE rolname = 'pharma_cloud_ecrans') THEN
        ASSERT NOT has_function_privilege('pharma_cloud_ecrans', 'cloud_noter_contact()', 'EXECUTE'), 'écrans : rien';
    END IF;

    PERFORM set_config('app.officine_id', '', true);
    ASSERT NOT cloud_noter_contact(), 'sans officine posée : rien noté';
    PERFORM set_config('app.officine_id', 'aaaaaaaa-0000-0000-0000-000000001201', true);
    ASSERT cloud_noter_contact(), 'contact noté';
    ASSERT NOT cloud_noter_contact(), 'au plus une fois par heure';
    SELECT dernier_contact_le INTO v_a1 FROM officine_epoque WHERE officine_id = 'aaaaaaaa-0000-0000-0000-000000001201' AND epoque = 1;
    SELECT dernier_contact_le INTO v_a2 FROM officine_epoque WHERE officine_id = 'aaaaaaaa-0000-0000-0000-000000001201' AND epoque = 2;
    ASSERT v_a1 IS NULL AND v_a2 IS NOT NULL, 'seule la dernière époque est notée';
    UPDATE officine_epoque SET dernier_contact_le = now() - interval '2 hours' WHERE officine_id = 'aaaaaaaa-0000-0000-0000-000000001201' AND epoque = 2;
    ASSERT cloud_noter_contact(), 'nouveau contact après une heure';
    PERFORM set_config('app.officine_id', 'bbbbbbbb-0000-0000-0000-000000001202', true);
    SELECT dernier_contact_le INTO v_b FROM officine_epoque WHERE officine_id = 'bbbbbbbb-0000-0000-0000-000000001202';
    ASSERT v_b IS NULL, 'autre officine non touchée';
    PERFORM set_config('app.officine_id', '', true);

    ASSERT pg_get_functiondef('cloud_vitrine_evaluer(uuid)'::regprocedure) LIKE '%max(greatest(e.dernier_recu_le, e.dernier_contact_le))%', 'vitrine : plus récente des deux dates';
    ASSERT pg_get_functiondef('cloud_patient_officine_adherente(uuid)'::regprocedure) LIKE '%greatest(e.dernier_recu_le, e.dernier_contact_le) >= now()%', 'Qarib : plus récente des deux dates';
END $t$;

\ir ../retour/120_signe_de_vie_officine_retour.sql
\ir ../retour/120_signe_de_vie_officine_retour.sql
DO $r$ BEGIN
    ASSERT to_regprocedure('public.cloud_noter_contact()') IS NULL, 'retour : fonction retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'officine_epoque' AND column_name = 'dernier_contact_le'), 'retour : colonne retirée';
    ASSERT pg_get_functiondef('cloud_vitrine_evaluer(uuid)'::regprocedure) LIKE '%SELECT max(e.dernier_recu_le) INTO v_dernier%', 'retour : vitrine du 119';
    ASSERT pg_get_functiondef('cloud_patient_officine_adherente(uuid)'::regprocedure) NOT LIKE '%dernier_contact_le%', 'retour : Qarib du 119';
END $r$;
\ir ../120_signe_de_vie_officine.sql
\ir ../120_signe_de_vie_officine.sql
DO $a$ BEGIN
    ASSERT to_regprocedure('public.cloud_noter_contact()') IS NOT NULL, 'aller après retour';
END $a$;

\echo 'Tests 120 : tous réussis'
ROLLBACK;
