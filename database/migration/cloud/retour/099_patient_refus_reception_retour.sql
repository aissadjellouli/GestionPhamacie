-- =====================================================================
-- Retour du 099 -- Tracodex Qarib : refus à la réception. Supprime la fonction et la table (les refus déjà comptés sont perdus). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_poste_patient_decliner(text, uuid, text, bigint);
DROP TABLE IF EXISTS patient_refus_reception;
