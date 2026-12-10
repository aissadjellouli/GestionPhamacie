-- =====================================================================
-- Retour du 007 — lien de première demande : DESTRUCTIF pour les liens reçus et les demandes pas encore relevées par le central (le central
-- garde ses propres liens ; il faudra les recréer après un nouvel aller). Les éléments « demande_tracodex » et « lien_bloque » de la file
-- du relais sont effacés ; la liste des types du 003 est remise. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';
DELETE FROM relais_sortant WHERE type IN ('demande_tracodex', 'lien_bloque');
ALTER TABLE relais_sortant DROP CONSTRAINT IF EXISTS relais_sortant_type_check;
ALTER TABLE relais_sortant ADD CONSTRAINT relais_sortant_type_check
    CHECK (type IN ('ordonnance', 'annulation', 'reponse_proposition', 'ajout_officine', 'recours', 'compte_supprime'));
DROP INDEX IF EXISTS relais_sortant_demande_idx;
ALTER TABLE relais_sortant DROP COLUMN IF EXISTS demande_id;
DROP TABLE IF EXISTS demande_morceau;
DROP TABLE IF EXISTS demande_depot;
DROP TABLE IF EXISTS lien_demande;
