-- Tests du 218 (transaction annulée) : nouveaux auteurs d'annulation acceptés, valeurs hors liste et incohérences refusées, rejeu sans effet, retour arrière.
BEGIN;
\ir ../218_qarib_auteurs_annulation.sql
\ir ../218_qarib_auteurs_annulation.sql
DO $t$
DECLARE u bigint;
BEGIN
    SELECT id INTO u FROM utilisateur ORDER BY id LIMIT 1;
    IF u IS NULL THEN RAISE EXCEPTION '218 : aucun utilisateur pour les essais'; END IF;
    PERFORM patient_qarib_evenement_noter('essai-218-a', 'res-218-a', 'annulee', NULL, 'signalement');
    PERFORM patient_qarib_evenement_noter('essai-218-b', 'res-218-b', 'annulee', NULL, 'compte_supprime');
    PERFORM patient_qarib_evenement_noter('essai-218-c', 'res-218-c', 'annulee', NULL, 'patient');
    PERFORM patient_qarib_evenement_noter('essai-218-d', 'res-218-d', 'annulee', NULL, 'employe', u);
    BEGIN PERFORM patient_qarib_evenement_noter('essai-218-e', 'res-218-e', 'annulee', NULL, 'signalement', u); RAISE EXCEPTION '218 : signalement avec employé accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN PERFORM patient_qarib_evenement_noter('essai-218-f', 'res-218-f', 'annulee', NULL, 'autre'); RAISE EXCEPTION '218 : auteur hors liste accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN PERFORM patient_qarib_evenement_noter('essai-218-g', 'res-218-g', 'echue', NULL, 'signalement'); RAISE EXCEPTION '218 : échue avec signalement accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    BEGIN PERFORM patient_qarib_evenement_noter('essai-218-h', NULL, 'recue', NULL, 'compte_supprime'); RAISE EXCEPTION '218 : reçue avec auteur accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
    IF (SELECT count(*) FROM pg_constraint WHERE conrelid = 'patient_qarib_evenement'::regclass AND conname = 'ck_patient_qarib_evenement_auteur') <> 1 THEN
        RAISE EXCEPTION '218 : contrainte absente ou en double'; END IF;
END $t$;
-- Retour arrière : les deux nouveaux auteurs sont convertis, l'ancienne liste revient
\ir ../retour/218_qarib_auteurs_annulation_retour.sql
DO $t$
BEGIN
    IF EXISTS (SELECT 1 FROM patient_qarib_evenement WHERE auteur IN ('signalement', 'compte_supprime')) THEN RAISE EXCEPTION '218 retour : auteur non converti'; END IF;
    IF NOT EXISTS (SELECT 1 FROM patient_qarib_evenement WHERE reservation_cle = patient_qarib_empreinte('res-218-a') AND auteur = 'central') THEN RAISE EXCEPTION '218 retour : signalement non converti en central'; END IF;
    IF NOT EXISTS (SELECT 1 FROM patient_qarib_evenement WHERE reservation_cle = patient_qarib_empreinte('res-218-b') AND auteur = 'patient') THEN RAISE EXCEPTION '218 retour : compte_supprime non converti en patient'; END IF;
    BEGIN PERFORM patient_qarib_evenement_noter('essai-218-i', 'res-218-i', 'annulee', NULL, 'signalement'); RAISE EXCEPTION '218 retour : signalement encore accepté';
    EXCEPTION WHEN check_violation THEN NULL; END;
END $t$;
ROLLBACK;
