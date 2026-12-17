-- =====================================================================
-- Tests du script 262 (paie et avances du personnel) et de son retour, en transaction ANNULÉE, depuis la racine du dépôt, sur une base
-- où les scripts 001 à 261 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/262_personnel_tests.sql
-- Aller, aller ; contraintes ; classement de synchronisation ; retour, retour, aller.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../262_personnel.sql
\ir ../262_personnel.sql

DO $$
DECLARE v_ok boolean; v_user bigint; v_membre bigint; v_compte bigint; v_mvt bigint;
BEGIN
    ASSERT (SELECT count(*) FROM sync_table WHERE sens = 'jamais'
            AND nom_table IN ('parametre_personnel', 'personnel_membre', 'personnel_avance', 'personnel_versement')) = 4, 'gardées dans l''officine';
    BEGIN
        INSERT INTO parametre_personnel (plafond_pct) VALUES (150);
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'plafond de 1 à 100 %';
    SELECT min(id) INTO v_user FROM utilisateur;
    SELECT min(id) INTO v_compte FROM compte_tresorerie WHERE type = 'coffre';
    IF v_user IS NOT NULL AND v_compte IS NOT NULL THEN
        INSERT INTO personnel_membre (nom, salaire_net, cree_par) VALUES ('Membre fictif', 30000, v_user) RETURNING id INTO v_membre;
        BEGIN
            INSERT INTO personnel_membre (nom, cree_par) VALUES ('  membre FICTIF ', v_user);
            v_ok := false;
        EXCEPTION WHEN unique_violation THEN v_ok := true;
        END;
        ASSERT v_ok, 'un nom par membre';
        BEGIN
            INSERT INTO personnel_avance (membre_id, date_avance, montant, source, utilisateur_id) VALUES (v_membre, current_date, 1000, 'tiroir', v_user);
            v_ok := false;
        EXCEPTION WHEN check_violation THEN v_ok := true;
        END;
        ASSERT v_ok, 'avance du tiroir liée à sa sortie du tiroir';
        INSERT INTO mouvement_tresorerie (compte_id, date_mouvement, sens, montant, nature, categorie, libelle, utilisateur_id)
        VALUES (v_compte, current_date, 'sortie', 1000, 'depense', 'salaires', 'Avance au personnel', v_user) RETURNING id INTO v_mvt;
        INSERT INTO personnel_avance (membre_id, date_avance, montant, source, mouvement_tresorerie_id, utilisateur_id)
        VALUES (v_membre, current_date, 1000, 'tresorerie', v_mvt, v_user);
        BEGIN
            INSERT INTO personnel_versement (membre_id, mois, date_versement, salaire, retenue, verse, report, utilisateur_id)
            VALUES (v_membre, date_trunc('month', current_date)::date, current_date, 30000, 1000, 28000, 0, v_user);
            v_ok := false;
        EXCEPTION WHEN check_violation THEN v_ok := true;
        END;
        ASSERT v_ok, 'versé = salaire - retenue';
        INSERT INTO personnel_versement (membre_id, mois, date_versement, salaire, retenue, verse, report, utilisateur_id)
        VALUES (v_membre, date_trunc('month', current_date)::date, current_date, 1000, 1000, 0, 0, v_user);
        BEGIN
            INSERT INTO personnel_versement (membre_id, mois, date_versement, salaire, retenue, verse, report, utilisateur_id)
            VALUES (v_membre, date_trunc('month', current_date)::date, current_date, 1000, 1000, 0, 0, v_user);
            v_ok := false;
        EXCEPTION WHEN unique_violation THEN v_ok := true;
        END;
        ASSERT v_ok, 'un seul versement actif par mois';
    END IF;
END $$;

\ir ../retour/262_personnel_retour.sql
\ir ../retour/262_personnel_retour.sql

DO $$
BEGIN
    ASSERT to_regclass('public.personnel_versement') IS NULL AND to_regclass('public.personnel_avance') IS NULL
       AND to_regclass('public.personnel_membre') IS NULL AND to_regclass('public.parametre_personnel') IS NULL, 'tables retirées';
    ASSERT NOT EXISTS (SELECT 1 FROM sync_table WHERE nom_table IN ('parametre_personnel', 'personnel_membre', 'personnel_avance', 'personnel_versement')),
        'classement retiré';
END $$;

\ir ../262_personnel.sql

ROLLBACK;
