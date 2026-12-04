-- =====================================================================
-- Retour arrière du script central 092 (complément des lignes manquantes, minuteurs, retrait par code, conservation)
--   Retire les fonctions du 092. Les tables du 091 ne changent pas : les dossiers existants restent, mais plus aucun complément, minuteur ni retrait ne
--   tourne (à ne faire qu'interrupteur coupé, patient_reglage_editeur.active = faux).
--   Aucune donnée touchée. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_patient_purger();
DROP FUNCTION IF EXISTS cloud_poste_patient_retrait_consommer(text, uuid, text, bigint);
DROP FUNCTION IF EXISTS cloud_poste_patient_retrait_ouvrir(text, text);
DROP FUNCTION IF EXISTS cloud_patient_minuteurs();
DROP FUNCTION IF EXISTS cloud_patient_officines_adherentes(text);
DROP FUNCTION IF EXISTS cloud_patient_ajouter_officine(text, uuid, uuid);
DROP FUNCTION IF EXISTS cloud_patient_accord_proposition(text, uuid, boolean);
DROP FUNCTION IF EXISTS cloud_poste_patient_complement_repondre(text, bigint, boolean, text, jsonb, bigint);
DROP FUNCTION IF EXISTS cloud_poste_patient_complement_detail(text, bigint);
DROP FUNCTION IF EXISTS cloud_poste_patient_proposer(text, uuid, uuid, bigint);
DROP FUNCTION IF EXISTS cloud_poste_patient_officines_proposables(text, uuid);
DROP FUNCTION IF EXISTS cloud_patient_cascade_suivant(uuid);
DROP FUNCTION IF EXISTS cloud_patient_complement_finir(uuid, text);
DROP FUNCTION IF EXISTS cloud_patient_complement_creer(uuid, uuid, text, smallint[], boolean, bigint);
DROP FUNCTION IF EXISTS cloud_patient_complement_candidats(uuid, text);
DROP FUNCTION IF EXISTS cloud_patient_dispo(uuid, text, integer);
DROP FUNCTION IF EXISTS cloud_patient_reserve_boites(uuid);
DROP FUNCTION IF EXISTS cloud_patient_reseaux_communs(uuid);
