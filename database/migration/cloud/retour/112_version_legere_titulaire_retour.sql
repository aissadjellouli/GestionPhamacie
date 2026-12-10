-- =====================================================================
-- Retour du script central 112 (version légère, écrans du titulaire et courriels de changement) : retire les deux fonctions.
-- Les lignes déjà notées au journal des accès restent. Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_titulaire_legere_etats(text);
DROP FUNCTION IF EXISTS cloud_ecran_legere_noter_avis(text, uuid, text, text);
