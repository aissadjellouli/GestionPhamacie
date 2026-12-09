-- =====================================================================
-- Retour du 006 — interrupteur de l'éditeur reçu du central : la table disparaît, le service ne refuse plus les envois pour ce motif
-- (comme avant le 006). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DROP TABLE IF EXISTS reglage_interrupteur;
