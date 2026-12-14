-- =====================================================================
-- Tests du script 241 (connexions hors API, interventions d'un tiers) et de son retour arrière, en transaction ANNULÉE, depuis la racine
-- du dépôt, sur une base où les scripts 001 à 240 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/241_connexions_hors_api_et_interventions_tests.sql
-- Aller, retour, aller (deux fois chacun) ; journaux jamais effacés ni vidés ; colonnes de suivi renseignées une seule fois.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../241_connexions_hors_api_et_interventions.sql
-- Retour refusé dès qu'une connexion est inscrite (revue du 2026-12-14 : journaux de sécurité jamais effacés)
INSERT INTO connexion_base_externe (pid, debut_session, compte) VALUES (1, now(), 'essai_retour');
SAVEPOINT avant_retour_refuse;
\set ON_ERROR_STOP 0
\ir ../retour/241_connexions_hors_api_et_interventions_retour.sql
\set ON_ERROR_STOP 1
ROLLBACK TO SAVEPOINT avant_retour_refuse;
DO $$
BEGIN
    ASSERT to_regclass('public.connexion_base_externe') IS NOT NULL, 'retour refusé : journal gardé';
END $$;
-- Journaux vidés dans la transaction annulée (base de développement où la sonde a déjà inscrit des lignes), puis retour accepté
ALTER TABLE connexion_base_externe DISABLE TRIGGER USER;
ALTER TABLE intervention_technique DISABLE TRIGGER USER;
DELETE FROM connexion_base_externe;
DELETE FROM intervention_technique;
ALTER TABLE connexion_base_externe ENABLE TRIGGER USER;
ALTER TABLE intervention_technique ENABLE TRIGGER USER;
\ir ../retour/241_connexions_hors_api_et_interventions_retour.sql
\ir ../retour/241_connexions_hors_api_et_interventions_retour.sql
DO $$
BEGIN
    ASSERT to_regclass('public.connexion_base_externe') IS NULL AND to_regclass('public.intervention_technique') IS NULL, 'retour : tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table IN ('connexion_base_externe', 'intervention_technique')), 'retour : classement retiré';
END $$;
\ir ../241_connexions_hors_api_et_interventions.sql
\ir ../241_connexions_hors_api_et_interventions.sql

DO $$
DECLARE v_int bigint; v_cx bigint; v_util bigint;
BEGIN
    ASSERT (SELECT count(*) FROM sync_table WHERE nom_table IN ('connexion_base_externe', 'intervention_technique') AND sens = 'jamais') = 2, 'tables locales';
    ASSERT to_regclass('public.ix_connexion_base_externe_a_alerter') IS NOT NULL AND to_regclass('public.ix_connexion_base_externe_non_vue') IS NOT NULL,
        'index partiels de la sonde';

    INSERT INTO intervention_technique (fin_prevue_le, compte_windows, intervenant, motif, ouverte_par)
    VALUES (now() + interval '4 hours', 'intervention', 'ESSAI Réparateur', 'ESSAI disque', 'ESSAI\admin') RETURNING id INTO v_int;
    BEGIN
        INSERT INTO intervention_technique (ouverte_le, fin_prevue_le, compte_windows, intervenant, motif, ouverte_par)
        VALUES (now(), now() - interval '1 hour', 'x', 'x', 'x', 'x');
        ASSERT false, 'fin avant ouverture refusée';
    EXCEPTION WHEN check_violation THEN NULL;
    END;
    UPDATE intervention_technique SET fermee_le = now(), rapport = 'ESSAI rapport' WHERE id = v_int;
    UPDATE intervention_technique SET rapport_envoye_le = now() WHERE id = v_int;
    BEGIN
        UPDATE intervention_technique SET rapport = 'autre' WHERE id = v_int;
        ASSERT false, 'rapport modifié refusé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        UPDATE intervention_technique SET motif = 'autre' WHERE id = v_int;
        ASSERT false, 'motif modifié refusé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        DELETE FROM intervention_technique WHERE id = v_int;
        ASSERT false, 'effacement refusé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;

    INSERT INTO connexion_base_externe (pid, debut_session, compte, application, intervention_id)
    VALUES (123456, now(), 'postgres', 'ESSAI', v_int) RETURNING id INTO v_cx;
    BEGIN
        INSERT INTO connexion_base_externe (pid, debut_session, compte) SELECT pid, debut_session, compte FROM connexion_base_externe WHERE id = v_cx;
        ASSERT false, 'même session relevée deux fois refusée';
    EXCEPTION WHEN unique_violation THEN NULL;
    END;
    UPDATE connexion_base_externe SET alerte_envoyee = true WHERE id = v_cx;
    BEGIN
        UPDATE connexion_base_externe SET alerte_envoyee = false WHERE id = v_cx;
        ASSERT false, 'alerte « non envoyée » refusée';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    SELECT id INTO v_util FROM utilisateur ORDER BY id LIMIT 1;
    IF v_util IS NOT NULL THEN
        BEGIN
            UPDATE connexion_base_externe SET vue_le = now() WHERE id = v_cx;
            ASSERT false, 'vue sans employé refusée';
        EXCEPTION WHEN check_violation THEN NULL;
        END;
        UPDATE connexion_base_externe SET vue_le = now(), vue_par = v_util WHERE id = v_cx;
        BEGIN
            UPDATE connexion_base_externe SET vue_le = now() + interval '1 day' WHERE id = v_cx;
            ASSERT false, 'vue modifiée refusée';
        EXCEPTION WHEN raise_exception THEN NULL;
        END;
    END IF;
    BEGIN
        UPDATE connexion_base_externe SET compte = 'autre' WHERE id = v_cx;
        ASSERT false, 'compte modifié refusé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        DELETE FROM connexion_base_externe WHERE id = v_cx;
        ASSERT false, 'effacement refusé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    BEGIN
        TRUNCATE connexion_base_externe;
        ASSERT false, 'vidage refusé';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
END $$;

\echo 'Tests 241 : tous réussis (transaction annulée)'
ROLLBACK;
