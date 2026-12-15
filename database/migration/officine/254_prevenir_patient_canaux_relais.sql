-- =====================================================================
-- 254 -- Prévenir le patient : canaux choisis (SMS, e-mail, appel) et relais (décisions du titulaire du 2026-12-15, lot B ;
--        docs/regles-metier.md « Prévenir le patient »).
--   * patient.prevenir_sms, prevenir_email, prevenir_appel : canaux choisis par le patient. Un canal n'est enregistré qu'avec sa
--     coordonnée valable, vérifiée au moment du choix par l'application (contrôle commun ControleCoordonnees) : mobile pour le SMS,
--     adresse pour l'e-mail, numéro (fixe accepté) pour l'appel. patient.consentement_sms garde son nom mais vaut désormais l'accord
--     UNIQUE « être prévenu par message (SMS ou e-mail) » (formulaire papier qui nomme les deux canaux) ; l'appel seul n'en demande pas.
--   * Reprise des anciens accords : à la CRÉATION de prevenir_sms seulement, un patient qui avait l'accord SMS garde le SMS choisi,
--     même sans numéro (décision 4 : affiché « numéro manquant », SMS bloqué tant que le numéro n'est pas saisi). Rejouer le script ne
--     recoche jamais un SMS retiré depuis.
--   * demande_patient.appel_a_faire : le relais « appel » attend l'employé (« À appeler », numéro affiché) ; appel_fait_le : appel
--     coché par l'employé ; relais : ce qui a pris la suite du SMS et pourquoi (texte montré au vendeur, sans donnée de santé ni
--     coordonnée). prevenu_canal accepte « email » et « appel » (canal réellement utilisé) en plus de « comptoir » et « sms ».
--   * Synchronisation : ces colonnes ne partent pas au central (colonnes_exclues : préférences de contact comme le téléphone et
--     l'e-mail ; relais peut citer une erreur du serveur d'envoi ; appel à faire = travail du comptoir) : le miroir central ne change pas.
--   * Anonymisation des patients inactifs (script 248) : les canaux choisis sont aussi retirés.
--   Retour : retour/254_prevenir_patient_canaux_relais_retour.sql.
--   Idempotent. A exécuter après 253.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $prerequis$
BEGIN
    IF to_regclass('public.demande_patient') IS NULL
       OR NOT EXISTS (SELECT 1 FROM information_schema.columns WHERE table_schema = 'public' AND table_name = 'patient' AND column_name = 'consentement_sms')
       OR to_regprocedure('public.patients_inactifs_anonymiser(boolean, bigint, integer)') IS NULL THEN
        RAISE EXCEPTION 'Passer 116 et 248 avant 254. Rien n''a été modifié.';
    END IF;
END $prerequis$;

-- ---- 1. Canaux choisis par le patient ----------------------------------------
DO $sms$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM information_schema.columns
                   WHERE table_schema = 'public' AND table_name = 'patient' AND column_name = 'prevenir_sms') THEN
        ALTER TABLE patient ADD COLUMN prevenir_sms boolean NOT NULL DEFAULT false;
        -- Anciens accords SMS gardés (même sans numéro : signalés « numéro manquant », SMS bloqué)
        UPDATE patient SET prevenir_sms = true WHERE consentement_sms;
    END IF;
END $sms$;
ALTER TABLE patient ADD COLUMN IF NOT EXISTS prevenir_email boolean NOT NULL DEFAULT false;
ALTER TABLE patient ADD COLUMN IF NOT EXISTS prevenir_appel boolean NOT NULL DEFAULT false;

COMMENT ON COLUMN patient.consentement_sms IS 'Accord unique du patient pour être prévenu par message (SMS ou e-mail), date dans consentement_sms_le (scripts 116 et 254)';
COMMENT ON COLUMN patient.prevenir_sms IS 'Le patient choisit d''être prévenu par SMS (mobile vérifié au choix ; anciens accords repris, script 254)';
COMMENT ON COLUMN patient.prevenir_email IS 'Le patient choisit d''être prévenu par e-mail (adresse vérifiée au choix, script 254)';
COMMENT ON COLUMN patient.prevenir_appel IS 'Le patient choisit d''être prévenu par un appel de la pharmacie (numéro vérifié au choix, fixe accepté, script 254)';

-- ---- 2. Relais sur la demande ---------------------------------------------------
ALTER TABLE demande_patient ADD COLUMN IF NOT EXISTS appel_a_faire boolean NOT NULL DEFAULT false;
ALTER TABLE demande_patient ADD COLUMN IF NOT EXISTS appel_fait_le timestamptz;
ALTER TABLE demande_patient ADD COLUMN IF NOT EXISTS relais text;

DO $garde_relais$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'demande_patient_relais_longueur') THEN
        ALTER TABLE demande_patient ADD CONSTRAINT demande_patient_relais_longueur CHECK (relais IS NULL OR length(relais) <= 500);
    END IF;
END $garde_relais$;

-- Canal réellement utilisé : comptoir, sms, email, appel (garde : jamais recréée sur une base qui l'a déjà)
DO $garde$
BEGIN
    IF NOT EXISTS (SELECT 1 FROM pg_constraint WHERE conname = 'demande_patient_prevenu_canal_check'
                   AND pg_get_constraintdef(oid) LIKE '%''appel''%') THEN
        ALTER TABLE demande_patient DROP CONSTRAINT IF EXISTS demande_patient_prevenu_canal_check;
        ALTER TABLE demande_patient ADD CONSTRAINT demande_patient_prevenu_canal_check
            CHECK (prevenu_canal IS NULL OR prevenu_canal IN ('comptoir', 'sms', 'email', 'appel'));
    END IF;
END $garde$;

COMMENT ON COLUMN demande_patient.appel_a_faire IS 'Relais par appel en attente de l''employé (« À appeler »), script 254';
COMMENT ON COLUMN demande_patient.appel_fait_le IS 'Appel de relais coché par l''employé, script 254';
COMMENT ON COLUMN demande_patient.relais IS 'Ce qui a pris la suite du SMS et pourquoi, montré au vendeur (sans donnée de santé ni coordonnée), script 254';

-- Demandes « À appeler » : lues au comptoir
CREATE INDEX IF NOT EXISTS idx_demande_patient_a_appeler ON demande_patient (cree_le) WHERE appel_a_faire;

-- ---- 3. Synchronisation : colonnes gardées à l'officine ---------------------------
UPDATE sync_table SET colonnes_exclues = '{nom,prenom,date_naissance,telephone,num_assure,email,prevenir_sms,prevenir_email,prevenir_appel}'
WHERE nom_table = 'patient' AND NOT ('prevenir_sms' = ANY (colonnes_exclues));
UPDATE sync_table SET colonnes_exclues = '{sms_erreur,appel_a_faire,appel_fait_le,relais}'
WHERE nom_table = 'demande_patient' AND NOT ('relais' = ANY (colonnes_exclues));

-- ---- 4. Anonymisation des patients inactifs : canaux retirés aussi -------------------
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
                               consentement_sms = false, consentement_sms_le = NULL, formulaire_sms_recu = false, formulaire_sms_recu_le = NULL,
                               prevenir_sms = false, prevenir_email = false, prevenir_appel = false
            WHERE id = c.patient_id;
            INSERT INTO patient_anonymisation (patient_id, dernier_passage, anonymise_par) VALUES (c.patient_id, c.dernier_passage, p_utilisateur);
        END IF;
    END LOOP;
    IF NOT p_simulation THEN
        UPDATE parametre_anonymisation SET derniere_execution = now(), dernier_nombre = n WHERE id = 1;
    END IF;
    RETURN n;
END $$;
