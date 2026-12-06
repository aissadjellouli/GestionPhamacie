-- Retour du 101 : supprime la lecture des réservations terminées (aucune donnée perdue). Idempotent.
SET client_encoding = 'UTF8';
DROP FUNCTION IF EXISTS cloud_poste_patient_reservations_terminees(text, timestamptz);
