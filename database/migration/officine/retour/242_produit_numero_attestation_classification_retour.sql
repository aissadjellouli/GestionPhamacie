-- =====================================================================
-- Retour du script 242 : retire le n° d'attestation de classification des produits (les valeurs saisies sont perdues ; restaurer la
-- sauvegarde prise avant le 242 pour les garder). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

ALTER TABLE produit DROP CONSTRAINT IF EXISTS ck_produit_numero_attestation_classification;
ALTER TABLE produit DROP COLUMN IF EXISTS numero_attestation_classification;
