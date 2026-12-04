-- =====================================================================
-- Retour arrière du script central 090 (référentiel des wilayas pour les écrans du central)
--   Retire la fonction cloud_ecran_wilayas. Les écrans affichent alors le code seul (repli prévu, aucune erreur).
--   Aucune donnée touchée. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_ecran_wilayas(text);
