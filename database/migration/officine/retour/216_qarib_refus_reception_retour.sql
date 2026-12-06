-- =====================================================================
-- Retour du 216 -- Tracodex Qarib : refus à la réception. Supprime la table (les refus enregistrés sont perdus), les deux seuils et la ligne
-- de sync_table. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP TABLE IF EXISTS patient_refus_reception_locale;
ALTER TABLE parametre_caisse DROP CONSTRAINT IF EXISTS ck_seuil_refus_qarib_jour;
ALTER TABLE parametre_caisse DROP CONSTRAINT IF EXISTS ck_seuil_refus_qarib_semaine;
ALTER TABLE parametre_caisse DROP COLUMN IF EXISTS seuil_refus_qarib_jour;
ALTER TABLE parametre_caisse DROP COLUMN IF EXISTS seuil_refus_qarib_semaine;
DELETE FROM sync_table WHERE nom_table = 'patient_refus_reception_locale';
