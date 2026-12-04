-- =====================================================================
-- Retour arrière du script central 067 (recherche en cascade dans tous les réseaux)
--   Ramène la base à l'état qu'elle avait AVANT le script 067. A lancer SEUL, par le propriétaire de la base, dans l'ordre INVERSE des
--   scripts (le dernier d'abord : 067, 066 … 045) ; ce dossier n'est jamais lu par les outils de mise à jour ni par
--   00_creer_base_centrale.ps1. Rejouable sans erreur. Sauvegarde préalable : pg_dump -Fc --enable-row-security.
--   Aucune table ni colonne n'est ajoutée par le 067 : rien n'est perdu. Les lignes déjà écrites au journal des consultations par des
--   recherches en cascade (ligne « recherche » au réseau vide, lignes des officines interrogées) restent : le journal est en ajout seul.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_poste_reseau_cascade(text, text, text, integer, text, text, uuid);
DROP FUNCTION IF EXISTS cloud_reseau_centre_lieu(text, text);
