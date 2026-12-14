-- =====================================================================
-- Tests du script 248 (anonymisation des patients inactifs) et de son retour, en transaction ANNULÉE, depuis la racine du dépôt, sur
-- une base où les scripts 001 à 247 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/248_anonymisation_patients_inactifs_tests.sql
-- Aller, retour, retour, aller, aller ; désactivée par défaut ; exclusions ; anonymisation sans suppression ; trace en ajout seul.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../248_anonymisation_patients_inactifs.sql
\ir ../retour/248_anonymisation_patients_inactifs_retour.sql
\ir ../retour/248_anonymisation_patients_inactifs_retour.sql
DO $$ BEGIN ASSERT to_regclass('public.parametre_anonymisation') IS NULL, 'retour : réglage retiré'; END $$;
\ir ../248_anonymisation_patients_inactifs.sql
\ir ../248_anonymisation_patients_inactifs.sql

DO $$
DECLARE v_vieux bigint; v_psy bigint; v_credit bigint; v_n integer; v_avant bigint;
BEGIN
    ASSERT NOT (SELECT active FROM parametre_anonymisation WHERE id = 1), 'désactivée par défaut';
    ASSERT (SELECT annees FROM parametre_anonymisation WHERE id = 1) = 6, '6 ans par défaut';
    BEGIN
        PERFORM patients_inactifs_anonymiser(false, NULL);
        ASSERT false, 'refusée désactivée';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    -- Trois patients créés il y a 8 ans, sans autre passage : un libre, un inscrit au registre (simulé par un forçage), un à crédit
    INSERT INTO patient (nom, prenom, telephone, num_assure, cree_le) VALUES ('ESSAI248', 'Vieux', '0550000248', NULL, now() - interval '8 years') RETURNING id INTO v_vieux;
    INSERT INTO patient (nom, cree_le) VALUES ('ESSAI248', now() - interval '8 years') RETURNING id INTO v_psy;
    INSERT INTO ordonnance (patient_id, date_prescription, cree_le) VALUES (v_psy, current_date - 3000, now() - interval '8 years');
    INSERT INTO patient (nom, cree_le) VALUES ('ESSAI248', now() - interval '8 years') RETURNING id INTO v_credit;
    UPDATE patient SET solde_credit = 10 WHERE id = v_credit;
    ASSERT NOT EXISTS (SELECT 1 FROM patients_inactifs_candidats(6, 100000) WHERE patient_id = v_psy), 'ordonnance : exclu';
    ASSERT NOT EXISTS (SELECT 1 FROM patients_inactifs_candidats(6, 100000) WHERE patient_id = v_credit), 'crédit en cours : exclu';
    ASSERT EXISTS (SELECT 1 FROM patients_inactifs_candidats(6, 100000) WHERE patient_id = v_vieux), 'inactif depuis 8 ans : candidat';
    ASSERT NOT EXISTS (SELECT 1 FROM patients_inactifs_candidats(10, 100000) WHERE patient_id = v_vieux), 'pas à 10 ans';
    SELECT count(*) INTO v_avant FROM patient;
    v_n := patients_inactifs_anonymiser(true, NULL, 1000);
    ASSERT v_n >= 1, 'simulation compte';
    ASSERT (SELECT nom FROM patient WHERE id = v_vieux) = 'ESSAI248', 'simulation : rien changé';
    UPDATE parametre_anonymisation SET active = true WHERE id = 1;
    v_n := patients_inactifs_anonymiser(false, NULL, 1000);
    ASSERT (SELECT nom = 'Patient anonymisé' AND prenom IS NULL AND telephone IS NULL FROM patient WHERE id = v_vieux), 'anonymisé';
    ASSERT (SELECT count(*) FROM patient) = v_avant, 'aucune suppression';
    ASSERT EXISTS (SELECT 1 FROM patient_anonymisation WHERE patient_id = v_vieux), 'trace';
    ASSERT NOT EXISTS (SELECT 1 FROM patients_inactifs_candidats(6, 100000) WHERE patient_id = v_vieux), 'pas deux fois';
    BEGIN
        DELETE FROM patient_anonymisation WHERE patient_id = v_vieux;
        ASSERT false, 'trace non effaçable';
    EXCEPTION WHEN raise_exception THEN NULL;
    END;
    ASSERT (SELECT dernier_nombre FROM parametre_anonymisation WHERE id = 1) = v_n, 'nombre noté';
END $$;

\echo 'Tests 248 : tous réussis (transaction annulée)'
ROLLBACK;
