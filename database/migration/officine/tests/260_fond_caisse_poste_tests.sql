-- =====================================================================
-- Tests du script 260 (fond de caisse par poste, comptage d'ouverture) et de son retour, en transaction ANNULÉE, depuis la racine
-- du dépôt, sur une base où les scripts 001 à 259 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/260_fond_caisse_poste_tests.sql
-- Aller, aller ; contraintes ; classement de synchronisation ; retour, retour, aller.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../260_fond_caisse_poste.sql
\ir ../260_fond_caisse_poste.sql

DO $$
DECLARE v_ok boolean; v_user bigint; v_session bigint;
BEGIN
    ASSERT (SELECT sens FROM sync_table WHERE nom_table = 'fond_caisse_poste') = 'jamais', 'fond par poste gardé dans l''officine';
    ASSERT pg_get_viewdef('v_caisse_a_verser'::regclass) ~ 'fond_caisse_poste', 'versement au coffre : fond du poste';
    ASSERT (SELECT cle_colonnes FROM sync_table WHERE nom_table = 'comptage_ouverture_caisse') = '{session_id,coupure}', 'clé du comptage';
    INSERT INTO fond_caisse_poste (poste, fond) VALUES ('Caisse essai 260', 3000);
    BEGIN
        INSERT INTO fond_caisse_poste (poste, fond) VALUES ('Caisse essai 260 b', -1);
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'fond négatif refusé';
    SELECT min(id) INTO v_user FROM utilisateur;
    INSERT INTO session_caisse (utilisateur_id, poste, fond_caisse) VALUES (v_user, 'Caisse essai 260', 3000) RETURNING id INTO v_session;
    INSERT INTO comptage_ouverture_caisse (session_id, coupure, nombre, montant) VALUES (v_session, 'b1000', 3, 3000);
    BEGIN
        INSERT INTO comptage_ouverture_caisse (session_id, coupure, nombre, montant) VALUES (v_session, 'b5000', 1, 5000);
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'coupure inconnue refusée';
END $$;

\ir ../retour/260_fond_caisse_poste_retour.sql
\ir ../retour/260_fond_caisse_poste_retour.sql

DO $$
BEGIN
    ASSERT to_regclass('public.fond_caisse_poste') IS NULL AND to_regclass('public.comptage_ouverture_caisse') IS NULL, 'tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table IN ('fond_caisse_poste', 'comptage_ouverture_caisse')), 'classement retiré';
    ASSERT pg_get_viewdef('v_caisse_a_verser'::regclass) !~ 'fond_caisse_poste', 'versement au coffre : fond général';
END $$;

\ir ../260_fond_caisse_poste.sql

DO $$
BEGIN
    ASSERT to_regclass('public.fond_caisse_poste') IS NOT NULL, 'aller après retour';
    RAISE NOTICE 'Tests 260 : OK';
END $$;

ROLLBACK;
