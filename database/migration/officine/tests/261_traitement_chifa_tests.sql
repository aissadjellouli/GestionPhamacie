-- =====================================================================
-- Tests du script 261 (durée et posologie Chifa) et de son retour, en transaction ANNULÉE, depuis la racine du dépôt, sur une base
-- où les scripts 001 à 260 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/261_traitement_chifa_tests.sql
-- Aller, aller ; contraintes ; classement de synchronisation ; retour, retour, aller.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../261_traitement_chifa.sql
\ir ../261_traitement_chifa.sql

DO $$
DECLARE v_ok boolean; v_produit bigint;
BEGIN
    ASSERT (SELECT count(*) FROM sync_table WHERE sens = 'jamais'
            AND nom_table IN ('parametre_traitement_chifa', 'traitement_defaut_produit', 'vente_traitement_chifa')) = 3, 'gardées dans l''officine';
    INSERT INTO parametre_traitement_chifa (duree_defaut) VALUES (7);
    BEGIN
        INSERT INTO parametre_traitement_chifa (id, duree_defaut) VALUES (2, 7);
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'une seule ligne de réglage';
    SELECT min(id) INTO v_produit FROM produit;
    IF v_produit IS NOT NULL THEN
        INSERT INTO traitement_defaut_produit (produit_id, duree_jours, par_prise, unite, prises_par_jour) VALUES (v_produit, 10, 1, 'comprimé', 3);
        BEGIN
            UPDATE traitement_defaut_produit SET unite = NULL WHERE produit_id = v_produit;
            v_ok := false;
        EXCEPTION WHEN check_violation THEN v_ok := true;
        END;
        ASSERT v_ok, 'posologie complète ou absente';
        BEGIN
            UPDATE traitement_defaut_produit SET duree_jours = 0 WHERE produit_id = v_produit;
            v_ok := false;
        EXCEPTION WHEN check_violation THEN v_ok := true;
        END;
        ASSERT v_ok, 'durée de 1 à 3650 jours';
    END IF;
END $$;

\ir ../retour/261_traitement_chifa_retour.sql
\ir ../retour/261_traitement_chifa_retour.sql

DO $$
BEGIN
    ASSERT to_regclass('public.vente_traitement_chifa') IS NULL AND to_regclass('public.traitement_defaut_produit') IS NULL
       AND to_regclass('public.parametre_traitement_chifa') IS NULL, 'tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table IN ('parametre_traitement_chifa', 'traitement_defaut_produit', 'vente_traitement_chifa')),
        'classement retiré';
END $$;

\ir ../261_traitement_chifa.sql

ROLLBACK;
