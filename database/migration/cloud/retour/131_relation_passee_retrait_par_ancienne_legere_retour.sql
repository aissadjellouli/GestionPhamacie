-- =====================================================================
-- Retour arrière du script central 131 (retrait d'une relation par une ancienne officine légère passée au logiciel complet)
--   Retire les deux fonctions du poste. Les relations déjà retirées et les journaux restent (aucune perte).
--   A lancer SEUL, par le propriétaire de la base (psql), dans l'ordre INVERSE des scripts ; ce dossier n'est jamais lu par les outils
--   de mise à jour ni par 00_creer_base_centrale.ps1. Rejouable sans erreur.
-- =====================================================================
SET client_encoding = 'UTF8';

DROP FUNCTION IF EXISTS cloud_poste_relation_passee_retirer(text, uuid);
DROP FUNCTION IF EXISTS cloud_poste_relations_passees_legere(text);
