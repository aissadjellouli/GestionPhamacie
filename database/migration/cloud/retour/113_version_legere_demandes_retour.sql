-- =====================================================================
-- Retour du 113 — lien de première demande. REFUSÉ s'il existe au moins une première demande reçue (données du demandeur et photo
-- chiffrée) : les traiter puis les effacer depuis l'écran de l'éditeur d'abord, ou garder le 113. Sinon : fonctions, liens, clés publiques
-- de l'éditeur et messages de la file du relais de ces deux types supprimés ; liste des types du 091 remise. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DO $controle$
DECLARE n bigint := 0;
BEGIN
    IF to_regclass('public.demande_premiere') IS NOT NULL THEN
        EXECUTE 'SELECT count(*) FROM demande_premiere' INTO n;
    END IF;
    IF n > 0 THEN
        RAISE EXCEPTION 'Retour 113 refusé : il existe au moins une première demande reçue. Rien n''a été modifié.';
    END IF;
END $controle$;

DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_creer(text,text,uuid,text,text,boolean,text,text,text,text,integer,text,text,text,text,text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_effacer(text,text,uuid,text,text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_noter_avis(text,uuid,text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_decider(text,text,uuid,text,text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_piece_noter(text,uuid,text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_piece_lire(text,text,uuid);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_fiche(text,uuid);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_liste(text,text,text,text,text,integer,integer);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_liens(text,text,integer,integer);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_lien_noter_envoi(text,uuid,text,text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_lien_annuler(text,text,uuid,text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_lien_creer(text,text,text,text,uuid,text,text,text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_demande_lien_creer(text,text,text,text,text,text,text);
DROP FUNCTION IF EXISTS cloud_demande_purger();
DROP FUNCTION IF EXISTS cloud_patient_demande_lien_bloque(uuid);
DROP FUNCTION IF EXISTS cloud_patient_demande_recevoir(uuid,uuid,text,jsonb,text,text,bytea,text);
DROP FUNCTION IF EXISTS cloud_admin_demande_cle_active();
DROP FUNCTION IF EXISTS cloud_admin_demande_cle_retirer(text);
DROP FUNCTION IF EXISTS cloud_admin_demande_cle_enregistrer(text,text);

DELETE FROM patient_relais_file WHERE type IN ('demande_lien', 'demande_lien_annule');
ALTER TABLE patient_relais_file DROP CONSTRAINT IF EXISTS ck_patient_relais_type;
ALTER TABLE patient_relais_file ADD CONSTRAINT ck_patient_relais_type CHECK (type IN
    ('dossier', 'code', 'message', 'sanction', 'sanction_levee', 'effacement', 'activation', 'recours'));

DROP TABLE IF EXISTS demande_piece;
DROP TABLE IF EXISTS demande_premiere;
DROP TABLE IF EXISTS demande_lien;
DROP TABLE IF EXISTS demande_cle_editeur;
