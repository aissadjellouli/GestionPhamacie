-- =====================================================================
-- Retour arrière du script central 093 (fonctions du relais vers le service patient et des postes : vue du dossier, annuaire, compte supprimé, recours externe,
--   lecture du QR d'activation, compléments avec leurs lignes, proposition)
--   Retire les neuf fonctions, la table des lectures de QR (30 lectures par 10 minutes : données jetables) et l'identifiant externe des recours.
--   ATTENTION : la colonne patient_recours.ref_externe porte l'identifiant donné par le service patient ; l'effacer fait perdre le lien entre un recours
--   déjà déposé et sa réponse (à ne faire qu'interrupteur coupé, patient_reglage_editeur.active = faux). Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_poste_patient_proposition(text, uuid);
DROP FUNCTION IF EXISTS cloud_poste_patient_complements(text);
DROP FUNCTION IF EXISTS cloud_poste_patient_activation_lire(text, text, bigint);
DROP FUNCTION IF EXISTS cloud_patient_recours_reference(bigint);
DROP FUNCTION IF EXISTS cloud_patient_recours_deposer_externe(uuid, text, text, text);
DROP FUNCTION IF EXISTS cloud_patient_compte_supprimer(text);
DROP FUNCTION IF EXISTS cloud_patient_annuaire_officines();
DROP FUNCTION IF EXISTS cloud_patient_relais_vue(uuid);
DROP FUNCTION IF EXISTS cloud_patient_dossier_par_ref(text, text);
DROP TABLE IF EXISTS patient_activation_lecture;
DROP INDEX IF EXISTS ux_patient_recours_ref;
ALTER TABLE patient_recours DROP COLUMN IF EXISTS ref_externe;
