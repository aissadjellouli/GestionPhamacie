-- =====================================================================
-- Retour du script 127 (lot 6 H2-6) : retire les fonctions de reprise des échanges d'une ancienne officine légère et le suivi de la
-- reprise (date et nombres : une reprise déjà faite pourrait être relue ; le poste garde sa propre trace et ne reprend pas deux fois).
-- Le registre (echange_legere) et les règlements (reglement_legere) restent intacts. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_poste_legere_reprise_noter(text, integer, integer);
DROP FUNCTION IF EXISTS cloud_poste_legere_reprise(text);
DROP FUNCTION IF EXISTS cloud_poste_legere_reprise_etat(text);
DROP FUNCTION IF EXISTS cloud_legere_reprise_officine(uuid);
DROP FUNCTION IF EXISTS cloud_legere_reprise_confreres(uuid);
ALTER TABLE officine_legere DROP CONSTRAINT IF EXISTS ck_officine_legere_reprise;
ALTER TABLE officine_legere DROP COLUMN IF EXISTS reprise_lignes;
ALTER TABLE officine_legere DROP COLUMN IF EXISTS reprise_confreres;
ALTER TABLE officine_legere DROP COLUMN IF EXISTS reprise_le;
