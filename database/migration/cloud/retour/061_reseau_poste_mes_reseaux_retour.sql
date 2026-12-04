-- =====================================================================
-- Retour arrière du script central 061 (« Mes réseaux » sur le poste)
--   Ramène la base à l'état qu'elle avait AVANT le script 061. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 061, 060, 059 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Aucune donnée perdue : le script 061 ne crée qu'une fonction de lecture.
-- =====================================================================
SET client_encoding = 'UTF8';
DROP FUNCTION IF EXISTS cloud_poste_reseau_mes_reseaux(text);
