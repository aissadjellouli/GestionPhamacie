-- =====================================================================
-- 185 -- Réseau d'officines : commentaires de la localisation de la pharmacie mis à jour (revue du 2026-11-29)
--   Les commentaires de pharmacie.wilaya_code et pharmacie.commune parlaient encore de « coordonnées » (retirées par le script 181) : ils
--   décrivent maintenant le repli réel (la wilaya, quand la commune n'est pas renseignée). Aucune donnée ni structure ne change.
--   Garde de rejeu : le script 178 (rejoué ensuite) ne remet ni ces anciens commentaires ni les colonnes GPS.
--   Retour arrière : database/migration/officine/retour/185_reseau_commentaires_localisation_retour.sql (anciens commentaires).
-- Idempotent et rejouable sur une base plus récente.
-- A exécuter après 184_wilayas_orthographe_jo.sql.
-- =====================================================================

-- Fichier en UTF-8 : lu comme tel quel que soit l'encodage du poste qui lance psql.
SET client_encoding = 'UTF8';

COMMENT ON COLUMN pharmacie.wilaya_code IS 'Wilaya de la pharmacie (réseau d''officines, scripts 178 et 185) : recherche par zone ; sert de repli quand la commune n''est pas renseignée.';
COMMENT ON COLUMN pharmacie.commune IS 'Commune de la pharmacie (texte, scripts 178 et 185) : recherche par zone, avec repli sur la wilaya quand elle n''est pas renseignée.';
