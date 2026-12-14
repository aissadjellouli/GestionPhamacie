-- =====================================================================
-- Tests du script 247 (droit de timbre) et de son retour, en transaction ANNULÉE, depuis la racine du dépôt, sur une base où les
-- scripts 001 à 246 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/247_droit_de_timbre_tests.sql
-- Aller, retour, retour, aller, aller ; barème de la LF 2025 ; désactivé par défaut ; réglage du titulaire ; journal en ajout seul.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../247_droit_de_timbre.sql
\ir ../retour/247_droit_de_timbre_retour.sql
\ir ../retour/247_droit_de_timbre_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.parametre_droit_timbre') IS NULL, 'retour : réglage retiré';
    ASSERT to_regprocedure('public.droit_timbre_calculer(numeric,jsonb)') IS NULL, 'retour : calcul retiré';
    ASSERT to_regclass('public.journal_droit_timbre') IS NOT NULL, 'retour : journal chaîné gardé';
END $$;
\ir ../247_droit_de_timbre.sql
\ir ../247_droit_de_timbre.sql

DO $$
DECLARE r record; v_j bigint;
BEGIN
    -- Barème (mêmes cas que RegleDroitTimbreTests)
    ASSERT droit_timbre_calculer(0) = 0 AND droit_timbre_calculer(300) = 0 AND droit_timbre_calculer(300.50) = 5, 'seuil 300 DA';
    ASSERT droit_timbre_calculer(301) = 5, '301 DA : 4 tranches × 1 = 4, minimum 5';
    ASSERT droit_timbre_calculer(500) = 5 AND droit_timbre_calculer(501) = 6, 'tranche commencée';
    ASSERT droit_timbre_calculer(30000) = 300 AND droit_timbre_calculer(30001) = 451.5, 'palier 1,5 DA';
    ASSERT droit_timbre_calculer(100000) = 1500 AND droit_timbre_calculer(100001) = 2002, 'palier 2 DA';
    ASSERT droit_timbre_calculer(1000, '{"x": 1}'::jsonb) = 10, 'barème illisible : barème de départ';
    -- Désactivé par défaut
    SELECT * INTO r FROM droit_timbre_reglage();
    IF NOT EXISTS (SELECT 1 FROM reglage_central WHERE cle = 'reglage_editeur') THEN
        ASSERT NOT r.factures AND NOT r.tickets, 'désactivé par défaut';
    END IF;
    ASSERT (SELECT factures_especes IS NULL AND tickets_especes IS NULL FROM parametre_droit_timbre WHERE id = 1), 'suit l''éditeur par défaut';
    UPDATE parametre_droit_timbre SET tickets_especes = true, factures_especes = false WHERE id = 1;
    SELECT * INTO r FROM droit_timbre_reglage();
    ASSERT r.tickets AND NOT r.factures, 'choix du titulaire';
    -- Journal : ajout seul
    INSERT INTO journal_droit_timbre (nature, vente_id, numero, survenu_le, montant_especes, droit_timbre, bareme)
    SELECT 'ticket', v.id, v.numero, v.date_vente, 1000, 10, droit_timbre_bareme_defaut()::text FROM vente v
    WHERE NOT EXISTS (SELECT 1 FROM journal_droit_timbre j WHERE j.vente_id = v.id) LIMIT 1 RETURNING id INTO v_j;
    IF v_j IS NOT NULL THEN
        BEGIN
            UPDATE journal_droit_timbre SET droit_timbre = 1 WHERE id = v_j;
            ASSERT false, 'modification refusée';
        EXCEPTION WHEN raise_exception THEN NULL;
        END;
        ASSERT (SELECT rang IS NOT NULL AND hash IS NOT NULL FROM journal_droit_timbre WHERE id = v_j), 'ligne chaînée';
    END IF;
    BEGIN
        INSERT INTO journal_droit_timbre (nature, numero, survenu_le, montant_especes, droit_timbre, bareme) VALUES ('ticket', 'X', now(), 1, 0, '{}');
        ASSERT false, 'droit nul refusé';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
END $$;

\echo 'Tests 247 : tous réussis (transaction annulée)'
ROLLBACK;
