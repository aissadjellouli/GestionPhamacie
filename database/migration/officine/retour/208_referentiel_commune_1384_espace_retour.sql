-- =====================================================================
-- Retour arrière du script 208 : l'espace en tête du nom arabe de la commune 1384 est remis (valeur d'origine du référentiel,
-- script 180). Les autres communes ne sont pas touchées (aucune autre n'avait d'espace le 2026-12-01). Idempotent.
-- =====================================================================
SET client_encoding = 'UTF8';

UPDATE commune SET nom_ar = ' ' || nom_ar
WHERE id = 1384 AND nom_ar = 'عين البيضاء أحريش';
