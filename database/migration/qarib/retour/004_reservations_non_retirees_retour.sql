-- =====================================================================
-- Retour arrière du script qarib 004 (réservations non retirées)
--   Efface les messages des trois types ajoutés par le 004, retire la table des suspensions de réservations (les suspensions en cours sont perdues), retire le motif « non_retiree » des
--   vues de dossier et remet les listes de types de messages du 001 et de motifs du 003. Rien d'autre n'est touché. Idempotent. À passer après avoir arrêté le service patient du code qui connaît ces types.
-- =====================================================================
SET client_encoding = 'UTF8';
DELETE FROM message_patient WHERE type IN ('non_retiree', 'rappel_non_retiree', 'reservations_suspendues');
DROP TABLE IF EXISTS suspension_reservation;
-- Les vues « non_retiree » n'existaient pas avant le 004 : le motif est retiré (le dossier garde son état annulé ou expiré)
UPDATE dossier_vue SET motif = NULL WHERE motif = 'non_retiree';
ALTER TABLE dossier_vue DROP CONSTRAINT IF EXISTS dossier_vue_motif_check;
ALTER TABLE dossier_vue ADD CONSTRAINT dossier_vue_motif_check CHECK (motif IS NULL OR motif IN ('illisible', 'psychotrope_sensible', 'expiree', 'incomplete', 'falsification'));
ALTER TABLE message_patient DROP CONSTRAINT IF EXISTS message_patient_type_check;
ALTER TABLE message_patient ADD CONSTRAINT message_patient_type_check CHECK (type IN
    ('refus', 'rappel', 'dernier_avertissement', 'cloture', 'suspension', 'retablissement', 'inactivite'));
