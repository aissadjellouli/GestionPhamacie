-- =====================================================================
-- Tests du script 254 (prévenir le patient : canaux choisis et relais) et de son retour, en transaction ANNULÉE, depuis la racine du
-- dépôt, sur une base où les scripts 001 à 253 sont passés :
--   psql -U pharma_app -d <base> -v ON_ERROR_STOP=1 -f database/migration/officine/tests/254_prevenir_patient_canaux_relais_tests.sql
-- Aller, retour, retour, aller, aller ; reprise des anciens accords SMS une seule fois ; canaux « email » et « appel » acceptés ;
-- relais limité ; colonnes gardées à l'officine (miroir central inchangé) ; anonymisation qui retire les canaux.
-- =====================================================================
\set ON_ERROR_STOP 1
SET client_encoding = 'UTF8';
BEGIN;

\ir ../254_prevenir_patient_canaux_relais.sql
\ir ../retour/254_prevenir_patient_canaux_relais_retour.sql
\ir ../retour/254_prevenir_patient_canaux_relais_retour.sql
DO $$
BEGIN
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'patient' AND column_name = 'prevenir_sms'), 'retour : colonne retirée';
    ASSERT NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_name = 'demande_patient' AND column_name = 'relais'), 'retour : relais retiré';
    ASSERT (SELECT colonnes_exclues FROM sync_table WHERE nom_table = 'demande_patient') = '{sms_erreur}', 'retour : exclusions d''avant';
END $$;

-- Ancien accord SMS sans numéro, avant le 254
DO $$
DECLARE v_id bigint;
BEGIN
    INSERT INTO patient (nom, telephone, consentement_sms, consentement_sms_le) VALUES ('ESSAI-254 sans numéro', NULL, true, now()) RETURNING id INTO v_id;
    PERFORM set_config('essai.patient', v_id::text, true);
END $$;

\ir ../254_prevenir_patient_canaux_relais.sql
\ir ../254_prevenir_patient_canaux_relais.sql

DO $$
DECLARE v_patient bigint := current_setting('essai.patient')::bigint; v_produit bigint; v_demande bigint; v_ok boolean;
BEGIN
    ASSERT (SELECT prevenir_sms FROM patient WHERE id = v_patient), 'ancien accord SMS gardé, même sans numéro';
    ASSERT NOT (SELECT prevenir_email OR prevenir_appel FROM patient WHERE id = v_patient), 'e-mail et appel non choisis par défaut';

    -- Rejouer le script ne recoche pas un SMS retiré
    UPDATE patient SET prevenir_sms = false WHERE id = v_patient;
END $$;
\ir ../254_prevenir_patient_canaux_relais.sql
DO $$
DECLARE v_patient bigint := current_setting('essai.patient')::bigint; v_produit bigint; v_demande bigint; v_ok boolean;
BEGIN
    ASSERT NOT (SELECT prevenir_sms FROM patient WHERE id = v_patient), 'rejeu : SMS retiré non recoché';

    SELECT id INTO v_produit FROM produit ORDER BY id LIMIT 1;
    INSERT INTO demande_patient (patient_id, produit_id) VALUES (v_patient, v_produit) RETURNING id INTO v_demande;
    UPDATE demande_patient SET statut = 'prevenu', prevenu_canal = 'email', appel_a_faire = true, relais = 'SMS impossible : modem absent' WHERE id = v_demande;
    UPDATE demande_patient SET prevenu_canal = 'appel', appel_a_faire = false, appel_fait_le = now() WHERE id = v_demande;
    BEGIN
        UPDATE demande_patient SET prevenu_canal = 'pigeon' WHERE id = v_demande;
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'canal inconnu refusé';
    BEGIN
        UPDATE demande_patient SET relais = repeat('x', 501) WHERE id = v_demande;
        v_ok := false;
    EXCEPTION WHEN check_violation THEN v_ok := true;
    END;
    ASSERT v_ok, 'relais limité à 500 caractères';

    ASSERT (SELECT 'prevenir_email' = ANY (colonnes_exclues) FROM sync_table WHERE nom_table = 'patient'), 'canaux gardés à l''officine';
    ASSERT (SELECT 'relais' = ANY (colonnes_exclues) FROM sync_table WHERE nom_table = 'demande_patient'), 'relais gardé à l''officine';
    ASSERT (SELECT 'sms_erreur' = ANY (colonnes_exclues) FROM sync_table WHERE nom_table = 'demande_patient'), 'erreur SMS toujours exclue';
    ASSERT position('prevenir_sms' IN pg_get_functiondef('patients_inactifs_anonymiser(boolean, bigint, integer)'::regprocedure)) > 0,
        'anonymisation : canaux retirés';
END $$;

ROLLBACK;
\echo 'Tests du script 254 : OK'
