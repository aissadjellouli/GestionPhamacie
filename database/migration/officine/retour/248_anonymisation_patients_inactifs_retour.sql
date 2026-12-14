-- =====================================================================
-- Retour du script 248 : retire l'anonymisation des patients inactifs. REFUSÉ dès qu'une fiche a été anonymisée (la trace
-- patient_anonymisation ne s'efface pas ; les fiches anonymisées ne se rétablissent que par la sauvegarde). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $garde$
DECLARE v_lignes boolean := false;
BEGIN
    IF to_regclass('public.patient_anonymisation') IS NOT NULL THEN
        EXECUTE 'SELECT EXISTS (SELECT 1 FROM patient_anonymisation)' INTO v_lignes;
    END IF;
    IF v_lignes THEN
        RAISE EXCEPTION 'Retour 248 refusé : des fiches de patients ont été anonymisées (trace gardée). Rien n''a été modifié.';
    END IF;
END $garde$;

DROP FUNCTION IF EXISTS patients_inactifs_anonymiser(boolean, bigint, integer);
DROP FUNCTION IF EXISTS patients_inactifs_candidats(integer, integer);
DROP TABLE IF EXISTS patient_anonymisation;
DROP FUNCTION IF EXISTS patient_anonymisation_ajout_seul();
DROP TABLE IF EXISTS parametre_anonymisation;
DELETE FROM sync_table WHERE nom_table IN ('parametre_anonymisation', 'patient_anonymisation');
