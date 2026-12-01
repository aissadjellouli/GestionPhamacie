-- =====================================================================
-- Retour arrière du script central 083 : retire les deux fonctions de lecture des écrans de l'éditeur (exclusions avec motif, clés
-- publiques). Aucune table ni donnée touchée. Rejouable sans erreur. A lancer avant le retour du 080.
-- =====================================================================
SET client_encoding = 'UTF8';
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_exclusions(text, text, int, int);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_cles(text);
