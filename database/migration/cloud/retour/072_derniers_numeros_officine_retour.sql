-- =====================================================================
-- Retour arrière du script central 072 (plus grands n° de documents reçus d'une officine)
--   Retire cloud_derniers_numeros(). La route /api/v1/maximums ne rend plus les entrées réservées des n° de documents (l'API centrale
--   vérifie la présence de la fonction) : les officines revenues en arrière n'avancent plus que leurs identifiants et leurs tickets.
--   A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE des scripts ; ce dossier n'est jamais lu par les outils
--   de mise à jour ni par 00_creer_base_centrale.ps1. Rejouable sans erreur. Aucune donnée touchée.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_derniers_numeros();
