-- =====================================================================
-- Retour arrière du script central 091 (Tracodex Qarib, « ordonnance et réservation » : dossiers tenus au central)
--   ATTENTION : EFFACE TOUTES LES DONNÉES de « ordonnance et réservation » du central : dossiers, choix, enveloppes chiffrées, lignes, jugements, réservations
--   et codes (HMAC), compléments, refus comptés, sanctions, signalements, recours, activations, files du relais, charte Qarib publiée, réglage de l'éditeur et
--   clé des codes. Tout code remis aux patients devient inutilisable. À ne faire qu'avec l'accord du titulaire et APRÈS le retour du 092, interrupteur coupé.
--   Retire aussi le classement des miroirs patient_cle et patient_reglage dans la conservation (script 071) ; les miroirs eux-mêmes (script 002) restent.
--   Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

DO $verif$
BEGIN
    IF to_regprocedure('public.cloud_patient_minuteurs()') IS NOT NULL THEN
        RAISE EXCEPTION 'Passer d''abord le retour du script 092. Rien n''a été modifié.';
    END IF;
END $verif$;

DROP FUNCTION IF EXISTS cloud_ecran_patient_relais(text);
DROP FUNCTION IF EXISTS cloud_ecran_patient_sanctions(text, text, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_patient_recours_decider(text, bigint, text, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_patient_recours(text, text, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_patient_signalement_decider(text, bigint, text, text, text);
DROP FUNCTION IF EXISTS cloud_ecran_patient_signalements(text, text, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_patient_charte_publier(text, text, text, text, boolean, text);
DROP FUNCTION IF EXISTS cloud_ecran_patient_chartes(text);
DROP FUNCTION IF EXISTS cloud_ecran_patient_delais(text, jsonb, text);
DROP FUNCTION IF EXISTS cloud_ecran_patient_regler(text, boolean, boolean, boolean, boolean, boolean, boolean, text);
DROP FUNCTION IF EXISTS cloud_ecran_patient_etat(text);
DROP FUNCTION IF EXISTS cloud_poste_patient_activation_etat(text, bigint);
DROP FUNCTION IF EXISTS cloud_poste_patient_activer(text, text, bigint);
DROP FUNCTION IF EXISTS cloud_poste_patient_signaler(text, uuid, text, text, bigint);
DROP FUNCTION IF EXISTS cloud_poste_patient_designer_lignes(text, uuid, jsonb, bigint);
DROP FUNCTION IF EXISTS cloud_poste_patient_juger(text, uuid, text, text, bigint, boolean, text);
DROP FUNCTION IF EXISTS cloud_poste_patient_prendre(text, uuid, bigint);
DROP FUNCTION IF EXISTS cloud_poste_patient_effacement_accuser(text, uuid);
DROP FUNCTION IF EXISTS cloud_poste_patient_accuser(text, uuid, text);
DROP FUNCTION IF EXISTS cloud_poste_patient_enveloppe(text, uuid);
DROP FUNCTION IF EXISTS cloud_poste_patient_file(text, timestamptz);
DROP FUNCTION IF EXISTS cloud_poste_patient_charte(text, text);
DROP FUNCTION IF EXISTS cloud_poste_patient_etat(text);
DROP FUNCTION IF EXISTS cloud_patient_relais_accuser(bigint[]);
DROP FUNCTION IF EXISTS cloud_patient_relais_prochains(integer);
DROP FUNCTION IF EXISTS cloud_patient_activation_resultat(bigint, text);
DROP FUNCTION IF EXISTS cloud_patient_recours_deposer(text, bigint, text);
DROP FUNCTION IF EXISTS cloud_patient_compte_etat(text);
DROP FUNCTION IF EXISTS cloud_patient_ordonnance_annuler(text, uuid);
DROP FUNCTION IF EXISTS cloud_patient_ordonnance_recevoir(text, text, text, text, uuid[], text[], bytea[], integer, uuid);
DROP FUNCTION IF EXISTS cloud_patient_dossier_annuler(uuid, text, text, text);
DROP FUNCTION IF EXISTS cloud_patient_choix_suivant(uuid);
DROP FUNCTION IF EXISTS cloud_patient_choix_ouvrir(uuid, smallint);
DROP FUNCTION IF EXISTS cloud_patient_refus_enregistrer(text, text);
DROP FUNCTION IF EXISTS cloud_patient_effacer_dossier(uuid, text);
DROP FUNCTION IF EXISTS cloud_patient_dossier_resume(uuid);
DROP FUNCTION IF EXISTS cloud_patient_sanction_active(text);
DROP FUNCTION IF EXISTS cloud_patient_relais_noter(uuid, text, text, jsonb);
DROP FUNCTION IF EXISTS cloud_patient_code_tirer();
DROP FUNCTION IF EXISTS cloud_patient_code_hmac(text);
DROP FUNCTION IF EXISTS cloud_patient_code_normaliser(text);
DROP FUNCTION IF EXISTS cloud_patient_echeance_ouverture(uuid, timestamptz, integer);
DROP FUNCTION IF EXISTS cloud_patient_officine_adherente(uuid);
DROP FUNCTION IF EXISTS cloud_patient_libelle(text, uuid);
DROP FUNCTION IF EXISTS cloud_patient_ouvert();

DROP TABLE IF EXISTS patient_code_essai, patient_effacement_officine, patient_relais_file, patient_activation, patient_recours, patient_sanction, patient_signalement,
    patient_refus_compte, patient_reservation_ligne, patient_reservation, patient_complement_ligne, patient_complement, patient_jugement, patient_dossier_ligne,
    patient_enveloppe, patient_dossier_choix, patient_dossier, patient_etat_transition, patient_cle_code, patient_reglage_editeur, patient_charte CASCADE;

DROP FUNCTION IF EXISTS cloud_patient_dossier_garde();
DROP FUNCTION IF EXISTS cloud_patient_ajout_seul();
DROP FUNCTION IF EXISTS cloud_patient_charte_ajout_seul();

DELETE FROM cloud_conservation_miroir WHERE nom_table IN ('patient_cle', 'patient_reglage');
