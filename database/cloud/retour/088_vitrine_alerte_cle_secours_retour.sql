-- =====================================================================
-- Retour arrière du script central 088 (Tracodex Qarib : alerte de publication et bascule sur la clé de secours)
--   Retire les fonctions et la table vitrine_alerte (pouls, début d'alerte, dernier e-mail). Les clés déjà promues restent telles quelles
--   (la promotion ne se défait pas : l'ancienne principale reste retirée). Le code de l'API centrale qui appelle ces fonctions doit être
--   retiré avant (sinon son pouls échoue, sans arrêter la publication). Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';
DROP FUNCTION IF EXISTS cloud_vitrine_cle_promouvoir(text, text);
DROP FUNCTION IF EXISTS cloud_ecran_vitrine_alerte(text);
DROP FUNCTION IF EXISTS cloud_vitrine_alerte_courriel_noter(boolean);
DROP FUNCTION IF EXISTS cloud_vitrine_alerte_courriel_noter_a(boolean, timestamptz);
DROP FUNCTION IF EXISTS cloud_vitrine_alerte_pouls(boolean);
DROP FUNCTION IF EXISTS cloud_vitrine_alerte_pouls_a(boolean, timestamptz);
DROP FUNCTION IF EXISTS cloud_vitrine_alerte_calculer(timestamptz);
DROP TABLE IF EXISTS vitrine_alerte;
