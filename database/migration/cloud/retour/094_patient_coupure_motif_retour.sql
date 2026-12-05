-- =====================================================================
-- Retour arrière du script central 094 (coupure de l'interrupteur de Tracodex Qarib avec son motif)
--   Retire la fonction cloud_ecran_patient_couper. Aucune donnée touchée : l'état de l'interrupteur et des cinq cases reste tel quel.
--   Rejouable sans erreur. Les écrans de l'éditeur de ce lot devraient être retirés aussi (la coupure passerait par cloud_ecran_patient_regler du 091).
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_patient_couper(text, text, text);
