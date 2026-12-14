-- =====================================================================
-- Retour arrière du script central 054 (orthographe de deux wilayas alignée sur le JO)
--   Ramène la base à l'état qu'elle avait AVANT le script 054. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 060, 059, 058, 056 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Données perdues : aucune (deux noms remis comme avant).
-- Aucune définition à restaurer.
-- =====================================================================
SET client_encoding = 'UTF8';

-- Seulement si le nom est encore celui posé par le 054
UPDATE ref_wilaya SET nom = 'Aïn Oussera' WHERE code = '65' AND nom = 'Aïn Ouessara';
-- Wilaya 68 : plus touchée par le 054 depuis le 2026-12-13 (« Bou Saâda », script central 135)
