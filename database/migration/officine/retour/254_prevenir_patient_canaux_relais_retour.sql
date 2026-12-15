-- =====================================================================
-- Retour arrière du script 254 (prévenir le patient : canaux choisis et relais)
--   PERDU : les choix « e-mail » et « appel » des patients, les appels à faire et les textes de relais des demandes. L'accord SMS
--   (consentement_sms) reprend la valeur du choix SMS : un patient qui n'avait choisi que l'e-mail perd son accord (pas d'e-mail
--   avant le 254) ; la date de l'accord reste.
--   Demandes prévenues par e-mail ou par appel : notées « comptoir » (seules valeurs connues avant le 254), pour que la contrainte
--   d'avant puisse revenir ; la date et l'auteur de l'avis restent.
--   Synchronisation : colonnes exclues remises comme avant. Fonction d'anonymisation remise dans son état du script 248.
--   Idempotent. A lancer seul, hors de la suite numérotée.
-- =====================================================================
SET client_encoding = 'UTF8';

UPDATE demande_patient SET prevenu_canal = 'comptoir' WHERE prevenu_canal IN ('email', 'appel');

DO $retour$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'demande_patient_prevenu_canal_check'
                   AND pg_get_constraintdef(oid) NOT LIKE '%''appel''%') THEN
        ALTER TABLE demande_patient DROP CONSTRAINT IF EXISTS demande_patient_prevenu_canal_check;
        ALTER TABLE demande_patient ADD CONSTRAINT demande_patient_prevenu_canal_check
            CHECK (prevenu_canal IS NULL OR prevenu_canal IN ('comptoir', 'sms'));
    END IF;
END $retour$;

DROP INDEX IF EXISTS idx_demande_patient_a_appeler;
ALTER TABLE demande_patient DROP CONSTRAINT IF EXISTS demande_patient_relais_longueur;
ALTER TABLE demande_patient DROP COLUMN IF EXISTS relais;
ALTER TABLE demande_patient DROP COLUMN IF EXISTS appel_fait_le;
ALTER TABLE demande_patient DROP COLUMN IF EXISTS appel_a_faire;

-- Le choix SMS redevient l'accord SMS (l'accord unique « par message » couvrait aussi l'e-mail)
DO $accord$
BEGIN
    IF EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'patient' AND column_name = 'prevenir_sms') THEN
        UPDATE patient SET consentement_sms = prevenir_sms WHERE consentement_sms IS DISTINCT FROM prevenir_sms;
    END IF;
END $accord$;
ALTER TABLE patient DROP COLUMN IF EXISTS prevenir_appel;
ALTER TABLE patient DROP COLUMN IF EXISTS prevenir_email;
ALTER TABLE patient DROP COLUMN IF EXISTS prevenir_sms;
COMMENT ON COLUMN patient.consentement_sms IS NULL;

UPDATE sync_table SET colonnes_exclues = '{nom,prenom,date_naissance,telephone,num_assure,email}'
WHERE nom_table = 'patient' AND 'prevenir_sms' = ANY (colonnes_exclues);
UPDATE sync_table SET colonnes_exclues = '{sms_erreur}'
WHERE nom_table = 'demande_patient' AND 'relais' = ANY (colonnes_exclues);

CREATE OR REPLACE FUNCTION patients_inactifs_anonymiser(p_simulation boolean, p_utilisateur bigint, p_maximum integer DEFAULT 1000)
RETURNS integer
LANGUAGE plpgsql SET search_path = 'public', 'pg_temp' AS $$
DECLARE r parametre_anonymisation; c record; n integer := 0;
BEGIN
    SELECT * INTO r FROM parametre_anonymisation WHERE id = 1 FOR UPDATE;
    IF NOT FOUND THEN RAISE EXCEPTION 'parametre_anonymisation absent (script 248)'; END IF;
    IF NOT p_simulation AND NOT r.active THEN
        RAISE EXCEPTION 'Anonymisation des patients inactifs désactivée : rien n''est fait (script 248).' USING ERRCODE = 'P0001';
    END IF;
    FOR c IN SELECT * FROM patients_inactifs_candidats(r.annees, least(greatest(coalesce(p_maximum, 1000), 0), 1000)) LOOP
        n := n + 1;
        IF NOT p_simulation THEN
            UPDATE patient SET nom = 'Patient anonymisé', prenom = NULL, date_naissance = NULL, telephone = NULL, num_assure = NULL,
                               email = NULL, lien = NULL, assure_principal_id = NULL, date_fin_droit = NULL, centre_payeur_id = NULL,
                               consentement_sms = false, consentement_sms_le = NULL, formulaire_sms_recu = false, formulaire_sms_recu_le = NULL
            WHERE id = c.patient_id;
            INSERT INTO patient_anonymisation (patient_id, dernier_passage, anonymise_par) VALUES (c.patient_id, c.dernier_passage, p_utilisateur);
        END IF;
    END LOOP;
    IF NOT p_simulation THEN
        UPDATE parametre_anonymisation SET derniere_execution = now(), dernier_nombre = n WHERE id = 1;
    END IF;
    RETURN n;
END $$;
